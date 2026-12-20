# Syntamark

English | [日本語](README.md)

Syntamark extracts Markdown headings, links and code with their original positions. If a heading contains `&amp;`, you can map the decoded `&` back to all five source characters.

## Install

Applications and Roslyn analyzers use the same `Syntamark` package. It targets `netstandard2.0`, `net10.0` and `net11.0`. The parser includes native YAML support and has no package dependencies.

```xml
<ItemGroup>
  <PackageReference Include="Syntamark" Version="[4.0.0]" />
</ItemGroup>
```

To try an unpublished build, run `dotnet pack src/Syntamark -c Release -o .local/feed` from the repository root. Add the absolute path to `.local/feed` as a NuGet source in the consuming project.

## Resolve a heading and locate inline code

```csharp
using System;
using System.Linq;
using Syntamark;

const string raw = "# Guide\n\nSee [setup](#guide) and `Panel.Start`.";
var result = MarkdownParser.Analyze(raw, MarkdownAnalysisParts.AllFacts, "site", "guide.md");
if (result.Status != MarkdownParseStatus.Complete)
    throw new InvalidOperationException(result.Diagnostics.First().Message);

var doc = result.Document;
var heading = doc.ResolveAnchor(doc.Links.Single().Target!)!;
var code = doc.CodeSpans.Single();
Console.WriteLine($"{heading.Slug} {code.Code} {code.SectionLocalKey}");
Console.WriteLine(raw.Substring(code.ContentSpan.Start, code.ContentSpan.Length));
```

The first line prints `guide Panel.Start section-0`. The second prints `Panel.Start` from the source. The caller supplies the scope `"site"` and the document ID `"guide.md"`. Each `SourceSpan` uses a zero-based start and a length in original UTF-16 code units.

## Choose an entry point

| Task | API |
| --- | --- |
| Collect all document facts | `MarkdownParser.Parse` |
| Select specific outputs | `MarkdownParser.Analyze` with `MarkdownAnalysisParts` |
| Traverse the tree for rendering or transformations | `MarkdownParser.ParseWithSyntax` |
| Locate the YAML prefix and body | `MarkdownParser.ScanFrontMatter` |
| Extract prose for proofreading | `MarkdownDocument.ExtractProseSegments` |
| Convert between line positions, UTF-16, UTF-8 and Unicode scalars | `TextCoordinateIndex` |

The default grammar is CommonMark 0.31.2. Pass `new MarkdownParseOptions(profileId: MarkdownProfile.Documentation)` for tables, task lists, footnotes, math, YAML front matter and other extensions. Set `MarkdownFeatures` to choose individual extensions.

Before editing source or updating an index, inspect `Status`, `Coverage` and `Diagnostics`.

[Migration](docs/migration-v4.md) · [Public API](docs/public-features.md) · [Syntax tree](docs/syntax-design.en.md) · [YAML](docs/native-yaml.md) · [Selective analysis](docs/selective-analysis.md) · [Roslyn](docs/roslyn-integration.md) · [Performance](docs/performance.md) · [Resource verification](docs/formal-verification.md) · [Changelog](CHANGELOG.md)

Syntamark uses the [MIT license](LICENSE). See [third-party notices](THIRD-PARTY-NOTICES.md) for data sources and licenses.
