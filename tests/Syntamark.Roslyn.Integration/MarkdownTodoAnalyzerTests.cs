using System.Collections.Immutable;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Syntamark.Samples;

public sealed class MarkdownTodoAnalyzerTests
{
    private readonly MarkdownTodoAnalyzer analyzer = new();
    private readonly CSharpCompilation compilation = CSharpCompilation.Create("MarkdownCanary", [CSharpSyntaxTree.ParseText("class C {}")],
        [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    private const string Raw = "\uFEFF---\r\ntitle: 😀\r\n---\r\n# TODO &amp;😀\r\n[x]()\r\n"
        + "\r\n<div>\r\n# TODO Hidden\r\n[bad](/wrong)\r\n</div>\r\n\r\ntext <span>**bold** [x](/u)</span>\r\n";

    [Fact]
    public async Task DiagnosticUsesTheOriginalRoslynSnapshot()
    {
        var host = typeof(DiagnosticAnalyzer).Assembly.GetName();
        Assert.True(host.Version == new Version(4, 14, 0, 0)
            && typeof(CSharpCompilation).Assembly.GetName().Version == host.Version, "Analyzer driver uses Roslyn 4.14.0");
        const string raw = Raw;
        var snapshot = new SnapshotFile("original.md", raw);
        var first = await Run([snapshot]);
        var todo = first.Single(d => d.Id == "SMC001");
        var expectedStart = raw.IndexOf("TODO", StringComparison.Ordinal);
        Assert.True(todo.Location.SourceSpan == new TextSpan(expectedStart, "TODO &amp;😀".Length), "BOM/CRLF/entity/emoji raw span");
        Assert.True(todo.Location.GetLineSpan().StartLinePosition == new LinePosition(3, 2), "Roslyn zero-based UTF-16 line/column");
        Assert.True(todo.Properties["precision"] == "CoveringTokens", "Entity is token-covering, not an exact edit");
        var identity = first.Single(d => d.Id == "SMC000");
        Assert.True(identity.Properties["yamlProfileId"] == "native-yaml/1", "Actual native YAML profile identity");
        Assert.True(!identity.Properties["parserReferences"]!.Split(';').Any(name => name is "YamlDotNet" or "SkiaSharp"),
            "Compiler host has no retired parser or image dependency");
        Assert.True(identity.Properties["status"] == "Complete" && identity.Properties["yamlProbeState"] == "Parsed",
            "Selected profile completed and the separate native YAML probe parsed front matter");
        Assert.True(identity.Properties["yamlProbeProfileId"] == "syntamark/4", "YAML probe profile is explicit");
        CheckAnalysis(identity, "Complete", "Complete");
        Assert.True(identity.Properties["emptyTargetSpans"] == "42:0", "Analyzer empty destination has a known nonzero position");
        Assert.True(identity.Properties["profileId"] == "commonmark/0.31.2" && identity.Properties["standardFrontMatterState"] == "Absent",
            "Analyzer standard parse does not implicitly consume YAML");
        Assert.True(identity.Properties["syntaxState"] == "Document" && int.Parse(identity.Properties["syntaxNodes"]!, System.Globalization.CultureInfo.InvariantCulture) > 0,
            "Analyzer compiled and loaded the public syntax entry");
        Assert.True(identity.Properties["syntaxRootSpan"] == "0:" + raw.Length, "Analyzer syntax owns the original BOM/CRLF snapshot");
        var marker = raw.IndexOf("# TODO", StringComparison.Ordinal);
        var headingLength = raw.IndexOf('\r', marker) - marker;
        Assert.True(identity.Properties["syntaxHeadingSpans"]!.Split(';').Contains(marker + ":" + headingLength),
            "TODO rule selects the raw heading range from the public tree");
        Assert.True(identity.Properties["htmlSyntaxNodes"] == "3" && first.Count(d => d.Id == "SMC001") == 1,
            "HTML block/inline syntax is present and hidden HTML heading is not diagnosed");
        Assert.True(!identity.Properties["linkTargets"]!.Contains("/wrong", StringComparison.Ordinal)
            && identity.Properties["linkTargets"]!.Contains("/u", StringComparison.Ordinal), "HTML content has no fake link facts while inline Markdown remains parsed");
        var assembly = typeof(MarkdownTodoAnalyzer).Assembly;
        Assert.Contains(assembly.GetReferencedAssemblies(), reference => reference.Name == "Syntamark");
        Assert.Equal(".NETStandard,Version=v2.0", assembly.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>()?.FrameworkName);
        Assert.NotEmpty(identity.Properties["parserVersion"]!);
    }

    [Fact]
    public async Task EditsRenamesExclusionsAndMissingFilesDoNotLeakDiagnostics()
    {
        var edited = await Run([new SnapshotFile("original.md", "# Done\n")]);
        Assert.True(edited.All(d => d.Id != "SMC001"), "Edited snapshot clears old TODO");
        var renamed = (await Run([new SnapshotFile("renamed.md", "# TODO\n")])).Single(d => d.Id == "SMC001");
        Assert.True(renamed.Location.GetLineSpan().Path == "renamed.md", "Renamed file owns location");
        Assert.True((await Run([])).IsEmpty, "Removed AdditionalFile clears diagnostics");
        Assert.True((await Run([new SnapshotFile("outside.txt", "# TODO\n")])).IsEmpty, "Excluded extension clears diagnostics");
        var unreadable = await Run([new SnapshotFile("missing.md", null)]);
        Assert.True(unreadable.Length == 1 && unreadable[0].Id == "SMC002" && unreadable[0].Location == Location.None,
            "Unreadable AdditionalFile remains distinct from empty input");
    }

    [Fact]
    public async Task PartialAndRejectedInputsDoNotProduceTodoWarnings()
    {
        var snapshot = new SnapshotFile("original.md", Raw);
        var partial = await Run([snapshot], new GlobalOptions("1"));
        Assert.True(partial.Single(d => d.Id == "SMC000").Properties["status"] == "Partial" && partial.All(d => d.Id != "SMC001"),
            "Budget stop cannot fabricate missing facts or absence diagnostics");
        var partialIdentity = partial.Single(d => d.Id == "SMC000");
        Assert.True(partialIdentity.Properties["syntaxState"] == "unavailable", "Early scan stop does not fabricate an empty tree");
        CheckAnalysis(partialIdentity, "Partial", "Unavailable");
        var outputLimited = await Run([snapshot], new GlobalOptions(null, "1"));
        var outputIdentity = outputLimited.Single(d => d.Id == "SMC000");
        Assert.True(outputIdentity.Properties["status"] == "Partial"
            && outputIdentity.Properties["syntaxState"] == "unavailable"
            && outputLimited.All(d => d.Id != "SMC001"), "Output stop preserves partial/null-root handling in the compiler consumer");
        CheckAnalysis(outputIdentity, "Partial", "Unavailable");
        var failed = await Run([new SnapshotFile("invalid.md", "\uD800")]);
        var failedIdentity = failed.Single(d => d.Id == "SMC000");
        Assert.True(failedIdentity.Properties["status"] == "Failed" && failedIdentity.Properties["standardFrontMatterState"] == "Unknown"
            && failedIdentity.Properties["syntaxState"] == "unavailable" && failed.All(d => d.Id != "SMC001"),
            "Failed input keeps unavailable outputs explicit while diagnostic properties remain readable");
        CheckAnalysis(failedIdentity, "Unavailable", "Unavailable");
        Assert.True((await Run([snapshot])).Count(d => d.Id == "SMC001") == 1, "Options change does not cache a partial snapshot");
    }

    [Fact]
    public async Task LocationsRespectRemovedContainerPrefixes()
    {
        var fragments = (await Run([new SnapshotFile("quote.md", "> TODO\r\n> continuation\r\n> ===\r\n")]))
            .Single(d => d.Id == "SMC001");
        Assert.True(fragments.Location.SourceSpan.Start == 2 && fragments.AdditionalLocations.Count == 1,
            "Stripped quote prefix stays as separate locations");
        Assert.True(fragments.AdditionalLocations[0].SourceSpan.Start == 10, "Second raw fragment excludes quote marker");
    }

    [Fact]
    public async Task ParallelReadsAndCancellationAreIndependent()
    {
        var snapshot = new SnapshotFile("original.md", Raw);
        var todo = (await Run([snapshot])).Single(diagnostic => diagnostic.Id == "SMC001");
        var parallel = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Run([snapshot])));
        Assert.True(parallel.All(result => result.Single(d => d.Id == "SMC001").Location.SourceSpan == todo.Location.SourceSpan),
            "Concurrent document analysis is deterministic");
        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run([snapshot], cancellationToken: canceled.Token));
        }
        using (var cancelAtRead = new CancellationTokenSource())
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run([new SnapshotFile("cancel.md", "# TODO", cancelAtRead)], cancellationToken: cancelAtRead.Token));
        }
    }

    private async Task<ImmutableArray<Diagnostic>> Run(ImmutableArray<AdditionalText> files, GlobalOptions? global = null,
        CancellationToken? cancellationToken = null)
    {
        var options = new AnalyzerOptions(files, new ConfigProvider(global ?? new GlobalOptions(null)));
        var driver = compilation.WithAnalyzers([analyzer], new CompilationWithAnalyzersOptions(options,
            onAnalyzerException: (exception, _, _) => throw new InvalidOperationException("Analyzer exception", exception),
            concurrentAnalysis: true, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false));
        return await driver.GetAnalyzerDiagnosticsAsync(cancellationToken ?? TestContext.Current.CancellationToken);
    }

    private static void CheckAnalysis(Diagnostic identity, string expectedFactsAvailability, string expectedSyntaxAvailability)
    {
        Assert.True(identity.Properties["analysisParts"] == "75" && identity.Properties["analysisSchemaVersion"] == "1"
            && identity.Properties["analysisContractVersion"] == "4.0",
            "Analyzer requests FrontMatter, Headings, Links and Syntax explicitly");
        var optionsHash = identity.Properties["analysisOptionsHash"];
        Assert.True(optionsHash is { Length: 64 }, "Analyzer records actual options identity");
        var canonical = "{\"analysisSchemaVersion\":1,\"optionsHash\":\"" + optionsHash + "\",\"requestedParts\":75}";
        var expectedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
        Assert.True(identity.Properties["analysisHash"] == expectedHash, "Analyzer analysis identity includes the actual request and options");
        foreach (var part in new[] { "FrontMatter", "Headings", "Links" })
            Assert.True(identity.Properties["analysis" + part + "Availability"] == expectedFactsAvailability,
                "Analyzer requested availability: " + part);
        Assert.True(identity.Properties["analysisSyntaxAvailability"] == expectedSyntaxAvailability, "Analyzer syntax availability is explicit");
        foreach (var part in new[] { "Sections", "Fences", "TextRegions" })
            Assert.True(identity.Properties["analysis" + part + "Availability"] == "NotRequested", "Analyzer omitted availability: " + part);
    }

    private sealed class SnapshotFile(string path, string? text, CancellationTokenSource? cancelAtRead = null) : AdditionalText
    {
        public override string Path => path;
        public override SourceText? GetText(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = text is null ? null : new IndexedText(text);
            if (result is not null)
            {
                _ = result.Lines;
                result.RejectCopies = true;
            }
            cancelAtRead?.Cancel();
            return result;
        }
    }

    private sealed class GlobalOptions(string? scan, string? output = null) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            var selected = key switch
            {
                "build_property.SyntamarkMaxScanUnits" => scan,
                "build_property.SyntamarkMaxOutputItems" => output,
                _ => null,
            };
            value = selected ?? "";
            return selected is not null;
        }
    }

    private sealed class ConfigProvider(GlobalOptions options) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions => options;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new GlobalOptions(null);
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new GlobalOptions(null);
    }

    private sealed class IndexedText(string value) : SourceText
    {
        public override int Length => value.Length;
        public override Encoding Encoding => Encoding.UTF8;
        public override char this[int position] => value[position];

        internal bool RejectCopies { get; set; }
        public override void CopyTo(int sourceIndex, char[] destination, int destinationIndex, int count)
        {
            if (RejectCopies)
                throw new InvalidOperationException("The analyzer copied the snapshot.");
            value.CopyTo(sourceIndex, destination, destinationIndex, count);
        }

        public override string ToString() => throw new InvalidOperationException("The analyzer materialized the full snapshot.");

        public override string ToString(TextSpan span) => span.Length == value.Length
            ? throw new InvalidOperationException("The analyzer materialized the full snapshot.")
            : value.Substring(span.Start, span.Length);
    }
}
