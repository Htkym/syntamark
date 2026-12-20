# Extract prose and map diagnostics in Syntamark 4

English | [日本語](prose-consumer.md)

Use `MarkdownDocument.ExtractProseSegments` to send readable text to a proofreader. Each segment retains its own mapping to the Markdown source.

```csharp
using System;
using System.Linq;
using Syntamark;

var document = MarkdownParser.Parse("# A &amp; B", "editor", "guide.md");
var prose = document.ExtractProseSegments();
var heading = prose[0];
var mapping = heading.Map(new SourceSpan(2, 1));
var span = mapping.RawFragments.Single();
Console.WriteLine($"{heading.Text} {span.Start} {span.Length} {mapping.Precision}");
```

The output is `A & B 4 5 CoveringTokens`. A one-character range inside the decoded heading covers all five characters of the entity. A range across a quote or line break may return several fragments. Inspect the precision and snapshot before editing.

## Choose which text to check

`ProseExtractionOptions` includes headings, paragraphs, table cells and link labels by default. To omit paragraphs and link labels, pass `new ProseExtractionOptions { IncludeParagraphs = false, IncludeLinkLabels = false }`. Use `IncludeHeadings` and `IncludeTableCells` for the other two groups.

Code, image labels, autolinks, HTML blocks and tokens, math, footnote markers, link destinations, reference definitions and directive attributes stay out of the selection. Ordinary text between inline HTML tags stays in. Excluded material separates adjacent fragments. The extractor skips whitespace-only fragments and keeps surrounding whitespace in other segments.

Enable `MarkdownProfile.Documentation` to recognize a YAML header and table cells. Under the default CommonMark grammar those lines can become ordinary prose.

`Parse` retains the structure needed for extraction. For `Analyze`, see [output selection](selective-analysis.md). Check `HasSyntax`, `Exclusions`, `Status` and `Coverage` before treating an empty selection as a clean document. When the structure is missing, `HasSyntax` is false and the reason is `syntax-unavailable`.

## Convert positions

`document.Coordinates` provides a `TextCoordinateIndex`. Offsets start at zero. Lines and UTF-16 columns start at one. The index uses binary search over line breaks and changes in character width.

| Unit | From original UTF-16 | To original UTF-16 |
| --- | --- | --- |
| Line and column | `GetLinePosition` | `GetUtf16Offset` |
| Unicode scalar | `ToUnicodeScalarOffset` | `ToUtf16Offset` |
| UTF-8 byte | `ToUtf8ByteOffset` | `FromUtf8ByteOffset` |

Byte and scalar conversions reject positions inside encoded characters. The raw index gives the LF of CRLF its own column on the preceding line. The document helper `GetLinePosition` maps that LF to the next line.

Use normalization if the external tool removes a leading BOM and reads CRLF and CR as LF.

```csharp
using System;
using Syntamark;

var index = new TextCoordinateIndex("\uFEFFA😀\r\nB\rC\n", normalize: true);
var emoji = index.ToRaw(1, 1);
var newline = index.ToRaw(2, 1);
var firstLine = index.ToRawLine(1);
Console.WriteLine($"{emoji.Start} {newline.End} {firstLine.Length}");
```

The output is `2 6 3`. Original UTF-16 ranges are `[2, 4)` for the emoji, `[4, 6)` for the newline and `[1, 4)` for the first line without its terminator. Normalized byte and scalar positions refer to `Text`. Interior positions of a removed BOM or collapsed CRLF are unavailable.

## Run the proofreading sample

From the repository root, run the [self-contained sample](../samples/Syntamark.Prose/) on a Japanese fixture. It checks the extracted segments and original ranges without Python.

```powershell
dotnet run --project samples/Syntamark.Prose/Syntamark.Prose.csproj -c Release
```

To use Yomiyasu, append `-- --yomiyasu python /path/to/yomiyasu_lint.py guide.md`. The optional file uses strict UTF-8 and preserves its BOM. The bridge passes one segment at a time with `--json --no-words -`. This excludes project word lists and cross-segment checks.

The bridge reads schema 2 line numbers, then calls `ToRawLine` and `Map`. Line diagnostics have at most `CoveringTokens` precision. The sample returns the source ID, content version, parse status, exclusions and diagnostics without applying edits. Each call has a 30-second timeout. A nonzero exit code, invalid line or unsupported JSON format stops processing.
