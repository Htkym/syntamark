using Syntamark;

public sealed class EditorAnalysisChecks
{
    [Fact]
    public void UnterminatedHeadersRequireExplicitBodyRecovery()
    {
        var options = new MarkdownParseOptions(MarkdownFrontMatterRecovery.TreatAsBody, profileId: MarkdownProfile.Documentation);
        const MarkdownAnalysisParts parts = MarkdownAnalysisParts.FrontMatter | MarkdownAnalysisParts.Headings
            | MarkdownAnalysisParts.Sections | MarkdownAnalysisParts.Syntax;
        foreach (var raw in new[] { "\uFEFF---\r\na: x\r\n# Heading\r\n", "---\na: x\n# Heading", "---" })
        {
            var strict = MarkdownParser.Analyze(raw, parts, "editor", "frontmatter.md", options: new MarkdownParseOptions(profileId: MarkdownProfile.Documentation), cancellationToken: TestContext.Current.CancellationToken);
            var recovered = MarkdownParser.Analyze(raw, parts, "editor", "frontmatter.md", options: options, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(strict.BodySpan is null && strict.FrontMatter!.State == MarkdownFrontMatterState.Unterminated
                && strict.Diagnostics.Any(d => d.Id == "LMD004") && strict.Headings!.Count == 0,
                "Default parsing must keep an unterminated envelope out of the body.");
            Assert.True(recovered.BodySpan == new SourceSpan(0, raw.Length) && recovered.Status == MarkdownParseStatus.Partial
                && recovered.Diagnostics.Any(d => d.Id == "LMD004" && d.RawSpan == strict.FrontMatter!.OpeningSpan)
                && recovered.FrontMatter!.State == MarkdownFrontMatterState.Unterminated && recovered.FrontMatter.Root is null
                && recovered.FrontMatter.FailureSpan == new SourceSpan(raw.Length, 0)
                && recovered.FrontMatter.FailureLine == (raw == "---" ? 2 : 4)
                && recovered.GetAvailability(MarkdownAnalysisParts.FrontMatter) == MarkdownAnalysisAvailability.Partial
                && recovered.Root is not null, "Recovery must expose original input, failure evidence and partial status together.");
            if (raw.Contains("# Heading", StringComparison.Ordinal))
                Assert.True(recovered.Headings!.Single().RawSpan.Start == raw.IndexOf("# Heading", StringComparison.Ordinal),
                    "Recovered heading positions must use the original BOM/CRLF snapshot.");
            Assert.True(recovered.OptionsHash != strict.OptionsHash && recovered.AnalysisHash != strict.AnalysisHash,
                "Recovery must not share a strict analysis cache identity.");
        }
        var ordinary = MarkdownParser.Parse("# Heading", "editor", "plain.md", cancellationToken: TestContext.Current.CancellationToken);
        var explicitNone = MarkdownParser.Parse("# Heading", "editor", "plain.md", options: new MarkdownParseOptions(MarkdownFrontMatterRecovery.None), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(ordinary.OptionsHash == explicitNone.OptionsHash && ordinary.FrontMatter.FailureSpan is null,
            "The existing constructor and explicit None must preserve default option identity.");
        var standard = MarkdownParser.Parse("---\na: x", "editor", "standard.md", options: new MarkdownParseOptions(profileId: MarkdownProfile.CommonMark), cancellationToken: TestContext.Current.CancellationToken);
        var standardRecovery = MarkdownParser.Parse("---\na: x", "editor", "standard.md", options: new MarkdownParseOptions(MarkdownFrontMatterRecovery.TreatAsBody, profileId: MarkdownProfile.CommonMark), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(standard.OptionsHash == standardRecovery.OptionsHash && standardRecovery.FrontMatter.State == MarkdownFrontMatterState.Absent,
            "Profiles without front matter must hash the same effective options.");
    }

    [Fact]
    public void PublicBlocksAndFactsShareRawOffsetsAfterFrontMatter()
    {
        const string raw = "---\ntitle: x\n---\n# Heading\n\n[use][r]\n\n[r]: /target\n";
        var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
        var result = MarkdownParser.Analyze(raw, MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Links | MarkdownAnalysisParts.Syntax, "rendering", "same.md", options: options, cancellationToken: TestContext.Current.CancellationToken);
        var heading = Assert.Single(result.Headings!);
        var block = Assert.IsType<MarkdownHeadingNode>(result.Root!.Children[0]);
        Assert.Equal(heading.RawSpan, block.Span);
        Assert.Equal(raw.IndexOf("# Heading", StringComparison.Ordinal), block.Span.Start);
        Assert.Contains(result.Links!, link => link.Target == "/target" && link.Resolution == MarkdownLinkResolution.ResolvedReference);
    }
}
