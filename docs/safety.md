# Syntamark 4 resource limits and cancellation

English | [日本語](safety.ja.md)

Use `MarkdownParseOptions` to bound each parse of a snapshot. `Parse`, `ParseWithSyntax` and `Analyze` share the same limit checks. A new request starts with fresh counters.

| Option | Default | Result at the limit |
| --- | ---: | --- |
| `MaxInputUtf16` | 1,048,576 | An input longer than the limit fails with `LMD002` and reason `input`. |
| `MaxNestingDepth` | 200 | Excess block, inline or front matter nesting stops work with reason `depth`. Valid settings range from 1 through 200. |
| `MaxScanUnits` | 16,777,216 | A charge exceeding the remaining budget stops work with reason `scan`. |
| `MaxOutputItems` | 131,072 | Output accounting reserves room for a stop diagnostic. Exhaustion reports reason `output`. |

All four limits require positive integers. Scan units measure parser work. They do not bound wall-clock time, memory, or every operation inside a framework method. Requesting fewer groups can change the work performed and the first limit reached.

## Check the result before using it

- A failed parse has no complete result. An unpaired UTF-16 surrogate produces `LMD001`.
- A depth, scan or output stop returns `Partial`, a resource diagnostic `LMD003` and incomplete raw coverage. Some facts may survive. Check `GetAvailability` before reading a selected group.
- A completed parse can have partial decoded coverage. For example, a normalized reference label may map to an entire CRLF token. Check individual ranges and precision before editing.

On document input, `ScanFrontMatter` and `Analyze(FrontMatter)` inspect the prefix when the grammar enables front matter. Their input limit applies to the prefix. A valid header does not validate the body. The latter request omits the full text hash. Reading a result’s `RawText` or coordinates can access the body.

Keep input buffers and callbacks immutable for the lifetime of their results. Check the document identity, version and expected text immediately before writing an edit.

## Handling a partial result

A search preview can display surviving headings alongside a warning. A persistent index should retain its last complete snapshot until a fresh parse succeeds. Repeating the same request with an unchanged budget can stop at the same point.

```csharp
using System;
using Syntamark;

var options = new MarkdownParseOptions(maxScanUnits: 1);
var doc = MarkdownParser.Parse("# Guide\n", "docs", "guide.md", options: options);
Console.WriteLine(doc.Status);
foreach (var diagnostic in doc.Diagnostics)
    Console.WriteLine(diagnostic.Id);
```

This input reaches the scan limit and prints `Partial` and `LMD003`.

## Cancellation

Observed cancellation during Markdown parsing throws `OperationCanceledException` with the supplied token. The checks include cancellation before parsing and during a chunk read. The API has no fixed cancellation latency.

Standalone YAML has separate byte, UTF-16, depth, node, scalar and scan budgets. It reports detected cancellation as a diagnostic. Markdown front matter shares the Markdown work budget. See [native YAML](native-yaml.md) and the [bounded verification procedure](formal-verification.md).
