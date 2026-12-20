using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Syntamark;

public sealed class AnalysisChecks
{
    private const string Scope = "analysis";
    private const string Source = "selected.md";
    private const string Version = "snapshot-😀";
    private const string CommonMark = MarkdownProfile.CommonMark;
    private const string Documentation = MarkdownProfile.Documentation;
    private const MarkdownAnalysisParts CommonFacts = MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Links | MarkdownAnalysisParts.Fences;
    private static readonly MarkdownAnalysisParts[] Parts =
    {
        MarkdownAnalysisParts.FrontMatter, MarkdownAnalysisParts.Headings, MarkdownAnalysisParts.Sections,
        MarkdownAnalysisParts.Links, MarkdownAnalysisParts.Fences, MarkdownAnalysisParts.TextRegions, MarkdownAnalysisParts.CodeSpans,
        MarkdownAnalysisParts.Directives, MarkdownAnalysisParts.Syntax,
    };
    private const string Mixed = "\uFEFFintro\r\n\r\n# A &amp; \\*😀\r\n\r\n"
        + "[use][R] and <https://example.test/a?x=1&y=2> and [empty]()\r\n\r\n"
        + "## Child\r\n\r\ntext <span data-x='[bad](/wrong)'>[ok](/right)</span>\r\n\r\n"
        + "```cs\r\nx & y\r\n```\r\n\r\n# Tail\r\n\r\n[R]: /ref?a=1&amp;b=2 \"Guide\"\r\n";

