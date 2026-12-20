# Select Markdown analysis outputs in Syntamark 4

English | [日本語](selective-analysis.ja.md)

`MarkdownParser.Analyze` accepts a bit mask of `MarkdownAnalysisParts`. Choose it independently of the grammar in `MarkdownParseOptions`.

```csharp
using System;
using Syntamark;

var parts = MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Links;
var result = MarkdownParser.Analyze("# Guide\n\n[Next](next.md)", parts, "site", "guide.md");
Console.WriteLine(result.GetAvailability(MarkdownAnalysisParts.Headings));
Console.WriteLine(result.GetAvailability(MarkdownAnalysisParts.Fences));
```

The example prints `Complete` and `NotRequested`. Check each group on the result before consuming it. The underlying `Document` uses empty collections for omitted groups.

## Work by request

| Requested parts | Work performed |
| --- | --- |
| `FrontMatter` alone | On document input with the feature enabled, inspect the prefix and parse its YAML. Skip the Markdown body and full text hash. |
| `Headings`, `Sections` or `Fences` | Read block structure and reference definitions. Resolve heading content when requested. Skip paragraph, list body and table cell inline expansion. |
| `Links` or `CodeSpans` | Inspect potential inline content for link markers, enabled URL prefixes or backticks. Resolve candidate blocks with their surrounding inline syntax. |
| `TextRegions` | Build projections for paragraphs, cells and other regions. Keep the structure needed by prose extraction. |
| `Directives` | Return recognized directive details when enabled. |
| `Syntax` | Build and expose the typed tree. Use `Root` or `Blocks`. |
| `AllFacts` | Request all eight fact groups. Includes inline code and section ownership. |
| `All` | Request `AllFacts` and `Syntax`. |
| `UnsupportedSyntax` | Collect candidates for footnotes, definition lists, generic attributes and grid tables. Add this flag explicitly. |

Link resolution can depend on definitions after the requested text. A multiline link or code span requires its surrounding block. Selecting fewer outputs can change which resource limit or diagnostic the parser reaches.

`ScanFrontMatter` uses the documentation preset by default and only finds delimiters. `Analyze` defaults to CommonMark. For YAML values pass `MarkdownProfile.Documentation` or enable `FrontMatter` explicitly.

A prefix-only request uses the header input budget. It can complete even when the full document would exceed the input limit. It leaves `TextHash` null. Reading `RawText` or `Coordinates` can still read the body later.

## Interpret availability

Pass one flag to `GetAvailability`. An omitted group returns null on `MarkdownAnalysisResult`. For example, `result.Fences` is null above while `result.Document.Fences` is empty.

| Response | Meaning |
| --- | --- |
| `NotRequested` | The mask omitted the group. |
| `Complete` | The requested group is available. An empty collection means the analysis found no elements. |
| `Partial` | The result can contain useful elements. Absence is inconclusive. |
| `Unavailable` | Parsing failed or the requested tree could not be published. |

Use `Status`, `Coverage.RawPositions` and `Coverage.DecodedMapping` together. A complete parse can still lack precise mappings. Inspect individual `Map` results before editing.

## Reuse results

Within a snapshot, use `SectionLocalKey` on the facts to find their section. Use `MarkdownHeading.Slug` values from `Headings` to index anchors. `MarkdownFootnoteDocument.FromAnalysis` requires `Syntax`. For prose, request both `Headings` and `TextRegions`. Request `Links` and `FrontMatter` too if you need those exclusions.

Key a cached result by input identity and version, parser version, options and requested parts. `AnalysisHash` includes the options hash and request mask. Parse the updated snapshot after an edit. On a resource stop, surface incomplete coverage and its diagnostic.

[Profiles](profile-design.en.md) · [Public API](public-features.md) · [Resource limits](safety.md) · [Syntax tree](syntax-design.en.md)
