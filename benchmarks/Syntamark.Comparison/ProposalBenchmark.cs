#if SYNTAMARK_V3
extern alias v3;
using V3 = v3::Syntamark;
#endif
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Syntamark;
using Document = Syntamark.MarkdownDocument;
using Span = Syntamark.SourceSpan;

internal static class ProposalBenchmark
{
    private const int Warmup = 4;
    private const int Rounds = 15;
    private const string Scope = "benchmark";
    private const string Id = "page.md";
    private const MarkdownAnalysisParts Selected = MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Links;
    private const MarkdownAnalysisParts Structure = MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Sections | MarkdownAnalysisParts.Fences;
    private static readonly MarkdownParseOptions Options = new(profileId: MarkdownProfile.Documentation);

    internal static void Run(string path)
    {
        var pages = GuideCorpus.Guides();
        var original = GuideCorpus.Design();
        const string marker = "履歴番号 ";
        var markerIndex = original.IndexOf(marker, original.Length / 2, StringComparison.Ordinal);
        Require(markerIndex >= 0, "Design edit position");
        var edit = markerIndex + marker.Length;
        var design = original.Remove(edit, 1).Insert(edit, original[edit] == '9' ? "8" : "9");
        var length = pages.Sum(page => page.Length);
        var lines = pages.Sum(page => page.Split('\n').Count(line => !string.IsNullOrWhiteSpace(line)));
        Require(pages.Length == 45 && length == 96946 && lines == 1810 && design.Length == 175447 && design != original, "Corpus size");
        var builder = new MarkdownPipelineBuilder().UseAdvancedExtensions().UsePreciseSourceLocation();
        var pipeline = builder.Build();
        var counts = pages.Select(page => Validate(page, pipeline)).ToArray();
        var large = Parse(design);
        Complete(large);
        var groups = design.Split("## 配信グループ ").Length - 1;
        Require(groups == 242 && large.Headings.Count == 1 + 2 * groups && large.Links.Count == groups
            && large.Fences.Count == groups && large.CodeSpans.Count == groups, "Edited design");
        Require(counts.Sum(c => c.Links) == 111, "Guide link count");
        var cases = new List<Workload>();
        void Add(string name, Func<string, object> parse, bool edited = false)
        {
            var documents = edited ? [design] : pages;
            cases.Add(new Workload(name, 10, () =>
            {
                for (var i = 0; i < documents.Length; i++)
                    Sink.Value = parse(documents[i]);
            }));
        }
        Add("Guides.Markdig", page => Markdig.Markdown.Parse(page, pipeline));
#if SYNTAMARK_V3
        var baseline = V3.MarkdownParser.Parse(design, Scope, Id);
        Require(baseline.Status == V3.MarkdownParseStatus.Complete && baseline.Diagnostics.Count == 0
            && baseline.Headings.Count == large.Headings.Count && baseline.Fences.Count == groups && baseline.Links.Count == groups,
            "v3 edited design");
        Add("Guides.Parse.v3", page => V3.MarkdownParser.Parse(page, Scope, Id));
        Add("Guides.AST.v3", page => V3.MarkdownParser.ParseWithSyntax(page, Scope, Id));
        Add("Guides.Selected.v3", page => V3.MarkdownParser.Analyze(page,
            V3.MarkdownAnalysisParts.Headings | V3.MarkdownAnalysisParts.Links, Scope, Id));
        Add("Guides.AllFacts.v3", page => V3.MarkdownParser.Analyze(page, V3.MarkdownAnalysisParts.AllFacts, Scope, Id));
        Add("Guides.ScanFrontMatter.v3", page => V3.MarkdownParser.ScanFrontMatter(page));
        Add("Design.Parse.v3", page => V3.MarkdownParser.Parse(page, Scope, Id), true);
#endif
        var escaped = string.Concat(Enumerable.Repeat("<DIV>\n\n[link](a&amp;b\\*c \"&#65;\")\n\n", 128));
        var decoded = Parse(escaped);
        Require(decoded.Status == MarkdownParseStatus.Complete && decoded.Diagnostics is [{ Id: "LMD006" }]
            && decoded.Coverage.UnprojectedRegions.Count(r => r.Kind == "rawHtmlBlock") == 128, "Opaque HTML blocks");
        Require(decoded.Links.Count == 128 && decoded.Links.All(link => link is { Target: "a&b*c", Title: "A" })
            && decoded.TextHash == Hash(escaped), "Escapes and UTF-8 hash");
        cases.Add(new Workload("Escapes.Html.Hash.v4", 40, () => Sink.Value = Parse(escaped).TextHash));
        Add("Guides.Parse.v4", Parse);
        Add("Guides.AST.v4", page => MarkdownParser.ParseWithSyntax(page, Scope, Id, options: Options));
        Add("Guides.FrontOnly.v4", page => MarkdownParser.Analyze(page, MarkdownAnalysisParts.FrontMatter, Scope, Id, options: Options));
        Add("Guides.Structure.v4", page => MarkdownParser.Analyze(page, Structure, Scope, Id, options: Options));
        Add("Guides.Selected.v4", page => MarkdownParser.Analyze(page, Selected, Scope, Id, options: Options));
        Add("Guides.AllFacts.v4", page => MarkdownParser.Analyze(page, MarkdownAnalysisParts.AllFacts, Scope, Id, options: Options));
        Add("Guides.ScanFrontMatter.v4", page => MarkdownParser.ScanFrontMatter(page, Options));
        Add("Design.Parse.v4", Parse, true);
        var middle = pages.OrderBy(page => page.Length).ElementAt(pages.Length / 2);
        cases.Add(new Workload("Guide.Parse.v4", 450, () => Sink.Value = Parse(middle)));
        foreach (var count in new[] { 100, 1000, 10000 })
            AddMaps(cases, count);
        cases.Sort(static (x, y) => StringComparer.Ordinal.Compare(x.Name, y.Name));
        for (var round = -Warmup; round < Rounds; round++)
        {
            foreach (var item in cases)
                item.Measure(round);
            cases.Reverse();
        }
        var rows = cases.Select(item => item.Result()).ToArray();
        var report = new
        {
            utc = DateTime.UtcNow,
            framework = RuntimeInformation.FrameworkDescription,
            os = RuntimeInformation.OSDescription,
            cpu = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"),
            serverGc = System.Runtime.GCSettings.IsServerGC,
            logicalProcessors = Environment.ProcessorCount,
            affinity = OperatingSystem.IsWindows() || OperatingSystem.IsLinux() ? Process.GetCurrentProcess().ProcessorAffinity.ToString("X") : null,
            tieredCompilation = Environment.GetEnvironmentVariable("DOTNET_TieredCompilation"),
            warmupRounds = Warmup,
            measuredRounds = Rounds,
            order = "Ascending workload names on odd measured rounds and descending on even rounds.",
            retention = "One result at a time, no forced collections.",
            middleGuideUtf16 = middle.Length,
            validation = "Complete preflight parses, expected LMD006 for opaque HTML only, matched selected headings and links, verified source offsets.",
            v4 = Identity(typeof(MarkdownParser).Assembly, large.ProfileId),
#if SYNTAMARK_V3
            v3 = Identity(typeof(V3.MarkdownParser).Assembly, baseline.ProfileId),
#endif
            markdig = Identity(typeof(Markdig.Markdown).Assembly, "AdvancedExtensions + PreciseSourceLocation"),
            guides = new
            {
                documents = pages.Length, utf16 = length, nonblankLines = lines, sha256 = Hash(string.Concat(pages)),
                headings = counts.Sum(c => c.Headings), links = counts.Sum(c => c.Links), fences = counts.Sum(c => c.Fences),
                codeSpans = counts.Sum(c => c.CodeSpans), regions = counts.Sum(c => c.Regions), nodes = counts.Sum(c => c.Nodes)
            },
            design = new { utf16 = design.Length, edit, groups, sha256 = Hash(design) },
            rows
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var output = new FileStream(path, FileMode.CreateNew);
        JsonSerializer.Serialize(output, report, new JsonSerializerOptions { WriteIndented = true });
        Console.WriteLine($"{"Workload",-30} {"Median ms",12} {"Min ms",12} {"Max ms",12} {"Median B",14}");
        foreach (var row in rows)
            Console.WriteLine(FormattableString.Invariant($"{row.Name,-30} {row.Milliseconds.Median,12:F6} {row.Milliseconds.Min,12:F6} {row.Milliseconds.Max,12:F6} {row.Bytes.Median,14:F1}"));
        Console.WriteLine(Path.GetFullPath(path));
    }

    private static Document Parse(string page) => MarkdownParser.Parse(page, Scope, Id, options: Options);

    private static (int Headings, int Links, int Fences, int CodeSpans, int Regions, int Nodes) Validate(string page, MarkdownPipeline pipeline)
    {
        var facts = Parse(page);
        var syntax = MarkdownParser.ParseWithSyntax(page, Scope, Id, options: Options);
        var all = MarkdownParser.Analyze(page, MarkdownAnalysisParts.AllFacts, Scope, Id, options: Options);
        var selected = MarkdownParser.Analyze(page, Selected, Scope, Id, options: Options);
        var front = MarkdownParser.Analyze(page, MarkdownAnalysisParts.FrontMatter, Scope, Id, options: Options);
        var structure = MarkdownParser.Analyze(page, Structure, Scope, Id, options: Options);
        Complete(front.Document);
        Complete(structure.Document);
        Require(front.FrontMatter?.State == facts.FrontMatter.State && front.Document.BodySpan == facts.BodySpan
            && structure.Headings!.Select(h => h.Slug).SequenceEqual(facts.Headings.Select(h => h.Slug))
            && structure.Sections!.Count == facts.Sections.Count && structure.Fences!.Count == facts.Fences.Count
            && structure.Links is null && structure.TextRegions is null, "Front matter and structure");
        var header = MarkdownParser.ScanFrontMatter(page, Options);
        Require(header.Status == MarkdownParseStatus.Complete && header.State == MarkdownFrontMatterScanState.Closed
            && header.BodySpan == facts.BodySpan && header.Diagnostics.Count == 0, "Header");
        Require(facts.Headings.Count == 4 && facts.Links.Count >= 2 && facts.Fences.Count == 1 && facts.CodeSpans.Count == 1
            && facts.TextRegions.Count > 10 && facts.FrontMatter.State == MarkdownFrontMatterState.Parsed, "Guide facts");
        foreach (var result in new[] { facts, syntax.Facts, all.Document, selected.Document })
        {
            Complete(result);
            Require(result.Headings.Select(h => (h.RawSpan, h.Text.Text, h.Slug)).SequenceEqual(
                facts.Headings.Select(h => (h.RawSpan, h.Text.Text, h.Slug)))
                && result.Links.Select(l => (l.RawSpan, l.Target, l.TargetRawSpan)).SequenceEqual(
                facts.Links.Select(l => (l.RawSpan, l.Target, l.TargetRawSpan))), "Heading and link selection");
        }
        Require(selected.Root is null && selected.TextRegions is null && all.Root is null && all.CodeSpans!.Count == 1
            && all.TextRegions!.Count == facts.TextRegions.Count && syntax.Facts.Fences.Count == 1, "Requested parts");
        var nodes = syntax.Root!.DescendantsAndSelf().Count();
        Require(nodes > facts.Headings.Count + facts.Links.Count, "Syntax tree");
        var md = Markdig.Markdown.Parse(page, pipeline);
        Require(md.Descendants<HeadingBlock>().Count() >= 4 && md.Descendants<LinkInline>().Count() >= 2
            && md.Descendants<FencedCodeBlock>().Count() == 1, "Markdig guide");
#if SYNTAMARK_V3
        var oldFacts = V3.MarkdownParser.Parse(page, Scope, Id);
        var oldSyntax = V3.MarkdownParser.ParseWithSyntax(page, Scope, Id);
        var oldAll = V3.MarkdownParser.Analyze(page, V3.MarkdownAnalysisParts.AllFacts, Scope, Id);
        var oldSelected = V3.MarkdownParser.Analyze(page, V3.MarkdownAnalysisParts.Headings | V3.MarkdownAnalysisParts.Links, Scope, Id);
        var oldHeader = V3.MarkdownParser.ScanFrontMatter(page);
        Require(oldFacts.Status == V3.MarkdownParseStatus.Complete && oldSyntax.Facts.Status == V3.MarkdownParseStatus.Complete
            && oldSyntax.Root is not null && oldAll.Status == V3.MarkdownParseStatus.Complete && oldSelected.Status == V3.MarkdownParseStatus.Complete
            && oldHeader.State == V3.MarkdownFrontMatterScanState.Closed && oldHeader.Status == V3.MarkdownParseStatus.Complete
            && oldFacts.Diagnostics.Count + oldSyntax.Facts.Diagnostics.Count + oldAll.Diagnostics.Count + oldSelected.Diagnostics.Count + oldHeader.Diagnostics.Count == 0
            && oldFacts.Headings.Count == facts.Headings.Count && oldFacts.Links.Count == facts.Links.Count
            && oldAll.Fences!.Count == 1 && oldSelected.Headings!.Count == facts.Headings.Count && oldSelected.Links!.Count == facts.Links.Count, "v3 guide");
#endif
        return (facts.Headings.Count, facts.Links.Count, facts.Fences.Count, facts.CodeSpans.Count, facts.TextRegions.Count, nodes);
    }

    private static void AddMaps(List<Workload> cases, int count)
    {
        var raw = string.Concat(Enumerable.Repeat("&amp;", count));
        var facts = Parse(raw);
        Complete(facts);
        var projection = facts.TextRegions.Single().Content;
        Require(projection.SourceSegments.Count == count && projection.Text == new string('&', count), "Projection segment count");
        var source = new SourceSnapshot("source", "1", raw);
        var decoded = new SourceSnapshot("decoded", "1", projection.Text!);
        var output = new SourceSnapshot("output", "1", projection.Text!);
        var middle = new SourceMap(decoded, Enumerable.Range(0, count).Select(i =>
            new SourceMapSegment(new Span(i, 1), new SourceRange(source, new Span(i * 5, 5)), MarkdownSegmentKind.Atomic)).ToArray());
        var map = new SourceMap(output, Enumerable.Range(0, count).Select(i =>
            new SourceMapSegment(new Span(i, 1), new SourceRange(decoded, new Span(i, 1)), MarkdownSegmentKind.Linear)).ToArray()).Compose([middle]);
        var positions = Enumerable.Range(0, 1000).Select(i => (i * 7919 + count - 1) % count).ToArray();
        foreach (var i in positions)
        {
            var query = new Span(i, 1);
            var expected = new Span(5 * i, 5);
            var composed = map.Map(query);
            Require(projection.Map(query).RawFragments.Single() == expected && composed.Origins.Single().Span == expected
                && composed.Origins[0].Source.Matches(source) && composed.Precision == MarkdownMappingPrecision.CoveringTokens, "Source offsets");
        }
        void Add(string name, Func<int, object> query)
        {
            var index = 0;
            cases.Add(new Workload($"Map.{name}", positions.Length,
                () => Sink.Value = query(positions[index++ % positions.Length])));
        }
        Add($"Projection.{count}.v4", i => projection.Map(new Span(i, 1)));
        Add($"Composed.{count}.v4", i => map.Map(new Span(i, 1)));
#if SYNTAMARK_V3
        var legacy = V3.MarkdownParser.Parse(raw, Scope, Id);
        var oldProjection = legacy.TextRegions.Single().Content;
        Require(legacy.Status == V3.MarkdownParseStatus.Complete && legacy.Diagnostics.Count == 0
            && oldProjection.SourceSegments.Count == count && oldProjection.Text == projection.Text, "v3 projection");
        var oldSource = new V3.SourceSnapshot("source", "1", raw);
        var oldDecoded = new V3.SourceSnapshot("decoded", "1", projection.Text!);
        var oldOutput = new V3.SourceSnapshot("output", "1", projection.Text!);
        var oldMiddle = new V3.SourceMap(oldDecoded, Enumerable.Range(0, count).Select(i =>
            new V3.SourceMapSegment(new(i, 1), new V3.SourceRange(oldSource, new(i * 5, 5)), V3.MarkdownSegmentKind.Atomic)).ToArray());
        var oldMap = new V3.SourceMap(oldOutput, Enumerable.Range(0, count).Select(i =>
            new V3.SourceMapSegment(new(i, 1), new V3.SourceRange(oldDecoded, new(i, 1)), V3.MarkdownSegmentKind.Linear)).ToArray()).Compose([oldMiddle]);
        foreach (var i in positions)
        {
            var query = new V3.RawSpan(i, 1);
            var expected = new V3.RawSpan(i * 5, 5);
            Require(oldProjection.Map(query).RawFragments.Single() == expected && oldMap.Map(query).Origins.Single().Span == expected, "v3 source offsets");
        }
        Add($"Projection.{count}.v3", i => oldProjection.Map(new(i, 1)));
        Add($"Composed.{count}.v3", i => oldMap.Map(new(i, 1)));
#endif
    }

    private static void Complete(Document result) =>
        Require(result.Status == MarkdownParseStatus.Complete && result.Diagnostics.Count == 0, $"Incomplete result for {result.SourceId}");

    private static void Require(bool condition, string workload)
    {
        if (!condition)
            throw new InvalidOperationException("Validation failed for " + workload);
    }

    private static object Identity(Assembly assembly, string profile) => new
    {
        assembly.FullName, profile,
        version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
        sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(assembly.Location)))
    };

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private sealed record Distribution(double Median, double Min, double Max)
    {
        public static Distribution From(double[] values)
        {
            var sorted = values.Order().ToArray();
            return new(sorted[sorted.Length / 2], sorted[0], sorted[^1]);
        }
    }

    private sealed record ResultRow(string Name, int Operations, Distribution Milliseconds, Distribution Bytes,
        double[] TimeSamples, double[] AllocationSamples);

    private sealed class Workload(string name, int operations, Action action)
    {
        private readonly double[] time = new double[Rounds];
        private readonly double[] bytes = new double[Rounds];

        internal void Measure(int round)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < operations; i++)
                action();
            var elapsed = Stopwatch.GetElapsedTime(start);
            if (round >= 0)
            {
                time[round] = elapsed.TotalMilliseconds / operations;
                bytes[round] = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)operations;
            }
        }

        internal string Name => name;
        internal ResultRow Result() => new(Name, operations, Distribution.From(time), Distribution.From(bytes), time, bytes);
    }
}
