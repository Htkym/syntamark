using System.Text;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Syntamark;
using SourceSpan = Syntamark.SourceSpan;

public sealed class ComparisonTests
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePreciseSourceLocation().Build();

    [Fact]
    public void BothParsersLocateDecodedHeadingsAndResolvedLinks()
    {
        var fixtures = new[]
        {
            new Fixture("plain", "# Heading\n\n[Guide](/docs \"Title\")\n",
                [new(1, "Heading", "# Heading")], [new("Guide", "/docs", "Title", "[Guide](/docs \"Title\")", "/docs")]),
            new Fixture("decoded-utf16-crlf", "# A&amp;\\*😀\r\n\r\n> [G&amp;\\*😀](/docs?a=1&amp;b=2)\r\n",
                [new(1, "A&*😀", "# A&amp;\\*😀")], [new("G&*😀", "/docs?a=1&b=2", null, "[G&amp;\\*😀](/docs?a=1&amp;b=2)", "/docs?a=1&amp;b=2")]),
            new Fixture("nested-inline", "# *A* `b  c`\n\n- [**bold**](/nested)\n",
                [new(1, "A b  c", "# *A* `b  c`")], [new("bold", "/nested", null, "[**bold**](/nested)", "/nested")]),
            new Fixture("reference", "[Guide][r]\n\n[r]: /target \"Reference\"\n",
                [], [new("Guide", "/target", "Reference", "[Guide][r]", "/target")]),
            new Fixture("image", "![A&amp;B](/image.png)\n", [],
                [new("A&B", "/image.png", null, "![A&amp;B](/image.png)", "/image.png", true)]),
        };

        foreach (var fixture in fixtures)
        {
            var syntamark = Syntamark.MarkdownParser.Parse(fixture.Input, "comparison", fixture.Id, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(MarkdownParseStatus.Complete, syntamark.Status);
            var markdig = Markdig.Markdown.Parse(fixture.Input, Pipeline);
            var left = FromSyntamark(syntamark);
            var right = FromMarkdig(markdig);
            var expected = new CommonFacts(
                fixture.Headings.Select(h => new HeadingFact(h.Level, h.Text, Find(fixture.Input, h.Raw))).ToArray(),
                fixture.Links.Select(l => new LinkFact(l.Image, l.Label, l.Target, l.Title, Find(fixture.Input, l.Raw),
                    Find(fixture.Input, l.TargetRaw))).ToArray());
            foreach (var actual in new[] { left, right })
            {
                Assert.Equal(expected.Headings, actual.Headings);
                Assert.Equal(expected.Links, actual.Links);
            }
        }
    }

    [Fact]
    public void EmptyDestinationsRetainContentPositions()
    {
        const string raw = "lead 😀\r\n\r\n[x]() [y](<>)\r\n";
        var parsed = MarkdownParser.Parse(raw, "comparison", "empty-destination", cancellationToken: TestContext.Current.CancellationToken);
        var reference = Markdown.Parse(raw, Pipeline).Descendants().OfType<LinkInline>().ToArray();
        Assert.Equal(2, parsed.Links.Count);
        Assert.Equal(2, reference.Length);
        for (var index = 0; index < 2; index++)
        {
            var expected = new RangeFact(raw.IndexOf(index == 0 ? "()" : "<>", StringComparison.Ordinal) + 1, 0);
            Assert.Equal("", parsed.Links[index].Target);
            Assert.Equal("", reference[index].Url);
            Assert.Equal(expected, ConvertSyntamark(parsed.Links[index].TargetRawSpan));
            Assert.NotEqual(expected, ConvertMarkdig(reference[index].UrlSpan));
        }
    }

    [Fact]
    public void EntityMapsBackToItsEntireSourceToken()
    {
        const string raw = "# A&amp;\\*😀\r\n";
        var parsed = MarkdownParser.Parse(raw, "comparison", "mapping", cancellationToken: TestContext.Current.CancellationToken);
        var projection = Assert.Single(parsed.Headings).Text;
        var mapping = projection.Map(new SourceSpan(1, 1));
        Assert.Equal(MarkdownMappingPrecision.CoveringTokens, mapping.Precision);
        Assert.Equal(new SourceSpan(3, 5), Assert.Single(mapping.RawFragments));
        var entity = Assert.Single(Markdown.Parse(raw, Pipeline).Descendants().OfType<HtmlEntityInline>());
        Assert.Equal("&amp;", entity.Original.ToString());
        Assert.Equal("&", entity.Transcoded.ToString());
    }

    private static CommonFacts FromSyntamark(Syntamark.MarkdownDocument document) => new(
        document.Headings.Select(h => new HeadingFact(h.RawLevel, h.Text.Text!, ConvertSyntamark(h.RawSpan)!)).ToArray(),
        document.Links.Where(l => l.Kind != MarkdownLinkKind.ReferenceDefinition && l.Resolution != MarkdownLinkResolution.UnresolvedReference)
            .Select(l => new LinkFact(l.Image, l.Label.Text!, l.Target!, l.Title, ConvertSyntamark(l.RawSpan)!, ConvertSyntamark(l.TargetRawSpan))).ToArray());

    private static CommonFacts FromMarkdig(Markdig.Syntax.MarkdownDocument document) => new(
        document.Descendants().OfType<HeadingBlock>().Select(h => new HeadingFact(h.Level, Text(h.Inline!), ConvertMarkdig(h.Span)!)).ToArray(),
        document.Descendants().OfType<LinkInline>().Select(l => new LinkFact(l.IsImage, Text(l), l.Url!, l.Title,
            ConvertMarkdig(l.Span)!, ConvertMarkdig(l.UrlSpan))).ToArray());

    private static string Text(ContainerInline container)
    {
        var text = new StringBuilder();
        foreach (var child in container)
            switch (child)
            {
                case LiteralInline literal:
                    text.Append(literal.Content);
                    break;
                case HtmlEntityInline entity:
                    text.Append(entity.Transcoded);
                    break;
                case CodeInline code:
                    text.Append(code.Content);
                    break;
                case LineBreakInline:
                    text.Append('\n');
                    break;
                case ContainerInline nested:
                    text.Append(Text(nested));
                    break;
                default:
                    throw new NotSupportedException("Comparison text adapter does not observe " + child.GetType().Name);
            }
        return text.ToString();
    }

    private static RangeFact? ConvertMarkdig(Markdig.Syntax.SourceSpan span)
    {
        if (span == Markdig.Syntax.SourceSpan.Empty)
            return null;
        if (span.Start < 0 || span.End < span.Start - 1)
            throw new InvalidOperationException("Invalid Markdig range: " + span);
        return new(span.Start, checked(span.End - span.Start + 1));
    }
    private static RangeFact? ConvertSyntamark(SourceSpan? span) => span.HasValue ? new(span.Value.Start, span.Value.Length) : null;
    private static RangeFact Find(string input, string raw)
    {
        var start = input.IndexOf(raw, StringComparison.Ordinal);
        Assert.True(start >= 0 && input.IndexOf(raw, start + 1, StringComparison.Ordinal) < 0, "Oracle token must occur once: " + raw);
        return new(start, raw.Length);
    }

    private sealed record RangeFact(int Start, int Length);
    private sealed record HeadingFact(int Level, string Text, RangeFact RawSpan);
    private sealed record LinkFact(bool Image, string Label, string Target, string? Title, RangeFact RawSpan, RangeFact? TargetRawSpan);
    private sealed record CommonFacts(HeadingFact[] Headings, LinkFact[] Links);
    private sealed record ExpectedHeading(int Level, string Text, string Raw);
    private sealed record ExpectedLink(string Label, string Target, string? Title, string Raw, string TargetRaw, bool Image = false);
    private sealed record Fixture(string Id, string Input, ExpectedHeading[] Headings, ExpectedLink[] Links);
}
