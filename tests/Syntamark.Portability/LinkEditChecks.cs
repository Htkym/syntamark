using Syntamark;

public sealed class LinkEditChecks
{
    [Fact]
    public void GuardedEditsPreserveLinksAndSharedReferenceTargets()
    {
        const string destination = "https://example.test/dir a(b)<c>\\d[😀]'\"`?a=1&copy;=2|3%2f#節";
        var inputs = new[] {
            "[guide](old.md \"keep\")\r\n\r\n`[code](old.md)`\r\n\r\n```md\r\n[code](old.md)\r\n```\r\n",
            "![alt](<old.md> 'keep')",
            "\uFEFF---\r\ntitle: hidden\r\n---\r\n[empty]()\r\n",
            "[a][r] ![b][r]\r\n\r\n[r]: old.md \"keep\"\r\n",
            "> [a][r]\r\n>\r\n> [r]: <old.md> 'keep'\r\n",
            "| A | B |\r\n| --- | --- |\r\n| [guide](old.md \"keep\") | other |\r\n",
        };
        foreach (var profile in new[] { MarkdownProfile.Documentation, MarkdownProfile.CommonMark })
        {
            var options = new MarkdownParseOptions(profileId: profile);
            foreach (var input in inputs)
            {
                var source = new SourceSnapshot("guide.md", "r1", input);
                var before = MarkdownParser.Analyze(input, MarkdownAnalysisParts.Links, "edits", source.SourceId, source.Version, options, TestContext.Current.CancellationToken);
                Assert.True(before.Status == MarkdownParseStatus.Complete && before.Links!.Count > 0, "Fixture did not yield complete link facts.");
                var index = before.Links!.ToList().FindIndex(link => link.Kind != MarkdownLinkKind.ReferenceDefinition);
                Assert.True(MarkdownLinkEdits.TryCreateDestinationEdit(source, before, index, destination, out var edit, out var reason, TestContext.Current.CancellationToken) && reason == MarkdownLinkEditFailure.None && edit!.IsApplicable(source), "Expected a guarded destination edit.");
                var range = edit!.Target.Span;
                var changed = input.Remove(range.Start, range.Length).Insert(range.Start, edit.Replacement);
                var after = MarkdownParser.Analyze(changed, MarkdownAnalysisParts.Links, "edits", source.SourceId, "r2", options, TestContext.Current.CancellationToken);
                Assert.True(after.Status == MarkdownParseStatus.Complete && after.Links!.Count == before.Links!.Count,
                    "Editing a destination changed link recognition.");
                for (var i = 0; i < before.Links!.Count; i++)
                {
                    var old = before.Links[i];
                    var current = after.Links![i];
                    Assert.True(current.Kind == old.Kind && current.Resolution == old.Resolution && current.Image == old.Image
                        && current.Label.Text == old.Label.Text && current.Title == old.Title && current.ReferenceLabel == old.ReferenceLabel,
                        "Editing a destination changed label, title, image or reference semantics.");
                    Assert.True(current.Target == (old.TargetRawSpan == range ? destination : old.Target),
                        "Reparsed destination differs from the unescaped request.");
                    if (old.TargetRawSpan == range)
                    {
                        Assert.True(MarkdownLinkEdits.TryCreateDestinationEdit(source, before, i, destination, out var shared, out _, TestContext.Current.CancellationToken) && shared!.Target.Span == range && shared.Replacement == edit.Replacement,
                            "Shared reference uses and the definition must propose the same edit.");
                    }
                }
            }
        }

        const string raw = "[guide](old.md)";
        var snapshot = new SourceSnapshot("guide.md", "r1", raw);
        var analysis = MarkdownParser.Analyze(raw, MarkdownAnalysisParts.Links, "edits", snapshot.SourceId, snapshot.Version, cancellationToken: TestContext.Current.CancellationToken);
        Reject(new SourceSnapshot("other.md", "r1", raw), analysis, 0, "next", MarkdownLinkEditFailure.SnapshotMismatch);
        Reject(new SourceSnapshot("guide.md", "r2", raw), analysis, 0, "next", MarkdownLinkEditFailure.SnapshotMismatch);
        Reject(new SourceSnapshot("guide.md", "r1", raw + "x"), analysis, 0, "next", MarkdownLinkEditFailure.SnapshotMismatch);
        Reject(snapshot, MarkdownParser.Analyze(raw, MarkdownAnalysisParts.Syntax, "edits", "guide.md", "r1", cancellationToken: TestContext.Current.CancellationToken), 0, "next",
            MarkdownLinkEditFailure.LinksUnavailable);
        Reject(snapshot, MarkdownParser.Analyze(raw, MarkdownAnalysisParts.Links, "edits", "guide.md", "r1",
            new MarkdownParseOptions(maxScanUnits: 1), TestContext.Current.CancellationToken), 0, "next", MarkdownLinkEditFailure.AnalysisIncomplete);
        Reject(snapshot, analysis, -1, "next", MarkdownLinkEditFailure.LinkNotFound);
        Reject(snapshot, analysis, 1, "next", MarkdownLinkEditFailure.LinkNotFound);
        Reject(snapshot, analysis, 0, "", MarkdownLinkEditFailure.EmptyDestination);
        foreach (var invalid in new[] { "a\nb", "a\tb", "a\0b", "\uD800", "a\u007fb" })
            Reject(snapshot, analysis, 0, invalid, MarkdownLinkEditFailure.InvalidDestination);
        foreach (var item in new[] { ("[missing][ref]", MarkdownLinkEditFailure.UnresolvedReference),
            ("<https://example.test/>", MarkdownLinkEditFailure.UnsupportedLinkKind),
            ("<a@example.test>", MarkdownLinkEditFailure.UnsupportedLinkKind) })
        {
            var source = new SourceSnapshot("guide.md", "r1", item.Item1);
            var parsed = MarkdownParser.Analyze(source.Text, MarkdownAnalysisParts.Links, "edits", source.SourceId, source.Version, cancellationToken: TestContext.Current.CancellationToken);
            Reject(source, parsed, 0, "next", item.Item2);
        }

        const string body = "---\r\ntitle: literal\r\n---\r\n[guide](old.md)\r\n\r\nNote[^a].\r\n\r\n[^a]: Kept.\r\n";
        var bodySource = new SourceSnapshot("expanded.md", "r1", body);
        var bodyOptions = new MarkdownParseOptions(MarkdownInputKind.Body, profileId: MarkdownProfile.Documentation);
        var bodyAnalysis = MarkdownParser.Analyze(body, MarkdownAnalysisParts.All | MarkdownAnalysisParts.UnsupportedSyntax, "edits", bodySource.SourceId, bodySource.Version, bodyOptions, TestContext.Current.CancellationToken);
        Assert.True(bodyAnalysis.FrontMatter!.State == MarkdownFrontMatterState.Absent && bodyAnalysis.BodySpan == new SourceSpan(0, body.Length),
            "Body input must not consume transformed text as front matter.");
        Assert.True(MarkdownLinkEdits.TryCreateDestinationEdit(bodySource, bodyAnalysis, 0, destination, out var bodyEdit, out _, TestContext.Current.CancellationToken),
            "Body/profile identity must remain usable for edits.");
        var bodyChanged = body.Remove(bodyEdit!.Target.Span.Start, bodyEdit.Target.Span.Length).Insert(bodyEdit.Target.Span.Start, bodyEdit.Replacement);
        var bodyReparsed = MarkdownParser.Analyze(bodyChanged, bodyAnalysis.RequestedParts, "edits", bodySource.SourceId, "r2", bodyOptions, TestContext.Current.CancellationToken);
        Assert.True(bodyReparsed.FrontMatter!.State == MarkdownFrontMatterState.Absent && bodyReparsed.ProfileId == MarkdownProfile.Documentation
            && bodyReparsed.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).Count(node => node.Kind == MarkdownSyntaxKind.FootnoteDefinition) == 1,
            "Destination edits must preserve the body profile and footnotes.");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try
        {
            MarkdownLinkEdits.TryCreateDestinationEdit(snapshot, analysis, 0, "next", out _, out _, cancelled.Token);
            throw new InvalidOperationException("Cancellation was ignored.");
        }
        catch (OperationCanceledException) { }
    }

    private static void Reject(SourceSnapshot source, MarkdownAnalysisResult analysis, int index, string destination, MarkdownLinkEditFailure expected)
        => Assert.True(!MarkdownLinkEdits.TryCreateDestinationEdit(source, analysis, index, destination, out var edit, out var failure)
            && edit is null && failure == expected, "Expected edit rejection: " + expected);
}
