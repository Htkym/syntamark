# Syntamark 4 · C# Markdown parser for .NET

English · [日本語](https://github.com/Htkym/syntamark/blob/main/README.ja.md) · [NuGet](https://www.nuget.org/packages/Syntamark) · [API index for AI assistants](https://github.com/Htkym/syntamark/blob/main/llms.txt)

**Syntamark** is a dependency-free C# Markdown parser for .NET. Extract headings, links, inline code and YAML front matter, or traverse a CommonMark AST. UTF-16 source maps trace decoded text back to the original Markdown.

Use Syntamark to build a documentation index, check links or report diagnostics in a Roslyn analyzer or editor. For example, a proofreader can flag one decoded `&` and highlight all five characters of `&amp;` in the original heading.

## Install Syntamark 4.1.0

The NuGet package and namespace are both `Syntamark`. One package includes `netstandard2.0`, `net10.0` and `net11.0` assemblies. The native YAML parser ships in each assembly.

```shell
dotnet add package Syntamark --version 4.1.0
```

To try an unpublished build, run `dotnet pack src/Syntamark -c Release -o .local/feed` from the repository root. Add the absolute output directory as a NuGet source in the consuming project.

## Extract headings, link targets and inline code in C#

Paste this example into the console application's `Program.cs`. The caller supplies the source text, a scope ID (`"site"`) and a document ID (`"guide.md"`).

```csharp
using System;
using System.Linq;
using Syntamark;

const string raw = "# Guide\n\nSee [setup](#guide) and `Panel.Start`.";
var doc = MarkdownParser.Parse(raw, "site", "guide.md");
if (doc.Status != MarkdownParseStatus.Complete)
{
    foreach (var diagnostic in doc.Diagnostics)
        Console.Error.WriteLine(diagnostic.Message);
    return;
}

var heading = doc.ResolveAnchor(doc.Links.Single().Target!);
var code = doc.CodeSpans.Single();
Console.WriteLine($"{heading?.Slug} {code.Code} {code.SectionLocalKey}");
Console.WriteLine(raw.Substring(code.ContentSpan.Start, code.ContentSpan.Length));
```

```text
guide Panel.Start section-0
Panel.Start
```

Repeated headings get unique slugs such as `guide-1` and `guide-2`. Use `SectionLocalKey` within this parse result. The caller resolves links to other files.

## Map decoded text to original UTF-16 source spans

The decoded heading is `A & B`. Select the ampersand at zero-based offset 2.

```csharp
using System;
using System.Linq;
using Syntamark;

const string raw = "# A &amp; B";
var doc = MarkdownParser.Parse(raw, "site", "guide.md");
var map = doc.Headings.Single().Text.Map(new SourceSpan(2, 1));
var range = map.RawFragments.Single();
Console.WriteLine($"{range.Start} {range.Length} {map.Precision}");
Console.WriteLine(raw.Substring(range.Start, range.Length));
```

```text
4 5 CoveringTokens
&amp;
```

Each original `SourceSpan` gives a start and length in UTF-16 code units. `CoveringTokens` means the range includes the entire source token. Check all fragments, mapping precision and the current document version before editing.

## Choose CommonMark or documentation extensions

`Parse`, `Analyze` and `ParseWithSyntax` default to CommonMark 0.31.2, tested against all 652 specification examples. Enable YAML front matter, tables, task lists, strikethrough, autolinks, GitHub alerts, footnotes, directives and math with the documentation preset.

```csharp
using System;
using Syntamark;

var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
var result = MarkdownParser.Analyze("---\ntitle: Guide\n---\n# Intro",
    MarkdownAnalysisParts.FrontMatter, "site", "guide.md", options: options);
Console.WriteLine(result.FrontMatter?.State);
```

This prints `Parsed`. A front-matter-only request skips the Markdown body. Passing `features:` replaces the preset mask. If parsing stops early, inspect `Status`, `Diagnostics` and `Coverage` before updating an index.

## Find an API by task

| Task | C# API | Guide |
| --- | --- | --- |
| Index headings, links and sections | `MarkdownParser.Parse` | [Public API](https://github.com/Htkym/syntamark/blob/main/docs/public-features.md) |
| Extract only selected facts | `MarkdownParser.Analyze` | [Selective analysis](https://github.com/Htkym/syntamark/blob/main/docs/selective-analysis.md) |
| Walk the AST for rendering or transforms | `MarkdownParser.ParseWithSyntax` | [Syntax tree](https://github.com/Htkym/syntamark/blob/main/docs/syntax-design.en.md) |
| Select individual GFM features or footnotes | `MarkdownFeatures` | [Profiles](https://github.com/Htkym/syntamark/blob/main/docs/profile-design.en.md) |
| Find front matter boundaries | `MarkdownParser.ScanFrontMatter` | [YAML](https://github.com/Htkym/syntamark/blob/main/docs/native-yaml.md) |
| Preserve the original YAML file bytes | `YamlParser.ParseUtf8` | [Standalone YAML](https://github.com/Htkym/syntamark/blob/main/docs/native-yaml.md) |
| Extract visible prose and skip code | `MarkdownDocument.ExtractProseSegments` | [Proofreading](https://github.com/Htkym/syntamark/blob/main/docs/prose-consumer.en.md) |
| Convert UTF-8, UTF-16 and line positions | `TextCoordinateIndex` | [Coordinates](https://github.com/Htkym/syntamark/blob/main/docs/prose-consumer.en.md) |
| Diagnose Markdown in Roslyn AdditionalFiles | `MarkdownParser.Analyze` | [Roslyn](https://github.com/Htkym/syntamark/blob/main/docs/roslyn-integration.md) |

Use `MarkdownParseOptions.ExternalFootnoteLabels` with the documentation profile to accept IDs from an external source such as OKF `sources[].id`. Matching is ordinal and case-sensitive. An exact match suppresses `LMD031` without adding a local definition or changing footnote numbers. For fenced code, pass a UTF-16 range relative to `fence.Content.Text` to `fence.MapContentSpan(range)`. Check every fragment before applying an edit.

## Boundaries and non-goals

The default profile follows CommonMark 0.31.2 (652 examples). Set limits for input length, output items, nesting depth and scan work. Render HTML and sanitize the DOM in the host application. Parse a new snapshot after edits. Syntamark keeps no editing session.

## Parsing 45 Japanese guides

Times cover all 45 synthetic guides (96,946 UTF-16 units). Syntamark 4.1.0 builds a syntax tree and indexed facts. Markdig builds a tree with advanced extensions and precise source locations. The YAML row reads front matter only.

### .NET 10

| Workload | Windows (ms) | Ubuntu (ms) | Bytes per batch (Windows / Ubuntu) |
| --- | ---: | ---: | ---: |
| ParseWithSyntax | 0.67667 | 0.76857 | 1,289,312 |
| Markdig 1.5.1 (AST) | 0.82574 | 0.93269 | 1,106,019 |
| Analyze(FrontMatter) · YAML | 0.06329 | 0.06960 | 140,760 |

### .NET 11

| Workload | Windows (ms) | Ubuntu (ms) | Bytes per batch (Windows / Ubuntu) |
| --- | ---: | ---: | ---: |
| ParseWithSyntax | 0.60373 | 0.74066 | 1,289,312 |
| Markdig 1.5.1 (AST) | 0.75815 | 0.95513 | 1,106,019 |
| Analyze(FrontMatter) · YAML | 0.05706 | 0.06715 | 140,760 |

## Upgrade and verification

[Upgrade to v4](https://github.com/Htkym/syntamark/blob/main/docs/migration-v4.md) · [CommonMark conformance](https://github.com/Htkym/syntamark/blob/main/docs/commonmark-support.en.md) · [Limits and cancellation](https://github.com/Htkym/syntamark/blob/main/docs/safety.md) · [Benchmarks](https://github.com/Htkym/syntamark/blob/main/docs/performance.md) · [Bounded checks](https://github.com/Htkym/syntamark/blob/main/docs/formal-verification.md) · [Changelog](https://github.com/Htkym/syntamark/blob/main/CHANGELOG.md)

[MIT license](https://github.com/Htkym/syntamark/blob/main/LICENSE) · [Third-party notices](https://github.com/Htkym/syntamark/blob/main/THIRD-PARTY-NOTICES.md)
