using Syntamark;

public sealed class UnsupportedSyntaxChecks
{
    private const string Mixed = "\uFEFF---\r\ntitle: \"[^yaml] {#yaml}\"\r\n---\r\n"
        + "# Head 😀 {#heading}\r\n\r\n> A[^note]\r\n>\r\n> [^note]: note\r\n\r\n"
        + "Term\r\n\r\n: description with `code`\r\n\r\n+---+---+\r\n| A | B |\r\n+===+===+\r\n\r\n"
        + "- Item {.item}\r\n\r\n| Head |\r\n| --- |\r\n| [^cell] {.cell} |\r\n";

    private const string Excluded = "---\r\ntitle: \"[^yaml] {#yaml}\"\r\n---\r\n"
        + "`[^inline] {#inline}` and `multi\r\n[^multiline] {#multiline}`\r\n\r\n"
        + "\\[^escaped] \\{#escaped} &#91;^entity] &#123;#entity}\r\n\r\n"
        + "[link](/{#url} \"[^title]\")\r\n\r\n<span data-x=\"{#html} [^html]\">literal</span>\r\n\r\n"
        + "```md\r\n[^fenced]: x\r\nTerm\r\n: d\r\n+---+\r\n| x |\r\n{#fenced}\r\n```\r\n\r\n"
        + "    [^indented] {#indented}\r\n    : d\r\n    +---+\r\n    | x |\r\n\r\n"
        + ": orphan\r\n\r\n\r\n+---+\r\n\r\nTerm\r\n    : continuation\r\n    +---+\r\n    | x |\r\n";

    [Fact]
    public void OnlyUnimplementedMarkdownTokensAreReportedAtRawLocations()
    {
        foreach (var profile in new[] { MarkdownProfile.Documentation, MarkdownProfile.CommonMark })
        {
            var mixed = profile == MarkdownProfile.CommonMark ? Mixed.Substring(Mixed.IndexOf("# Head", StringComparison.Ordinal)) : Mixed;
            var excluded = profile == MarkdownProfile.CommonMark ? Excluded.Substring(Excluded.IndexOf("`[^inline]", StringComparison.Ordinal)) : Excluded;
            var expected = new[]
            {
                At(mixed, "{#heading}", "GenericAttribute", "genericAttribute"),
                At(mixed, "[^note]", "Footnote", "footnoteReference"),
                At(mixed, "[^note]:", "Footnote", "footnoteDefinition", length: 7),
                At(mixed, ": description", "DefinitionList", "definitionListMarker", length: 1),
                At(mixed, "+---+---+", "GridTable", "gridTableBorder"),
                At(mixed, "+===+===+", "GridTable", "gridTableBorder"),
                At(mixed, "{.item}", "GenericAttribute", "genericAttribute"),
                At(mixed, "[^cell]", "Footnote", "footnoteReference"),
                At(mixed, "{.cell}", "GenericAttribute", "genericAttribute"),
            };
            var selected = Analyze(mixed, MarkdownAnalysisParts.UnsupportedSyntax, profile);
            Assert.True(Candidates(selected).SequenceEqual(EnabledCandidates(expected, profile)), profile + ": candidate kinds, reasons and raw UTF-16 token spans");
            Assert.True(selected.Root is null && selected.Headings is null,
                profile + ": candidate-only requests do not publish other parts");
            if (profile == MarkdownProfile.Documentation)
            {
                Assert.Equal(MarkdownAnalysisAvailability.Partial, selected.GetAvailability(MarkdownAnalysisParts.UnsupportedSyntax));
                Assert.Contains(selected.Diagnostics, diagnostic => diagnostic.Reason == "unresolvedFootnote");
            }
            else
                Assert.Equal(MarkdownAnalysisAvailability.Complete, selected.GetAvailability(MarkdownAnalysisParts.UnsupportedSyntax));
            Assert.True(Candidates(Analyze(excluded, MarkdownAnalysisParts.UnsupportedSyntax, profile)).Length == 0,
                profile + ": code, front matter, escapes, entities, HTML, link metadata and isolated markers are excluded");

            var omitted = Analyze(mixed, MarkdownAnalysisParts.All, profile);
            Assert.True(omitted.UnsupportedSyntax is null && omitted.GetAvailability(MarkdownAnalysisParts.UnsupportedSyntax) == MarkdownAnalysisAvailability.NotRequested,
                profile + ": All excludes unsupported candidates");
            Assert.True(Equals(omitted.OptionsHash, selected.OptionsHash)
                && !Equals(omitted.AnalysisHash, selected.AnalysisHash),
                profile + ": selection affects analysis identity without changing options identity");

            const string nested = "> Term\n> : text\n\n- Term\n\n  : text\n";
            var nestedCandidates = Candidates(Analyze(nested, MarkdownAnalysisParts.UnsupportedSyntax, profile));
            Assert.True(nestedCandidates.SequenceEqual(new[]
            {
                At(nested, ": text", "DefinitionList", "definitionListMarker", length: 1),
                At(nested, "  : text", "DefinitionList", "definitionListMarker", offset: 2, length: 1),
            }), profile + ": definition markers respect container source maps and a blank line");

            const string labels = "[see {#label}](url) [see[^inner]](url) ![alt {.image}](image)";
            Assert.True(Candidates(Analyze(labels, MarkdownAnalysisParts.UnsupportedSyntax, profile)).SequenceEqual(EnabledCandidates(new[]
            {
                At(labels, "{#label}", "GenericAttribute", "genericAttribute"),
                At(labels, "[^inner]", "Footnote", "footnoteReference"),
                At(labels, "{.image}", "GenericAttribute", "genericAttribute"),
            }, profile)), profile + ": link and image labels remain Markdown while metadata stays excluded");
        }

        var limited = MarkdownParser.Analyze("x[^note]", MarkdownAnalysisParts.UnsupportedSyntax, "candidates", "limited.md", options: new MarkdownParseOptions(maxScanUnits: 1), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(limited.Status == MarkdownParseStatus.Partial
            && limited.GetAvailability(MarkdownAnalysisParts.UnsupportedSyntax) == MarkdownAnalysisAvailability.Partial
            && limited.Diagnostics.Any(diagnostic => diagnostic.Id == "LMD003"),
            "candidate requests retain resource-limit status");
    }

    private readonly record struct Candidate(string Kind, string Reason, int Start, int Length);

    private static Candidate At(string text, string token, string kind, string reason, int offset = 0, int? length = null)
    {
        var start = text.IndexOf(token, StringComparison.Ordinal);
        Assert.True(start >= 0, "Expected token is present.");
        return new Candidate(kind, reason, start + offset, length ?? token.Length);
    }

    private static IEnumerable<Candidate> EnabledCandidates(Candidate[] candidates, string profile) =>
        candidates.Where(candidate => profile != MarkdownProfile.Documentation || candidate.Kind != "Footnote");

    private static Candidate[] Candidates(MarkdownAnalysisResult result) =>
        result.UnsupportedSyntax!.Select(candidate => new Candidate(candidate.Kind.ToString(), candidate.Reason,
            candidate.RawSpan.Start, candidate.RawSpan.Length)).ToArray();

    private static MarkdownAnalysisResult Analyze(string text, MarkdownAnalysisParts parts, string profile) =>
        MarkdownParser.Analyze(text, parts, "candidates", "input.md", options: new MarkdownParseOptions(profileId: profile));
}
