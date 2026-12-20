using CsCheck;
using Syntamark;

public sealed class ContainerTests
{
    private static readonly MarkdownParseOptions Docs = new(profileId: MarkdownProfile.Documentation);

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
