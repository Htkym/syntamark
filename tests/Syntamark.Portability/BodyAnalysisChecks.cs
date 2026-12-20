using System.Text.Json;
using Syntamark;

public sealed class BodyAnalysisChecks
{
    private const MarkdownAnalysisParts Parts = MarkdownAnalysisParts.FrontMatter | MarkdownAnalysisParts.Headings
        | MarkdownAnalysisParts.Links | MarkdownAnalysisParts.Syntax;
    private const string Markers = "---\r\nTitle 😀\r\n---\r\n\r\n# Tail\r\n";
    private const string Snapshot = "\uFEFF---\r\n\r\n# Tail &amp; \\*😀\r\n\r\n[go](doc😀.md)\r\n";

    [Fact]
    public void BodyModePreservesRawMarkersAndInputIdentity()
    {
        var bodyOptions = new MarkdownParseOptions(MarkdownInputKind.Body, profileId: MarkdownProfile.Documentation);
        foreach (var raw in new[] { Markers, Snapshot })
        {
            var body = MarkdownParser.Analyze(raw, Parts, "body", "input.md", options: bodyOptions, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(body.Status == MarkdownParseStatus.Complete && body.Root!.GetRawText() == raw && body.BodySpan == new SourceSpan(0, raw.Length)
                && body.FrontMatter is { State: MarkdownFrontMatterState.Absent, OpeningSpan: null, YamlSpan: null, ClosingSpan: null, Root: null }
                && !body.Diagnostics.Any(diagnostic => diagnostic.Id is "LMD004" or "LMD005"),
                "Body input must preserve the complete snapshot without recognizing a front matter envelope.");
            if (raw == Markers)
            {
                Assert.True(body.Root!.Children[0].Kind == MarkdownSyntaxKind.ThematicBreak
                    && body.Root.Children[0].RawSpan == new SourceSpan(0, 3)
                    && body.Headings!.Select(heading => heading.RawLevel).SequenceEqual(new[] { 2, 1 })
                    && body.Headings![0].RawSpan == At(raw, "Title 😀\r\n---"),
                    "Leading delimiter lines must remain Markdown thematic and setext syntax in Body mode.");
            }
            else
            {
                Assert.True(body.Root!.Children[0].Kind == MarkdownSyntaxKind.Paragraph
                    && body.Root.Children[0].RawSpan == new SourceSpan(0, 4)
                    && body.Headings!.Single().RawSpan == At(raw, "# Tail &amp; \\*😀")
                    && body.Headings!.Single().Text.Text == "Tail & *😀"
                    && body.Links!.Single().TargetRawSpan == At(raw, "doc😀.md")
                    && body.GetLinePosition(body.Links!.Single().RawSpan.Start) == new MarkdownLinePosition(5, 1),
                    "A leading BOM, CRLF and surrogate pairs must keep their original UTF-16 positions.");
            }
        }

        var ordinary = MarkdownParser.Analyze(Snapshot, Parts, "body", "input.md", cancellationToken: TestContext.Current.CancellationToken);
        foreach (var options in new[] { new MarkdownParseOptions(), new MarkdownParseOptions(MarkdownFrontMatterRecovery.None),
            new MarkdownParseOptions(MarkdownInputKind.Document) })
        {
            var document = MarkdownParser.Analyze(Snapshot, Parts, "body", "input.md", options: options, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(options.InputKind == MarkdownInputKind.Document && document.OptionsHash == ordinary.OptionsHash
                && document.AnalysisHash == ordinary.AnalysisHash,
                "The existing constructors and explicit Document mode must retain default cache identities.");
        }
        var bodyResult = MarkdownParser.Analyze(Snapshot, Parts, "body", "input.md", options: bodyOptions, cancellationToken: TestContext.Current.CancellationToken);
        var recovery = MarkdownParser.Analyze(Snapshot, Parts, "body", "input.md", options: new MarkdownParseOptions(MarkdownInputKind.Body, MarkdownFrontMatterRecovery.TreatAsBody, profileId: MarkdownProfile.Documentation), cancellationToken: TestContext.Current.CancellationToken);
        var envelope = MarkdownParser.Analyze(Snapshot, Parts, "body", "input.md", options: new MarkdownParseOptions(profileId: MarkdownProfile.Documentation), cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(envelope.OptionsHash, bodyResult.OptionsHash);
        Assert.NotEqual(envelope.AnalysisHash, bodyResult.AnalysisHash);
        Assert.Equal(JsonSerializer.Serialize(bodyResult), JsonSerializer.Serialize(recovery));

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<ArgumentOutOfRangeException>(() => new MarkdownParseOptions((MarkdownInputKind)(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MarkdownParseOptions((MarkdownFrontMatterRecovery)(-1)));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            MarkdownParser.Analyze(Snapshot, Parts, "body", "input.md", options: bodyOptions, cancellationToken: canceled.Token));
    }

    [Fact]
    public void InterruptedAnalysisDoesNotPublishIncompleteRenderingBlocks()
    {
        const string raw = "# Guide\n\nA paragraph.\n";
        var result = MarkdownParser.Analyze(raw, MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Syntax, "body", "limited.md", options: new MarkdownParseOptions(MarkdownInputKind.Body, maxScanUnits: 1), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(MarkdownParseStatus.Partial, result.Status);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "LMD003" && diagnostic.Reason == "scan");
        Assert.Null(result.Root);
        Assert.Empty(result.Headings!);
    }

    private static SourceSpan At(string raw, string token) => new(raw.IndexOf(token, StringComparison.Ordinal), token.Length);
}
