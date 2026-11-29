using System.Text.Json;
using Syntamark.Compilation;

internal static class ResourceLimitChecks
{
    private const string Scope = "safety-session";
    private const string Source = "session.md";
    private const MdAnalysisParts Selection = MdAnalysisParts.TextRegions;
    private const int InputBound = 64;
    private const int ScanBound = 4096;
    private const int OutputBound = 512;

    internal static int MinimumComplete(int upper, Func<int, bool> completes)
    {
        var lower = 1;
        while (lower < upper)
        {
            var middle = lower + (upper - lower) / 2;
            if (completes(middle))
                upper = middle;
            else
                lower = middle + 1;
        }
        return lower;
    }

    internal static void RunSessions(string profile)
    {
        foreach (var selected in new[] { false, true })
        {
            var cases = 0;
            var scanStops = 0;
            var outputStops = 0;
            var inputStops = 0;
            foreach (var lineBreak in new[] { "\n", "\r\n", "\r" })
                foreach (var first in new[] { "Alpha", "Alpha 😀" })
                    foreach (var replacement in new[] { "X", "Longer beta [link](/u) with **bold**" })
                    {
                        var prefix = first + lineBreak + lineBreak;
                        var suffix = lineBreak + lineBreak + "Gamma";
                        var before = prefix + "Beta" + suffix;
                        var after = prefix + replacement + suffix;
                        MdTextEdit[] edits = [new(new MdRawRange(prefix.Length, "Beta".Length), replacement)];

                        var generous = new MdOptions(maxInputUtf16: InputBound, maxOutputItems: OutputBound,
                            maxScanUnits: ScanBound, profileId: profile);
                        Compare(generous, MdParseStatus.Complete, requireReuse: true);
                        cases++;

                        if (after.Length > before.Length)
                        {
                            var input = new MdOptions(maxInputUtf16: before.Length, maxOutputItems: OutputBound,
                                maxScanUnits: ScanBound, profileId: profile);
                            if (Compare(input, MdParseStatus.Failed, "input"))
                                inputStops++;
                        }

                        scanStops += CheckBoundary("scan", ScanBound);
                        outputStops += CheckBoundary("output", OutputBound);

                        int CheckBoundary(string reason, int upper)
                        {
                            MdOptions Options(int limit) => new(maxInputUtf16: InputBound,
                                maxOutputItems: reason == "output" ? limit : OutputBound,
                                maxScanUnits: reason == "scan" ? limit : ScanBound, profileId: profile);

                            var minimum = MinimumComplete(upper, limit => Fresh(after, Options(limit), selected).Status == MdParseStatus.Complete);
                            if (minimum <= 1 || minimum >= upper)
                                throw new InvalidOperationException($"{profile}/{Mode(selected)}/{reason}: fixture does not straddle a resource boundary.");

                            var entered = Compare(Options(minimum - 1), MdParseStatus.Partial, reason);
                            Compare(Options(minimum), MdParseStatus.Complete);
                            Compare(Options(minimum + 1), MdParseStatus.Complete);
                            return entered ? 1 : 0;
                        }

                        bool Compare(MdOptions options, MdParseStatus status, string? reason = null, bool requireReuse = false)
                        {
                            var expected = Fresh(after, options, selected);
                            var (initial, actual, reused, rebased) = Apply(before, edits, options, selected);
                            if (MatchesLimit(expected, status, reason) && MatchesLimit(actual, status, reason)
                                && actual.Coverage.RawPositions == expected.Coverage.RawPositions
                                && actual.Coverage.Reasons.SequenceEqual(expected.Coverage.Reasons)
                                && DiagnosticKinds(actual).SequenceEqual(DiagnosticKinds(expected))
                                && actual.TextHash == expected.TextHash
                                && (!requireReuse || initial == MdParseStatus.Complete && reused == 2 && rebased == 1))
                                return initial == MdParseStatus.Complete;

                            throw new InvalidOperationException(JsonSerializer.Serialize(new
                            {
                                property = "session-resource-limits",
                                profile,
                                mode = Mode(selected),
                                before,
                                edit = new { start = prefix.Length, length = "Beta".Length, replacement },
                                after,
                                options.MaxInputUtf16,
                                options.MaxScanUnits,
                                options.MaxOutputItems,
                                options.MaxNestingDepth,
                                requiredStatus = status.ToString(),
                                reason,
                                requireReuse,
                                initial = initial.ToString(),
                                canonical = Describe(expected),
                                session = Describe(actual),
                                reused,
                                rebased,
                            }));
                        }
                    }

            if (scanStops == 0 || outputStops == 0 || inputStops == 0)
                throw new InvalidOperationException($"{profile}/{Mode(selected)}: a limit was never crossed from a complete session.");
            Console.WriteLine(JsonSerializer.Serialize(new { profile, mode = Mode(selected), cases, scanStops, outputStops, inputStops }));
        }
    }

    private static string Mode(bool selected) => selected ? "selected-text-regions" : "full-syntax";

    private static MdDocumentFacts Fresh(string raw, MdOptions options, bool selected) => selected
        ? MdParser.AnalyzeWithBlocks(raw, Selection, Scope, Source, "new", options, CancellationToken.None).PublishSelected(static facts => facts)
        : MdParser.ParseWithSyntax(raw, Scope, Source, "new", options, CancellationToken.None).Facts;

    private static (MdParseStatus Initial, MdDocumentFacts Facts, int Reused, int Rebased) Apply(
        string raw, MdTextEdit[] edits, MdOptions options, bool selected)
    {
        if (selected)
        {
            var previous = MdParseSession.CreateForAnalysis(raw, Selection, Scope, Source, "old", options, CancellationToken.None);
            var next = previous.ApplyEdits(previous.Analysis.TextHash, edits, "new", null, CancellationToken.None);
            return (previous.Analysis.Status, next.Analysis.PublishSelected(static facts => facts), next.ReusedBlocks, next.RebasedBlocks);
        }

        var initial = MdParseSession.Create(raw, Scope, Source, "old", options, CancellationToken.None);
        var updated = initial.ApplyEdits(initial.Document.Facts.TextHash, edits, "new", null, CancellationToken.None);
        return (initial.Document.Facts.Status, updated.Document.Facts, updated.ReusedBlocks, updated.RebasedBlocks);
    }

    private static bool MatchesLimit(MdDocumentFacts facts, MdParseStatus status, string? reason) => facts.Status == status && status switch
    {
        MdParseStatus.Failed => facts.TextHash is null && facts.Diagnostics is [{ Origin: "input", Reason: "input" }],
        MdParseStatus.Partial => reason is not null && facts.Coverage.RawPositions != MdCoverageState.Complete
            && facts.Coverage.Reasons.Contains(reason)
            && facts.Diagnostics.Count(d => d.Origin == "resource") == 1
            && facts.Diagnostics.Any(d => d.Origin == "resource" && d.Reason == reason),
        _ => !facts.Diagnostics.Any(d => d.Origin == "resource"),
    };

    private static IEnumerable<(string Id, string Origin, string Reason)> DiagnosticKinds(MdDocumentFacts facts) =>
        facts.Diagnostics.Select(d => (d.Id, d.Origin, d.Reason));

    private static object Describe(MdDocumentFacts facts) => new
    {
        status = facts.Status.ToString(),
        rawCoverage = facts.Coverage.RawPositions.ToString(),
        coverageReasons = facts.Coverage.Reasons,
        diagnostics = facts.Diagnostics.Select(d => new { d.Origin, d.Reason }),
        facts.TextHash,
    };
}
