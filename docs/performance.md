# Syntamark 4 performance

English | [日本語](performance.ja.md)

Parsing 45 Japanese guides with facts and syntax took 0.763 ms and allocated 1,297,952 bytes. Allocation fell 86.3% compared with v3.0.0 on the same inputs.

## Inputs and method

[GuideCorpus.cs](../benchmarks/Syntamark.Comparison/GuideCorpus.cs) generates a substitute for the unavailable DigitalSignage documents. It matches the aggregate length and nonblank line count. Content and syntax frequencies differ.

The 45 guides contain 96,946 UTF-16 units and 1,810 nonblank lines. They include YAML, headings, lists, quotes, tables, fences and references. Validation found 180 headings, 111 links, 45 fences, 45 inline code spans, 856 text regions and 4,051 syntax nodes.

The runs took place on December 21, 2026 in Japan. They used Windows, one Core Ultra 7 258V logical processor (mask 2), .NET 11.0.0, Release and workstation GC. Tiered compilation was off.

Each process loaded v3.0.0 (`41d4708`, default profile), v4.0.0 (`d9f503a`, `syntamark/4`) and Markdig 1.5.1. Markdig used `UseAdvancedExtensions()` and `UsePreciseSourceLocation()`.

Each process reversed the workload order between rounds. Four warmup rounds preceded fifteen measured rounds. The tables show the median of three independent process medians. Ranges show the smallest and largest process medians. Allocation counts managed bytes on the current thread.

## Totals for 45 guides

| Operation | v3 ms | v4 ms | v4 median range (ms) | v3 bytes | v4 bytes | Allocation reduction |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `Parse` | 3.65683 | 0.75292 | 0.75232–0.76604 | 6,652,930 | 1,286,312 | 80.7% |
| `ParseWithSyntax` | 4.81203 | 0.76312 | 0.75616–0.77364 | 9,485,458 | 1,297,952 | 86.3% |
| `Analyze(Headings \| Links)` | 3.08082 | 0.40411 | 0.40091–0.41553 | 5,321,776 | 401,512 | 92.5% |
| `Analyze(AllFacts)` | 3.69434 | 0.75388 | 0.75298–0.75805 | 6,763,147 | 1,288,832 | 80.9% |
| `ScanFrontMatter` | 0.01242 | 0.00886 | 0.00860–0.00894 | 30,576 | 13,320 | 56.4% |

Markdig built its tree in 0.82580 ms (0.81993–0.83069 ms) and allocated 1,106,019 bytes. On these guides, v4 `ParseWithSyntax` had a lower time median in all three runs. Markdig allocated fewer bytes. The two operations return different representations.

`Analyze(FrontMatter)` read YAML values in 0.06828 ms with 149,400 bytes allocated. Selecting headings, sections and fences took 0.31715 ms and allocated 310,248 bytes.

One `Analyze(AllFacts)` call per document returned inline code and section ownership. All 45 inputs completed validation with zero diagnostics and zero `LMD003` retries. This exercises the Syntamark API. The comparison excludes downstream SharpDeps and LithoSharp integration.

## Stateless parsing after editing

The runner replaces one character near the middle of a 175,447-unit design document before timing. It passes the edited input to a new `Parse` call each time.

| Input | v3 ms | v4 ms | v4 median range (ms) | v4 bytes |
| --- | ---: | ---: | ---: | ---: |
| Design document | 7.83634 | 1.08434 | 1.07070–1.09502 | 1,473,032 |
| Median-length guide (2,158 units) | Unmeasured | 0.01847 | 0.01838–0.01855 | 33,680 |

The targets use medians. A sample averages ten passes over the guides or design document, or 450 parses for the single guide. Individual design samples ranged from 0.97373 to 3.99122 ms. Scheduling and collection pauses can affect any request. These observations establish no worst-case guarantee.

## Mapping a decoded character

Each sample looks up 1,000 single-character ranges at varying positions. The table gives microseconds per lookup. Validation checks the five original characters of each `&amp;` token for both a projection and a two-stage map.

| Segments | v3 projection | v4 projection | v3 composed | v4 composed |
| ---: | ---: | ---: | ---: | ---: |
| 100 | 0.841 | 0.118 | 1.417 | 0.602 |
| 1,000 | 7.195 | 0.153 | 6.245 | 0.693 |
| 10,000 | 72.145 | 0.192 | 55.640 | 0.967 |

Binary search finds the first candidate. The subsequent scan visits the overlapping segments. Per-map lookup costs O(log S + K) for S segments and K overlaps. A composed map indexes its upstream snapshots on the first call.

## Reproduce the comparison

Use the [three-process procedure](../benchmarks/Syntamark.Comparison/README.md). To reproduce the Windows CPU setting, first run `(Get-Process -Id $PID).ProcessorAffinity = 2` in a dedicated PowerShell process. Each report includes raw samples and corpus hashes. The summarizer checks that assembly and input hashes match across reports.

A separate CommonMark comparison at `1818827` used the `larger` fixture and four processes. Extracting equivalent headings, links and fences took 0.49748 ms with Syntamark and 0.29305 ms with Markdig. The relative performance on the guides does not generalize to every syntax mix or operation.

| Measured assembly | SHA-256 |
| --- | --- |
| `Syntamark.V3.dll` | `419eaac203468994c4bcc48b4f212ac3c8b084c60ee297873d8ec525b775bc2a` |
| `Syntamark.dll` (net11.0) | `4bfd6c2335df6dd28cf7f2782e7e8fc86bc2423868c0c35ace9d9a779b01c138` |
| `Markdig.dll` | `1386c42c5e40e6b746673a068e32e95e8fbf31017b05784d47e4ea695c82eb63` |

[Previous measurements](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/performance.md) · [Conformance tests](../tests/Syntamark.Conformance/README.md)
