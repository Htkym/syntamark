using Syntamark;

public sealed class CommonMarkTests
{
    public static TheoryData<int, string> Cases => new(CommonMarkExample.All.Select(example => (example.Number, example.Section)));

    [Theory]
    [MemberData(nameof(Cases))]
    public void SpecificationExample(int number, string section)
    {
        var example = CommonMarkExample.All[number - 1];
        var syntax = MarkdownParser.ParseWithSyntax(example.Markdown, section, number.ToString(),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("commonmark/0.31.2", syntax.Facts.ProfileId);
        Assert.Equal(MarkdownParseStatus.Complete, syntax.Facts.Status);
        Assert.Equal(MarkdownFrontMatterState.Absent, syntax.Facts.FrontMatter.State);
        Assert.DoesNotContain(syntax.Facts.Diagnostics, diagnostic => diagnostic.Origin == "resource");
        SourceAssertions.ValidFacts(syntax.Facts, example.Markdown);
        Assert.NotNull(syntax.Root);
        Assert.Equal(example.Html, SyntaxHtml.Render(syntax.Root));
        var selected = MarkdownParser.Analyze(example.Markdown, MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Links | MarkdownAnalysisParts.CodeSpans,
            section, number.ToString(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(syntax.Facts.Headings.Select(h => (h.Text.Text, h.TextRawSpan, h.Slug)), selected.Headings!.Select(h => (h.Text.Text, h.TextRawSpan, h.Slug)));
        Assert.Equal(syntax.Facts.Links.Select(l => (l.Target, l.TargetRawSpan, l.SectionLocalKey)), selected.Links!.Select(l => (l.Target, l.TargetRawSpan, l.SectionLocalKey)));
        Assert.Equal(syntax.Facts.CodeSpans, selected.CodeSpans);
        foreach (var node in syntax.Root.DescendantsAndSelf(TestContext.Current.CancellationToken))
        {
            var parent = Assert.IsType<SourceSpan>(node.RawSpan);
            Assert.Equal(example.Markdown.Substring(parent.Start, parent.Length), node.GetRawText());
            var end = parent.Start;
            foreach (var child in node.Children)
            {
                var span = Assert.IsType<SourceSpan>(child.RawSpan);
                Assert.InRange(span.Start, end, parent.End);
                Assert.InRange(span.End, span.Start, parent.End);
                end = span.End;
            }
        }
    }
}
