using Syntamark;

public sealed class FootnoteChecks
{
    [Fact]
    public void FootnoteNumbersBacklinksAndRawLabelsUseDocumentOrder()
    {
        const string raw = "\uFEFF---\r\ntitle: Footnotes\r\n---\r\n\r\nText😀[^Two] + [^One] + [^Two] + [^missing]. `[^code]` \\[^escaped] <span title=\"[^html]\">literal</span>\r\n\r\n"
            + "[^One]: first\r\n\r\n    second *para* [x](doc.md)\r\n\r\n    > quote\r\n\r\n[^Two]: second\r\n[^ONE]: duplicate\r\n\r\n"
            + "```\r\n[^fake]: code\r\n[^fake]\r\n```\r\n";
        var result = MarkdownParser.AnalyzeFootnotes(raw, "footnotes", "doc.md", "v1", cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.IsEnabled && result.Definitions.Count == 3 && result.References.Count == 4,
            "Only parsed documentation footnotes should be collected; code and escaped markers stay literal.");
        Assert.True(result.References.Select(reference => reference.Number).SequenceEqual(new int?[] { 1, 2, 1, null })
            && result.References.Select(reference => reference.Occurrence).SequenceEqual(new[] { 1, 1, 2, 1 })
            && !result.References[^1].IsResolved,
            "Display numbers follow first use; repeated references keep distinct backlink occurrences and unresolved labels stay unknown.");
        var first = result.Definitions[0];
        Assert.True(first.Label == "One" && first.Number == 2 && !first.IsDuplicate
            && first.ContentRawSpans.Count == 3 && result.Definitions[2].IsDuplicate && result.Definitions[2].Number == 2,
            "Definitions preserve labels and multiple blocks; duplicate definitions remain visible without changing the resolved definition.");
        foreach (var reference in result.References)
            Assert.True(Slice(raw, reference.RawSpan) == "[^" + reference.Label + "]"
                && Slice(raw, reference.LabelRawSpan) == reference.Label,
                "Footnote token and label spans must select original UTF-16 text after BOM/frontmatter/CRLF/emoji.");
        Assert.True(Slice(raw, first.LabelRawSpan) == "One" && Slice(raw, first.RawSpan).EndsWith("> quote", StringComparison.Ordinal)
            && result.Analysis.Links!.Any(link => link.Target == "doc.md"),
            "Footnote blocks keep original positions and their links participate in the regular fact projection.");
        Assert.True(result.Analysis.Diagnostics.Count(diagnostic => diagnostic.Id == "LMD030") == 1
            && result.Analysis.Diagnostics.Count(diagnostic => diagnostic.Id == "LMD031") == 1
            && result.Analysis.Diagnostics.Where(diagnostic => diagnostic.Origin == "footnote")
                .All(diagnostic => diagnostic.RawSpan is { } span && Slice(raw, span) is "ONE" or "missing"),
            "Duplicate and unresolved diagnostics must preserve the original label positions.");
        var syntax = MarkdownParser.Analyze(raw, MarkdownAnalysisParts.Syntax | MarkdownAnalysisParts.UnsupportedSyntax, "footnotes", "doc.md", options: new MarkdownParseOptions(profileId: MarkdownProfile.Documentation), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(syntax.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).Count(node => node.Kind == MarkdownSyntaxKind.FootnoteDefinition) == 3
            && syntax.Root.DescendantsAndSelf(TestContext.Current.CancellationToken).Count(node => node.Kind == MarkdownSyntaxKind.FootnoteReference) == 4
            && !syntax.UnsupportedSyntax!.Any(candidate => candidate.Kind == MarkdownUnsupportedSyntaxKind.Footnote),
            "Enabled footnotes should be syntax nodes, not unsupported extension candidates.");
        var disabled = MarkdownParser.AnalyzeFootnotes(raw, "footnotes", "doc.md", options: new MarkdownParseOptions(profileId: MarkdownProfile.CommonMark), cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(disabled.IsEnabled);
        Assert.Empty(disabled.Definitions);
        Assert.Empty(disabled.References);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try
        {
            MarkdownParser.AnalyzeFootnotes(raw, "footnotes", "doc.md", cancellationToken: cancelled.Token);
            throw new InvalidOperationException("Cancelled footnote parsing unexpectedly returned a result.");
        }
        catch (OperationCanceledException) { }
    }

    private static string Slice(string text, SourceSpan span) => text.Substring(span.Start, span.Length);
}
