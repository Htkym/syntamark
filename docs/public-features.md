# Syntamark 4 public API

English | [日本語](public-features.ja.md)

## Inputs and outputs

The `Syntamark` package targets `netstandard2.0`, `net10.0` and `net11.0`. Import the `Syntamark` namespace in each host.

| Entry point | Result | Use |
| --- | --- | --- |
| `MarkdownParser.Parse` | `MarkdownDocument` | Read all facts, including sections, inline code, YAML and text projections |
| `MarkdownParser.Analyze` | `MarkdownAnalysisResult` | Select outputs with `MarkdownAnalysisParts` |
| `MarkdownParser.ParseWithSyntax` | `MarkdownSyntaxDocument` | Read `Facts` and traverse `Root` from the same parse |
| `MarkdownParser.ScanFrontMatter` | `MarkdownFrontMatterScanResult` | Locate delimiters and the body without parsing YAML |
| `MarkdownParser.AnalyzeFootnotes` | `MarkdownFootnoteDocument` | Enumerate definitions and references in document order |
| `YamlParser.Parse` or `YamlParser.ParseUtf8` | `YamlDocument` | Parse standalone YAML |

Supply nonempty `scopeId` and `sourceId` values for a Markdown document. Pass `sourceVersion` when tracking revisions.

The parser accepts strings or a length and an indexer or `CopyTo` callback. On .NET 10 and 11, it also accepts `ReadOnlyMemory<char>`. Keep the input snapshot alive and unchanged while reading results. Reading `RawText`, `TextHash` or `Coordinates` can materialize the full text on first access.

## Grammar and output selection

`MarkdownProfile.CommonMark` selects CommonMark 0.31.2 by default. `MarkdownProfile.Documentation` enables all extensions. A `features` argument replaces the entire preset mask.

| `MarkdownFeatures` flag | Recognition |
| --- | --- |
| `Tables` | Pipe tables with column alignment |
| `TaskLists` | Checked and unchecked list items |
| `Strikethrough` | Struck text |
| `Autolinks` | Bare `http://`, `https://` and `www.` links |
| `GitHubAlerts` | [Alert titles](profile-design.en.md#alert-titles) on the first line of a quote, with optional `+` or `-` |
| `Footnotes` | Footnote definitions and references |
| `Directives` | Fenced containers and attributes |
| `Math` | Inline and block math |
| `FrontMatter` | An initial YAML envelope on document input |

Use `AllFacts` for document facts or `All` for facts and syntax. Request `UnsupportedSyntax` separately. [Selective analysis](selective-analysis.md) describes availability, costs and diagnostics.

For indexing, use `Analyze(AllFacts)` to collect code spans and owners together. For a visitor, add `Syntax` or use `ParseWithSyntax`. A query for `TextRegions` retains enough structure for prose extraction without exposing a public root. See [grammar presets](profile-design.en.md).

## Section ownership and links

`Headings` records heading levels, projections, original ranges and slugs. Duplicate slugs use the next unused suffix, starting with `-1`. `ResolveAnchor("#guide")` finds a heading in this document. The caller handles other files and relative URLs.

Content before the first heading belongs to `preamble`. Each heading starts a section. Match `SectionLocalKey` on headings, links, fences, text regions, code spans and directives to `MarkdownSection.LocalKey`. `DirectBodySpan` ends at the next heading. `SubtreeSpan` includes the heading and its descendants.

For inline code, `RawSpan` includes both delimiters. `ContentSpan` covers the untrimmed source between them. `Code` contains the CommonMark value after line break and space normalization. Block fences appear in `Fences`.

`ResolveAnchor` expects a leading `#`, decodes the URI fragment and compares slugs case-sensitively. It returns null for missing headings. Use `Headings` in a selective query to populate this lookup.

## Map decoded text to the source

```csharp
using System;
using System.Linq;
using Syntamark;

const string raw = "# A &amp; B\n\n[spec]()";
var doc = MarkdownParser.Parse(raw, "site", "page.md");
var map = doc.Headings.Single().Text.Map(new SourceSpan(2, 1));
var span = map.RawFragments.Single();
Console.WriteLine($"{map.Precision} {raw.Substring(span.Start, span.Length)}");
Console.WriteLine(doc.Links.Single().TargetRawSpan?.Length);
```

The first line prints `CoveringTokens &amp;`. The second prints `0` for the empty destination. An unavailable destination has a null `TargetRawSpan`.

| `MarkdownMappingPrecision` | Interpretation |
| --- | --- |
| `Exact` | The mapped ranges identify the requested characters |
| `CoveringTokens` | An indivisible token, such as an entity, contributes its full range |
| `Partial` | Only some characters have known origins |
| `Unknown` | The origin is unavailable |

`MarkdownTextProjection.Map` accepts a decoded UTF-16 span and returns original ranges in `RawFragments`. Use `SourceMap.Compose` to follow multiple transformations. Both map types use binary search to locate the first candidate, then visit overlapping segments.

## Convert positions and select prose

`document.Coordinates` indexes the original source once. Lines and UTF-16 columns start at one. All offsets start at zero.

| Coordinate | From original UTF-16 | To original UTF-16 |
| --- | --- | --- |
| Line and column | `GetLinePosition` | `GetUtf16Offset` |
| Unicode scalar | `ToUnicodeScalarOffset` | `ToUtf16Offset` |
| UTF-8 byte | `ToUtf8ByteOffset` | `FromUtf8ByteOffset` |

Scalar and byte conversions reject offsets inside encoded characters. The raw index gives LF in CRLF its own column on the preceding line. The document convenience method `GetLinePosition` maps that LF to the next line.

Use `new TextCoordinateIndex(raw, normalize: true)` for tools that skip a leading BOM and read CRLF and CR as LF. UTF-16 positions still identify the original source. `ToRaw` maps normalized scalar ranges back to source spans.

`ExtractProseSegments` reads headings, paragraphs and table cells in document order. `ProseExtractionOptions` controls those groups and link labels. Code, HTML tokens, math, image labels and link destinations stay outside prose. Check `HasSyntax` and `Exclusions` before interpreting an empty selection. Use `ProseSegment.Map` for offsets within a segment. See [the proofreading example](prose-consumer.en.md).

## Edit a destination

```csharp
using System;
using Syntamark;

var snapshot = new SourceSnapshot("page.md", "v1", "[spec](old.md)");
var analysis = MarkdownParser.Analyze(snapshot.Text, MarkdownAnalysisParts.Links,
    "site", snapshot.SourceId, snapshot.Version);
if (MarkdownLinkEdits.TryCreateDestinationEdit(snapshot, analysis, 0, "new.md",
    out var edit, out var failure) && edit!.IsApplicable(snapshot))
{
    var range = edit.Target.Span;
    var updated = snapshot.Text.Remove(range.Start, range.Length).Insert(range.Start, edit.Replacement);
    Console.WriteLine(updated);
}
else
    Console.WriteLine(failure);
```

The snapshot must match the analysis by ID, version and text. Editing a reference can change the destination shared by several links. Check `IsApplicable` against the latest snapshot immediately before writing.

## Incomplete input and cancellation

If `Status` is `Partial`, inspect `Coverage` and `Diagnostics`. Missing facts may still exist in the source. Avoid building an index from a failed result. Markdown cancellation raises `OperationCanceledException`.

[Migration](migration-v4.md) · [Syntax tree](syntax-design.en.md) · [YAML](native-yaml.md) · [Roslyn](roslyn-integration.md) · [Limits](safety.md) · [Performance](performance.md)
