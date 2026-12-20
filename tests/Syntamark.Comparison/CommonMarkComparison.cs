using Markdig;
using Syntamark;

public sealed class CommonMarkComparison(ITestOutputHelper output)
{
    [Fact]
    public void CompareWithMarkdigOnThePinnedSpecification()
    {
        var pipeline = new MarkdownPipelineBuilder().UsePreciseSourceLocation().Build();
        var differences = new List<int>();
        foreach (var example in CommonMarkExample.All)
        {
            var result = MarkdownParser.ParseWithSyntax(example.Markdown, example.Section, example.Number.ToString(),
                options: new MarkdownParseOptions(profileId: MarkdownProfile.CommonMark), cancellationToken: TestContext.Current.CancellationToken);
            Assert.NotNull(result.Root);
            var actual = SyntaxHtml.Render(result.Root);
            var reference = Markdown.ToHtml(example.Markdown, pipeline);
            if (reference != actual)
                differences.Add(example.Number);
            Assert.Equal(example.Html, actual);
        }
        output.WriteLine($"Examples with different Markdig HTML ({differences.Count}): {string.Join(", ", differences)}");
    }
}
