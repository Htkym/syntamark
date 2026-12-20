using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Runtime.Versioning;
using System.Text.Json;
using Syntamark;

public sealed class PackageTests
{
    private static readonly AssemblyLoadContext PortableContext = new("netstandard2.0");
    private static readonly Assembly Portable = PortableContext.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "Portable", "Syntamark.dll"));

    [Fact]
    public void RuntimeAndAnalyzerAssetsAreStandalone()
    {
        var runtime = typeof(MarkdownParser).Assembly;
        Assert.Equal(AppContext.TargetFrameworkName, runtime.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName);
        Assert.Equal(".NETStandard,Version=v2.0", Portable.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName);
        foreach (var assembly in new[] { runtime, Portable })
        {
            Assert.Empty(assembly.GetCustomAttributes<InternalsVisibleToAttribute>());
            Assert.All(assembly.GetReferencedAssemblies(), reference =>
                Assert.True(reference.Name is "netstandard" or "mscorlib" or "System"
                    || reference.Name!.StartsWith("System.", StringComparison.Ordinal), $"Unexpected reference {reference}"));
        }
    }

    [Fact]
    public void AnalyzerAssemblyRendersThePinnedCommonMarkExamples()
    {
        var render = PortableMethod<Func<string, string>>(nameof(Consumer.Render));
        foreach (var example in CommonMarkExample.All)
            Assert.Equal(example.Html, render(example.Markdown));
    }

    private static T PortableMethod<T>(string name) where T : Delegate
    {
        var testAssembly = PortableContext.LoadFromAssemblyPath(typeof(PackageTests).Assembly.Location);
        var probe = testAssembly.GetType(typeof(Consumer).FullName!, throwOnError: true)!;
        Assert.Same(Portable, probe.GetMethod(nameof(Consumer.Parser))!.Invoke(null, null));
        return probe.GetMethod(name)!.CreateDelegate<T>();
    }

    [Theory]
    [InlineData(MarkdownProfile.CommonMark)]
    [InlineData(MarkdownProfile.Documentation)]
    public void RuntimeAndAnalyzerConsumersObserveTheSameContract(string profile)
    {
        var observe = PortableMethod<Func<string, string, string>>(nameof(Consumer.Observe));
        foreach (var (name, input) in Cases())
        {
            var expected = Consumer.Observe(input, profile);
            var actual = observe(input, profile);
            Assert.True(actual == expected, $"{name} differed on netstandard2.0 for {profile}.");
        }
    }

    [Fact]
    public void BlocksKeepHeadingLevelsAndFenceMetadata()
    {
        var raw = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "body-basics.md"));
        var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
        var document = MarkdownParser.ParseWithSyntax(raw, "baseline", "body-basics.md", options: options,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(new[] { 1, 2, 2 }, document.Facts.Headings.Select(heading => heading.RawLevel));
        Assert.Single(document.Facts.Fences);
        var sample = MarkdownParser.ParseWithSyntax(Fence, "baseline", "reference.md", options: options,
            cancellationToken: TestContext.Current.CancellationToken);
        var code = Assert.Single(sample.Root!.Children.OfType<MarkdownCodeNode>());
        Assert.NotNull(code.Meta);
        Assert.Equal("Case", code.Meta.Title);
        Assert.Equal("1", code.Meta.Highlight);
        Assert.True(code.Meta.ShowLineNumbers);
        Assert.Equal(3, code.Meta.StartLine);
        Assert.Contains(sample.Facts.Links, link => link.Resolution == MarkdownLinkResolution.ResolvedReference && link.Target == "/docs?a=1&b=2");
    }

    private const string Fence = "# A&amp;\\*😀\r\n\r\n> [ref][r]\r\n\r\n[r]: /docs?a=1&amp;b=2 \"Guide\"\r\n\r\n~~~csharp title=\"Case\" {1} showLineNumbers start=3\r\nx\r\n~~~\r\n";

    private static (string Name, string Input)[] Cases() =>
    [
        ("historical-entity", "# A &amp; 😀\r\n\r\n[link](target.md)\r\n"),
        ("historical-frontmatter", "\uFEFF---\r\ntitle: x\r\n---\r\n## Y\r\n\r\n~~~csharp\r\nx\r\n~~~\r\n"),
        ("historical-unresolved", "# Same\n# Same\n\n[link][missing]\n"),
        ("nested-reference", "> # A\\* &amp; 😀\r\n> [ref][r]\r\n\r\n[r]: /docs?a=1&amp;b=2 \"Guide\"\r\n"),
        ("table-plain", "| A | B |\n| - | - |\n| same [x](/u) | same [x](/u) |\n"),
        ("opaque-partial", "before <Widget>{x}</Widget> after\n\n`a  b`\n"),
        ("code-normalization", "A ` one\r\ntwo ` B\n\n    a😀\r\n    b\r\n"),
        ("reference", Fence),
        ("native-yaml", "---\nkey: [first, second]\n---\n# A\n"),
        ("unclosed", "---\nkey: x\n# A\n"),
        ("footnote", "Body [^a] and [^a]\n\n[^a]: Note.\n"),
        ("directive", ":::Card title=\"Guide\"\nBody\n:::\n"),
        ("html", "> <pre>\r\n> \tx\r\n> </pre>\r\n"),
        ("quote-tab", ">\t[r]: /u\n>\t[r]\n"),
        ("case-fold", "[ẞ ﬃ ς İ 𐐀]: /u\n\n[ss FFI σ i̇ 𐐨]\n"),
    ];

    private static class Consumer
    {
        public static Assembly Parser() => typeof(MarkdownParser).Assembly;

        public static string Render(string input)
        {
            var syntax = MarkdownParser.ParseWithSyntax(input, "analyzer", "spec.md");
            Assert.Equal(MarkdownParseStatus.Complete, syntax.Facts.Status);
            return SyntaxHtml.Render(syntax.Root!);
        }

        public static string Observe(string input, string profile)
        {
            var options = new MarkdownParseOptions(profileId: profile);
            var syntax = MarkdownParser.ParseWithSyntax(input, "probe", "sample.md", "v1", options);
            var selected = MarkdownParser.Analyze(input, MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Links
                | MarkdownAnalysisParts.CodeSpans | MarkdownAnalysisParts.UnsupportedSyntax, "probe", "sample.md", "v1", options);
            var snapshot = new SourceSnapshot("sample.md", "v1", input);
            var edited = MarkdownLinkEdits.TryCreateDestinationEdit(snapshot, selected, 0, "/new", out var edit, out var reason);
            return JsonSerializer.Serialize(new
            {
                syntax,
                selected,
                edited,
                edit,
                reason,
                frontMatter = MarkdownParser.ScanFrontMatter(input, options),
                footnotes = MarkdownParser.AnalyzeFootnotes(input, "probe", "sample.md", "v1", options),
                positions = Enumerable.Range(0, input.Length + 1).Select(syntax.Facts.GetLinePosition),
                mappings = syntax.Facts.Headings.SelectMany(heading => Enumerable.Range(0, heading.Text.Text!.Length)
                    .Select(offset => heading.Text.Map(new SourceSpan(offset, 1)))),
            });
        }
    }
}