    [Fact]
    public void SelectedResultsMatchFullFactsAndReportMissingParts()
    {
        foreach (var profile in new[] { Documentation, CommonMark })
        {
            var options = new MarkdownParseOptions(profileId: profile);
            var full = MarkdownParser.Parse(Mixed, Scope, Source, Version, options, TestContext.Current.CancellationToken);
            var fullSyntax = MarkdownParser.ParseWithSyntax(Mixed, Scope, Source, Version, options, TestContext.Current.CancellationToken);
            var allFacts = MarkdownParser.Analyze(Mixed, MarkdownAnalysisParts.AllFacts, Scope, Source, Version, options, TestContext.Current.CancellationToken);
            var all = MarkdownParser.Analyze(Mixed, MarkdownAnalysisParts.All, Scope, Source, Version, options, TestContext.Current.CancellationToken);
            Equal(full, allFacts.Document, profile + ": AllFacts preserves the Parse contract");
            Equal(fullSyntax.Facts, all.Document, profile + ": All preserves the ParseWithSyntax facts contract");
            Equal(fullSyntax.Root, all.Root, profile + ": All preserves the syntax tree");
            Assert.True(allFacts.Root is null && allFacts.GetAvailability(MarkdownAnalysisParts.Syntax) == MarkdownAnalysisAvailability.NotRequested,
                profile + ": AllFacts does not request a tree");

            foreach (var selection in Parts.Concat(new[] { MarkdownAnalysisParts.None, CommonFacts, MarkdownAnalysisParts.AllFacts, MarkdownAnalysisParts.All }))
            {
                var selected = MarkdownParser.Analyze(Mixed, selection, Scope, Source, Version, options, TestContext.Current.CancellationToken);
                Assert.True(selected.RequestedParts == selection && selected.AnalysisSchemaVersion == 1,
                    profile + ": normalized request metadata");
                Assert.True(selected.ScopeId == Scope && selected.SourceId == Source && selected.SourceVersion == Version
                    && selected.ParserVersion == full.ParserVersion && selected.ProfileId == profile
                    && selected.ContractVersion == full.ContractVersion && selected.OptionsHash == full.OptionsHash
                    && selected.TextHash == (selection == MarkdownAnalysisParts.FrontMatter ? null : full.TextHash)
                    && selected.BodySpan == full.BodySpan,
                    profile + ": selected request preserves input and parser identity");
                foreach (var part in Parts)
                {
                    var requested = (selection & part) != 0;
                    var output = Output(selected, part);
                    if (!requested)
                        Assert.True(output is null && selected.GetAvailability(part) == MarkdownAnalysisAvailability.NotRequested,
                            profile + ": omitted " + part + " is not a confirmed empty result");
                    else
                    {
                        Assert.True(output is not null && selected.GetAvailability(part) is MarkdownAnalysisAvailability.Complete or MarkdownAnalysisAvailability.Partial,
                            profile + ": requested " + part + " is eagerly available");
                        Equal(part == MarkdownAnalysisParts.Syntax ? fullSyntax.Root : Output(full, part), output,
                            profile + ": selected " + part + " equals its full result");
                    }
                }
            }

            var common = MarkdownParser.Analyze(Mixed, CommonFacts, Scope, Source, Version, options, TestContext.Current.CancellationToken);
            Assert.True((int)CommonFacts == 26 && common.AnalysisHash == Hash("{\"analysisSchemaVersion\":1,\"optionsHash\":\""
                + full.OptionsHash + "\",\"requestedParts\":26}"), profile + ": canonical decimal request identity");
            var none = MarkdownParser.Analyze(Mixed, MarkdownAnalysisParts.None, Scope, Source, Version, options, TestContext.Current.CancellationToken);
            Assert.True(none.AnalysisHash == Hash("{\"analysisSchemaVersion\":1,\"optionsHash\":\""
                + full.OptionsHash + "\",\"requestedParts\":0}") && none.AnalysisHash != common.AnalysisHash
                && none.OptionsHash == common.OptionsHash && none.Coverage is not null && none.Diagnostics is not null,
                profile + ": None is a valid distinct metadata request");
            var reordered = MarkdownParser.Analyze(Mixed, MarkdownAnalysisParts.Fences | MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Links, Scope, Source, Version, options, TestContext.Current.CancellationToken);
            Assert.True(reordered.AnalysisHash == common.AnalysisHash, profile + ": flag spelling cannot change identity");

            var heading = common.Headings!.First();
            Assert.True(heading.Text.Text == "A & *😀", profile + ": decoded heading includes entity, escape and surrogate pair");
            var entity = heading.Text.Map(new SourceSpan(2, 1));
            Assert.True(entity.Precision == MarkdownMappingPrecision.CoveringTokens
                && entity.RawFragments.SequenceEqual(new[] { At(Mixed, "&amp;") }), profile + ": selected heading retains atomic entity mapping");
            var selectedLinks = common.Links ?? throw new InvalidOperationException("Selected links were unavailable.");
            Assert.True(!selectedLinks.Any(link => link.Target == "/wrong") && selectedLinks.Any(link => link.Target == "/right"),
                profile + ": link selection keeps the opaque attribute barrier");

            var syntaxOnly = MarkdownParser.Analyze(Mixed, MarkdownAnalysisParts.Syntax, Scope, Source, Version, options, TestContext.Current.CancellationToken);
            var root = syntaxOnly.Root ?? throw new InvalidOperationException("Syntax-only lost its root.");
            Assert.True(root.RawSpan == new SourceSpan(0, Mixed.Length) && root.GetRawText() == Mixed
                && syntaxOnly.Links is null && syntaxOnly.Headings is null, profile + ": syntax is owned without publishing dependencies");
            var reference = root.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.Link
                && string.Equals(node.ReferenceLabel, "R", StringComparison.OrdinalIgnoreCase));
            Assert.True(reference.RawSpan == At(Mixed, "[use][R]") && reference.Target == "/ref?a=1&b=2"
                && reference.TargetRawSpan == At(Mixed, "/ref?a=1&amp;b=2")
                && reference.TargetRawSpan!.Value.Start > reference.RawSpan!.Value.End
                && reference.Children.All(child => child.RawSpan is not { } span || span.End <= reference.RawSpan.Value.End),
                profile + ": syntax-only forward definition is a semantic edge, not a child");
            var autolink = root.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.Autolink);
            Assert.True(autolink.TargetRawSpan == At(Mixed, "https://example.test/a?x=1&y=2"),
                profile + ": syntax-only autolink retains its content location");
            var empty = root.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.Link && node.Target == "");
            Assert.True(empty.TargetRawSpan == new SourceSpan(At(Mixed, "[empty]()").Start + "[empty](".Length, 0),
                profile + ": syntax-only known empty destination is not an unknown range");

            var emptyResult = MarkdownParser.Analyze("plain\r\n", CommonFacts, Scope, "empty.md", options: options, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(emptyResult.Status == MarkdownParseStatus.Complete && emptyResult.Headings is { Count: 0 }
                && emptyResult.Links is { Count: 0 } && emptyResult.Fences is { Count: 0 }
                && new[] { MarkdownAnalysisParts.Headings, MarkdownAnalysisParts.Links, MarkdownAnalysisParts.Fences }
                    .All(part => emptyResult.GetAvailability(part) == MarkdownAnalysisAvailability.Complete),
                profile + ": requested empty collections confirm completed absence");

            var limited = MarkdownParser.Analyze("# H\r\n", MarkdownAnalysisParts.All, Scope, "limited.md", options: new MarkdownParseOptions(maxScanUnits: 1, profileId: profile), cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(limited.Status == MarkdownParseStatus.Partial && limited.Diagnostics.Any(d => d.Id == "LMD003")
                && limited.GetAvailability(MarkdownAnalysisParts.Headings) == MarkdownAnalysisAvailability.Partial
                && limited.Root is null && limited.GetAvailability(MarkdownAnalysisParts.Syntax) == MarkdownAnalysisAvailability.Unavailable,
                profile + ": resource stop cannot become complete absence or an empty tree");

            foreach (var failure in new[]
            {
                (Input: "\uD800", Options: options, Diagnostic: "LMD001"),
                (Input: "# H", Options: new MarkdownParseOptions(maxInputUtf16: 1, profileId: profile), Diagnostic: "LMD002"),
            })
            {
                var failed = MarkdownParser.Analyze(failure.Input, MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Syntax, Scope, "failed.md", options: failure.Options, cancellationToken: TestContext.Current.CancellationToken);
                Assert.True(failed.Status == MarkdownParseStatus.Failed && failed.Diagnostics.Any(d => d.Id == failure.Diagnostic)
                    && failed.Headings is null && failed.Root is null
                    && failed.GetAvailability(MarkdownAnalysisParts.Headings) == MarkdownAnalysisAvailability.Unavailable
                    && failed.GetAvailability(MarkdownAnalysisParts.Syntax) == MarkdownAnalysisAvailability.Unavailable
                    && failed.GetAvailability(MarkdownAnalysisParts.Links) == MarkdownAnalysisAvailability.NotRequested,
                    profile + ": input rejection differs from omitted and empty results");
            }
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            Assert.Throws<OperationCanceledException>(() => MarkdownParser.Analyze(Mixed, CommonFacts, Scope, Source,
                options: options, cancellationToken: canceled.Token));
        }

        foreach (var invalid in new[] { (MarkdownAnalysisParts)int.MinValue, (MarkdownAnalysisParts)(-1) })
            Assert.Throws<ArgumentOutOfRangeException>(() => MarkdownParser.Analyze("plain", invalid, Scope, Source, cancellationToken: TestContext.Current.CancellationToken));
        var valid = MarkdownParser.Analyze("plain", MarkdownAnalysisParts.None, Scope, Source, cancellationToken: TestContext.Current.CancellationToken);
        foreach (var invalid in new[] { MarkdownAnalysisParts.None, MarkdownAnalysisParts.AllFacts, MarkdownAnalysisParts.All,
            MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Links, (MarkdownAnalysisParts)int.MinValue, (MarkdownAnalysisParts)(-1) })
            Assert.Throws<ArgumentOutOfRangeException>(() => valid.GetAvailability(invalid));
        var failedNone = MarkdownParser.Analyze("\uD800", MarkdownAnalysisParts.None, Scope, "none-failed.md", cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(failedNone.Status == MarkdownParseStatus.Failed && failedNone.Diagnostics.Any(d => d.Id == "LMD001")
            && Parts.All(part => failedNone.GetAvailability(part) == MarkdownAnalysisAvailability.NotRequested),
            "None still performs mandatory input validation");
    }

    [Fact]
    public void SectionsOnly()
    {
        const string raw = "# A\r\nx\r\n## B\r\ny\r\n# C\r\nz\r\n";
        foreach (var profile in new[] { Documentation, CommonMark })
        {
            var result = MarkdownParser.Analyze(raw, MarkdownAnalysisParts.Sections, Scope, "sections.md", options: new MarkdownParseOptions(profileId: profile), cancellationToken: TestContext.Current.CancellationToken);
            var sections = result.Sections ?? throw new InvalidOperationException("Sections-only lost its output.");
            Assert.True(result.GetAvailability(MarkdownAnalysisParts.Sections) == MarkdownAnalysisAvailability.Complete
                && result.Headings is null && result.GetAvailability(MarkdownAnalysisParts.Headings) == MarkdownAnalysisAvailability.NotRequested,
                profile + ": section dependencies are not requested headings");
            var expected = new[]
            {
                (Key: "preamble", Parent: (string?)null, Heading: (string?)null, Direct: new SourceSpan(0, 0), Tree: new SourceSpan(0, 0)),
                (Key: "section-0", Parent: (string?)null, Heading: (string?)"heading-0", Direct: new SourceSpan(5, 3), Tree: new SourceSpan(0, 17)),
                (Key: "section-1", Parent: (string?)"section-0", Heading: (string?)"heading-1", Direct: new SourceSpan(14, 3), Tree: new SourceSpan(8, 9)),
                (Key: "section-2", Parent: (string?)null, Heading: (string?)"heading-2", Direct: new SourceSpan(22, 3), Tree: new SourceSpan(17, 8)),
            };
            Assert.True(sections.Count == expected.Length, profile + ": expected section count");
            for (var i = 0; i < expected.Length; i++)
                Assert.True(sections[i].LocalKey == expected[i].Key && sections[i].ParentLocalKey == expected[i].Parent
                    && sections[i].HeadingLocalKey == expected[i].Heading && sections[i].DirectBodySpan == expected[i].Direct
                    && sections[i].SubtreeSpan == expected[i].Tree, profile + ": independently specified section " + i);
        }
    }

    [Fact]
    public void BoundaryOnlyScansSkipYamlValidationButRespectUnterminatedHeaders()
    {
        var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
        const string duplicate = "---\r\na: 1\r\na: 2\r\n---\r\n# After\r\n";
        var selected = MarkdownParser.Analyze(duplicate, MarkdownAnalysisParts.Headings, Scope, "yaml.md", options: options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Null(selected.FrontMatter);
        Assert.Equal(MarkdownAnalysisAvailability.NotRequested, selected.GetAvailability(MarkdownAnalysisParts.FrontMatter));
        Assert.Empty(selected.Diagnostics);
        Assert.Equal("After", Assert.Single(selected.Headings!).Text.Text);
        var invalid = MarkdownParser.Analyze(duplicate, MarkdownAnalysisParts.FrontMatter | MarkdownAnalysisParts.Headings,
            Scope, "yaml.md", options: options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(invalid.Diagnostics, diagnostic => diagnostic.Id == "LMD005" && diagnostic.Reason == "duplicateKey");
        Assert.Equal("After", Assert.Single(invalid.Headings!).Text.Text);
        var none = MarkdownParser.Analyze(duplicate, MarkdownAnalysisParts.None, Scope, "yaml-none.md", options: options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Empty(none.Diagnostics);
        Assert.All(Parts, part => Assert.Equal(MarkdownAnalysisAvailability.NotRequested, none.GetAvailability(part)));
        var unterminated = MarkdownParser.Analyze("---\r\na: value\r\n# Hidden\r\n", MarkdownAnalysisParts.Headings, Scope, "unterminated.md", options: options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(unterminated.BodySpan is null && unterminated.Diagnostics.Any(d => d.Id == "LMD004")
            && (unterminated.Headings is null || unterminated.Headings.Count == 0)
            && unterminated.GetAvailability(MarkdownAnalysisParts.Headings) != MarkdownAnalysisAvailability.Complete,
            "Unrequested unterminated YAML never becomes parsed Markdown body");
    }

    private static object? Output(object value, MarkdownAnalysisParts part) => value.GetType().GetProperty(part switch
    {
        MarkdownAnalysisParts.FrontMatter => "FrontMatter",
        MarkdownAnalysisParts.Headings => "Headings",
        MarkdownAnalysisParts.Sections => "Sections",
        MarkdownAnalysisParts.Links => "Links",
        MarkdownAnalysisParts.Fences => "Fences",
        MarkdownAnalysisParts.TextRegions => "TextRegions",
        MarkdownAnalysisParts.CodeSpans => "CodeSpans",
        MarkdownAnalysisParts.Directives => "Directives",
        MarkdownAnalysisParts.Syntax => "Root",
        _ => throw new ArgumentOutOfRangeException(nameof(part)),
    })!.GetValue(value);

    private static SourceSpan At(string raw, string token)
    {
        var start = raw.IndexOf(token, StringComparison.Ordinal);
        Assert.True(start >= 0, "Missing independent fixture token: " + token);
        return new SourceSpan(start, token.Length);
    }
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    private static void Equal(object? expected, object? actual, string message) => Assert.True(Json(expected) == Json(actual), message);
    private static string Json(object? value) => value is null ? "null" : JsonSerializer.Serialize(value, value.GetType());
}
