# Performance

## 3.0.0 allocation measurements

The accepted local SM-04 run (A8) measured the three retained changes against the rebuilt 2.0.0 baseline (`47c997f`). Each fixture saved the same number of allocated bytes per operation in all eight rounds on .NET 10.0.15 and .NET 11.0.0. The time ratios compare the candidate with the two baseline deployments on the same runtime. [Raw samples and decisions](../benchmarks/Syntamark.Benchmarks/Results/sm04/measurements.json)

| Retained change and fixture | Bytes saved per operation on each runtime | .NET 10 median time ratio | .NET 11 median time ratio |
|---|---:|---:|---:|
| Reuse line text for space-only indentation (`nested-indentation`) | 33,029.6 | 0.967 | 0.979 |
| Slice plain table cells directly and build escaped cells on demand (`gfm-table`) | 5,440 | 0.964 | 0.983 |
| Append YAML block scalar content using offsets (`yaml-scalars`) | 8,192 | 0.853 | 0.892 |

The Release measurements ran in eight interleaved fresh-process rounds on one Windows host with tiered compilation disabled. The 2.0.0 baseline predates `net11.0`, so both controls used identical copies of its `net10.0` binary under each runtime. The candidate used its matching asset for each runtime. Each round divided the candidate time by the geometric mean of the two baseline times. Across 40 workloads per runtime, no median candidate slowdown exceeded the largest per-round timing spread for that workload's baseline copies. CPU snapshots ranged from roughly 40% to 100%, and the largest same-binary timing ratios were 3.45× on .NET 10 and 3.35× on .NET 11. The allocation savings apply to these fixtures. The timing results leave smaller regressions unresolved.

Allocation savings and conformance parity supported the three retained changes. The `SearchValues` and `GeneratedRegex` trials showed zero measured allocation savings and were left out. The accepted timing conclusion uses A8; earlier timing trials are historical. Strict CommonMark passed 652 of 652 examples on both runtimes and with the separate `netstandard2.0` build. The default compatibility profile had the same results as the baseline across all tested builds (521 passed, 129 failed, 2 not observable). These are local results for the measured code.

For fixture definitions and runner options, see the [query and syntax benchmark](../benchmarks/Syntamark.Benchmarks/README.md) and the [bounded Markdig comparison](../benchmarks/Syntamark.Comparison/README.md).

## Syntax retention

Use `MarkdownParser.Parse` when you need facts and `MarkdownParser.ParseWithSyntax` when you need to traverse syntax. The syntax view allocates additional nodes and takes time to build. Retaining a node can keep the original input string alive.

`ParseWithSyntax` charges the output budget for additional nodes and the scan budget for building the view. With the same input and limits, it can stop earlier than a facts-only parse. Inspect `Facts.Status` and diagnostics before interpreting a null `Root`. [Syntax view](syntax-design.en.md) · [Resource limits](safety.md)

## Mapping and line lookup

`MarkdownTextProjection.Map(RawSpan)` maps a decoded range to raw fragments and reports its precision. A range spanning escapes, entities or newline normalization can return `CoveringTokens`. Incomplete or unavailable mappings can return `Partial` or `Unknown`. Inspect the fragments and precision before choosing a source range for an edit. The lookup reuses internal segment data, and the result can allocate.

`MarkdownDocument.GetLinePosition(int)` converts a zero-based raw UTF-16 offset to a one-based line and column. The offset of the LF in CRLF maps to column 1 of the next line. The first nonzero lookup scans the input. A second nonzero lookup builds a line index for that document. Offset 0 alone leaves the index unbuilt. The index stays with the document and reduces repeated scanning after construction.

Which costs matter depends on the document, query range, profile and runtime. A single lookup or a small document may gain little from an index. Measure elapsed time, allocations and retained memory separately.
