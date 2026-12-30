using CsCheck;
using Syntamark;

public sealed class ContainerTests
{
    private static readonly MarkdownParseOptions Docs = new(profileId: MarkdownProfile.Documentation);

    [Fact]
    public void ExternalLabelsMatchExactlyWithoutRenumberingLocalNotes()
    {
        string[] labels = ["RFC", "出典", "RFC"];
        var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation) { ExternalFootnoteLabels = labels };
        labels[0] = "rfc";
        var alternate = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation) { ExternalFootnoteLabels = ["出典", "RFC"] };
        Assert.Equal(alternate.Hash, options.Hash);
        Assert.NotEqual(Docs.Hash, options.Hash);
        const string text = "[^RFC] [^rfc] [^出典] [^local]\n\n[^local]: note\n";
        var notes = MarkdownParser.AnalyzeFootnotes(text, "docs", "page.md", options: options, cancellationToken: TestContext.Current.CancellationToken);
        var warning = Assert.Single(notes.Analysis.Diagnostics);
        Assert.Equal("LMD031", warning.Id);
        Assert.Equal(new SourceSpan(text.IndexOf("rfc", StringComparison.Ordinal), 3), warning.RawSpan);
        Assert.Equal(new int?[] { null, null, null, 1 }, notes.References.Select(r => r.Number));
    }

    [Theory]
    [InlineData("> ", "> ")]
    [InlineData("- ", "  ")]
    public void FenceOffsetsReferToOriginalUtf16(string first, string next)
    {
        var raw = $"{first}~~~cs\r\n{next}😀\r\n{next}Bad();\r\n{next}~~~\r\n";
        var facts = MarkdownParser.Parse(raw, "docs", "page.md", options: Docs, cancellationToken: TestContext.Current.CancellationToken);
        var fence = Assert.Single(facts.Fences);
        var index = fence.Content.Text!.IndexOf("Bad", StringComparison.Ordinal);
        var mapped = fence.MapContentSpan(new SourceSpan(index, 3));
        Assert.Equal(MarkdownMappingPrecision.Exact, mapped.Precision);
        Assert.Equal(new SourceSpan(raw.IndexOf("Bad", StringComparison.Ordinal), 3), Assert.Single(mapped.RawFragments));
    }

    [Fact]
    public void TabIndentedMarkersUseOriginalOffsets()
    {
        const string raw = ">\t[^f]: `foot`\r\n\r\n>\t- [item](guide.md)\r\n\r\n>\t| Header |\r\n>\t| --- |\r\n>\t| `cell` |\r\n";
        var syntax = MarkdownParser.ParseWithSyntax(raw, "docs", "guide.md", options: Docs, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(MarkdownParseStatus.Complete, syntax.Facts.Status);
        var footnote = Assert.Single(syntax.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).OfType<MarkdownFootnoteDefinitionNode>());
        Assert.Equal("[^f]: `foot`", footnote.GetRawText());
        Assert.Equal("f", Slice(footnote.LabelSpan));
        Assert.Equal("guide.md", Slice(Assert.Single(syntax.Facts.Links).TargetRawSpan!.Value));
        Assert.Equal(new[] { "foot", "cell" }, syntax.Facts.CodeSpans.Select(c => Slice(c.ContentSpan)));
        Assert.Equal("`cell`", syntax.Root.DescendantsAndSelf(TestContext.Current.CancellationToken).OfType<MarkdownTableCellSyntax>().Last().GetRawText());

        static string Slice(SourceSpan span) => raw.Substring(span.Start, span.Length);
    }

    [Fact]
    public void NestedRangesStayInsideTheirContainers()
    {
        var token = TestContext.Current.CancellationToken;
        var fragment = Gen.OneOf<string>(">\t", "> ", "- ", "1. ", "\t", "  ", "# 題\n", "\r", "\n", "\r\n",
            "[^f]: *foot*\n", "[^f]", ":::note\n", ":::\n", "> [!NOTE]\n", "<div>\n", "<span>", "😀", "\0",
            "| A | B |\n| - | - |\n", "| [x](url) | `c` |\n", "```cs\n", "```\n", "$$\n", "e\u0301", "a &amp; b");
        fragment.Array[1, 22].Sample(parts =>
        {
            var raw = string.Concat(parts);
            var syntax = MarkdownParser.ParseWithSyntax(raw, "docs", "generated.md", options: Docs, cancellationToken: token);
            Assert.NotNull(syntax.Root);
            foreach (var node in syntax.Root.DescendantsAndSelf(token))
            {
                if (node.RawSpan is not { } parent)
                    continue;
                Assert.InRange(parent.End, 0, raw.Length);
                foreach (var child in node.Children)
                {
                    if (child.RawSpan is not { } span)
                        continue;
                    Assert.InRange(span.Start, parent.Start, parent.End);
                    Assert.InRange(span.End, span.Start, parent.End);
                }
            }
        }, iter: 10_000);
    }
}
