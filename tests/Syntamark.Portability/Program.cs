using System.Collections;
using System.Reflection;
using System.Runtime.Versioning;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

var runtime = typeof(Syntamark.MarkdownParser).Assembly;
var runtimeTarget = runtime.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName;
Check(runtimeTarget == AppContext.TargetFrameworkName && runtimeTarget is ".NETCoreApp,Version=v10.0" or ".NETCoreApp,Version=v11.0",
    "Product parser must target the same .NET 10 or .NET 11 framework as the test host.");
var portableContext = new AssemblyLoadContext("MD-03 portable canary", isCollectible: true);
portableContext.Resolving += (_, name) => AssemblyLoadContext.Default.LoadFromAssemblyName(name);
var portable = portableContext.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "Portable", "Syntamark.dll"));
var portableTarget = portable.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName;
DependencyChecks.Run(portable);
if (args is ["--link-edits"])
{
    LinkEditChecks.Run(portable);
    return;
}
if (args is ["--parser-session"])
{
    ParserSessionChecks.Run(portable);
    return;
}
if (args is ["--editor-analysis"])
{
    EditorAnalysisChecks.Run(portable);
    UnsupportedSyntaxChecks.Run(portable);
    BodyAnalysisChecks.Run(portable);
    HeaderScanChecks.Run(portable);
    return;
}
if (args is ["--review-fixes"])
{
    ReviewFixChecks.Run(runtime, portable);
    return;
}
FactsSnapshotChecks.Run(runtime, portable, args);
if (args.Length != 0)
    return;
Check(portableTarget == ".NETStandard,Version=v2.0", "Portable assembly must really target netstandard2.0.");
Check(!portable.GetReferencedAssemblies().Any(reference => reference.Name == "LithoSharp"),
    "The standalone parser must not reference the product assembly.");
Check(!portable.GetTypes().Any(type => type.Name is "LithoHtmlRenderer" or "SiteDiagnostic" or "SiteGenerator"),
    "Rendering/site types must remain outside the parse-only assembly.");

var cases = new (string Id, string Input)[]
{
    ("C01-body-basics", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "body-basics.md"))),
    ("portable-reference-utf16-fence", "# A&amp;\\*😀\r\n\r\n> [ref][r]\r\n\r\n[r]: /docs?a=1&amp;b=2 \"Guide\"\r\n\r\n```csharp title=\"Case\" {1} showLineNumbers start=3\r\nx\r\n```\r\n"),
};

foreach (var (id, input) in cases)
{
    var runtimeTree = Parse(runtime, input);
    var portableTree = Parse(portable, input);
    var runtimeSnapshot = JsonSerializer.Serialize(Snapshot(runtimeTree));
    var portableSnapshot = JsonSerializer.Serialize(Snapshot(portableTree));
    Check(runtimeSnapshot == portableSnapshot, id + ": structural/span/reference mismatch.");
    if (id == "C01-body-basics")
    {
        var blocks = ((IEnumerable)runtimeTree.GetType().GetField("Item1")!.GetValue(runtimeTree)!).Cast<object>().ToArray();
        var levels = blocks.Where(block => block.GetType().Name == "LithoHeading")
            .Select(block => (int)block.GetType().GetProperty("Level")!.GetValue(block)!);
        Check(levels.SequenceEqual(new[] { 1, 2, 2 }), "Baseline raw heading levels changed.");
        Check(blocks.Count(block => block.GetType().Name == "LithoCode") == 1, "Baseline code fence changed.");
    }

    if (id == "portable-reference-utf16-fence")
    {
        var blocks = ((IEnumerable)runtimeTree.GetType().GetField("Item1")!.GetValue(runtimeTree)!).Cast<object>().ToArray();
        var code = blocks.Single(block => block.GetType().Name == "LithoCode");
        var meta = code.GetType().GetProperty("Meta")!.GetValue(code)!;
        Check((string?)meta.GetType().GetProperty("Title")!.GetValue(meta) == "Case"
            && (string?)meta.GetType().GetProperty("Highlight")!.GetValue(meta) == "1"
            && (bool)meta.GetType().GetProperty("ShowLineNumbers")!.GetValue(meta)!
            && (int)meta.GetType().GetProperty("StartLine")!.GetValue(meta)! == 3,
            "Portable regex fence metadata changed.");
        var references = (IDictionary)runtimeTree.GetType().GetField("Item2")!.GetValue(runtimeTree)!;
        var reference = references.Values.Cast<object>().Single();
        Check((string?)reference.GetType().GetProperty("Url")!.GetValue(reference) == "/docs?a=1&b=2",
            "Reference destination entity decoding changed.");
    }

    Console.WriteLine(JsonSerializer.Serialize(new
    {
        id,
        rawUtf16Length = input.Length,
        runtimeTarget,
        portableTarget,
        snapshotSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(runtimeSnapshot))).ToLowerInvariant(),
        status = "PASS",
    }));
}

MarkdownFactsChecks.Run();
Md02ReviewFixChecks.Run(runtime, portable);
ProfileChecks.Run(runtime, portable);
CommonMarkBlockChecks.Run(runtime, portable);
MarkdownSyntaxChecks.Run(portable);
QueryChecks.Run();
AllocationChecks.Run(runtime, portable);
PublicAllocationChecks.Run();
MappingFusionChecks.Run(runtime, portable);
AnalysisChecks.Run(portable);
EditorAnalysisChecks.Run(portable);
UnsupportedSyntaxChecks.Run(portable);
BodyAnalysisChecks.Run(portable);
HeaderScanChecks.Run(portable);
OwnedSliceChecks.Run(portable);
MappingRegressionChecks.Run(portable);
CommonMarkInlineChecks.Run(portable);
ReviewFixChecks.Run(runtime, portable);
SourceMapChecks.Run();
LinkEditChecks.Run(portable);
FootnoteChecks.Run(portable);
NativeYamlChecks.Run(portable);
SyntaxPositionChecks.Run(portable);
ParserSessionChecks.Run(portable);
SessionAnalysisChecks.Run(portable);

static object Parse(Assembly assembly, string input)
{
    var parser = assembly.GetType("Syntamark.Compilation.LithoBlockParser", throwOnError: true)!;
    return parser.GetMethod("ParseBlocks", BindingFlags.Public | BindingFlags.Static)!
        .Invoke(null, new object[] { input, CancellationToken.None })!;
}

// Compare the internal node DTOs without widening the product's public API.
static object? Snapshot(object? value)
{
    if (value is null || value is string || value is bool || value is int)
        return value;
    if (value is IEnumerable sequence)
        return sequence.Cast<object?>().Select(Snapshot).ToArray();
    var type = value.GetType();
    var result = new SortedDictionary<string, object?>(StringComparer.Ordinal) { ["$type"] = type.Name };
    foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        if (property.GetIndexParameters().Length == 0)
            result[property.Name] = Snapshot(property.GetValue(value));
    foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
        result[field.Name] = Snapshot(field.GetValue(value));
    return result;
}

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
