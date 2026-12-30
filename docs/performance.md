# Syntamark 4 performance

English | [日本語](performance.ja.md)

## Parsing 45 Japanese guides

Times cover all 45 synthetic guides (96,946 UTF-16 units). Syntamark 4.1.0 builds a syntax tree and indexed facts. Markdig builds a tree with advanced extensions and precise source locations. The YAML row reads front matter only.

Release builds on Windows and Ubuntu under WSL 2, one logical processor, tiering off, .NET 10.0.16 and 11.0.0. Each cell is the median of three process medians. Each process reversed workload order between rounds and ran four warmups and fifteen measured rounds. The comparison runner checked headings, links, source offsets and the expected opaque HTML diagnostic. Allocation is measured on the current thread. Identical byte counts appear once.

### .NET 10

| Workload | Windows (ms) | Ubuntu (ms) | Bytes per batch (Windows / Ubuntu) |
| --- | ---: | ---: | ---: |
| Parse | 0.69069 | 0.75173 | 1,277,672 |
| ParseWithSyntax | 0.67667 | 0.76857 | 1,289,312 |
| Markdig 1.5.1 (AST) | 0.82574 | 0.93269 | 1,106,019 |
| Analyze(FrontMatter) · YAML | 0.06329 | 0.06960 | 140,760 |
| ScanFrontMatter | 0.00480 | 0.00501 | 13,320 |
| Analyze(Headings + Links) | 0.36614 | 0.38927 | 401,512 |
| Analyze(Headings + Sections + Fences) | 0.28732 | 0.30221 | 310,248 |
| Analyze(AllFacts) | 0.67082 | 0.75235 | 1,280,192 |

### .NET 11

| Workload | Windows (ms) | Ubuntu (ms) | Bytes per batch (Windows / Ubuntu) |
| --- | ---: | ---: | ---: |
| Parse | 0.61262 | 0.74707 | 1,277,672 |
| ParseWithSyntax | 0.60373 | 0.74066 | 1,289,312 |
| Markdig 1.5.1 (AST) | 0.75815 | 0.95513 | 1,106,019 |
| Analyze(FrontMatter) · YAML | 0.05706 | 0.06715 | 140,760 |
| ScanFrontMatter | 0.00492 | 0.00539 | 13,320 |
| Analyze(Headings + Links) | 0.30466 | 0.37194 | 401,512 |
| Analyze(Headings + Sections + Fences) | 0.24054 | 0.29884 | 310,248 |
| Analyze(AllFacts) | 0.60358 | 0.74547 | 1,280,192 |

## Earlier measurements for 4.0.0

Parsing 45 Japanese guides with facts and syntax took 0.787 ms and allocated 1,297,952 bytes. Allocation fell 86.3% compared with v3.0.0 on the same inputs.

These local results identify the assemblies built at `bf8ca3c`, before the documentation and NuGet metadata update.

## Inputs and method

[GuideCorpus.cs](../benchmarks/Syntamark.Comparison/GuideCorpus.cs) generates a substitute for the unavailable DigitalSignage documents. It matches the aggregate length and nonblank line count. Content and syntax frequencies differ.

The 45 guides contain 96,946 UTF-16 units and 1,810 nonblank lines. They include YAML, headings, lists, quotes, tables, fences and references. Validation found 180 headings, 111 links, 45 fences, 45 inline code spans, 856 text regions and 4,051 syntax nodes.

The runs took place on December 21, 2026 in Japan. They used Windows, one Core Ultra 7 258V logical processor (mask 2), .NET 11.0.0, Release and workstation GC. Tiered compilation was off.

Each process loaded v3.0.0 (`41d4708`, default profile), v4.0.0 (`bf8ca3c`, `syntamark/4`) and Markdig 1.5.1. Markdig used `UseAdvancedExtensions()` and `UsePreciseSourceLocation()`.

Each process reversed the workload order between rounds. Four warmup rounds preceded fifteen measured rounds. The tables show the median of three independent process medians. Ranges show the smallest and largest process medians. Allocation counts managed bytes on the current thread.

## Totals for 45 guides

| Operation | v3 ms | v4 ms | v4 median range (ms) | v3 bytes | v4 bytes | Allocation reduction |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `Parse` | 3.70607 | 0.77608 | 0.74441–0.86601 | 6,652,930 | 1,286,312 | 80.7% |
| `ParseWithSyntax` | 4.92224 | 0.78690 | 0.76862–0.90797 | 9,485,458 | 1,297,952 | 86.3% |
| `Analyze(Headings \| Links)` | 3.14431 | 0.41519 | 0.40660–0.45395 | 5,321,776 | 401,512 | 92.5% |
| `Analyze(AllFacts)` | 3.76130 | 0.78084 | 0.75741–0.84552 | 6,763,147 | 1,288,832 | 80.9% |
| `ScanFrontMatter` | 0.01241 | 0.00882 | 0.00876–0.00971 | 30,576 | 13,320 | 56.4% |

Markdig built its tree in 0.86664 ms (0.82313–0.98770 ms) and allocated 1,106,019 bytes. On these guides, v4 `ParseWithSyntax` had a lower time median in all three runs. Markdig allocated fewer bytes. The two operations return different representations.

`Analyze(FrontMatter)` read YAML values in 0.06945 ms with 149,400 bytes allocated. Selecting headings, sections and fences took 0.33218 ms and allocated 310,248 bytes.

One `Analyze(AllFacts)` call per document returned inline code and section ownership. All 45 inputs completed validation with zero diagnostics and zero `LMD003` retries. This exercises the Syntamark API. The comparison excludes downstream SharpDeps and LithoSharp integration.

## Stateless parsing after editing

The runner replaces one character near the middle of a 175,447-unit design document before timing. It passes the edited input to a new `Parse` call each time.

| Input | v3 ms | v4 ms | v4 median range (ms) | v4 bytes |
| --- | ---: | ---: | ---: | ---: |
| Design document | 8.65506 | 1.10125 | 1.06680–1.27062 | 1,473,032 |
| Median-length guide (2,158 units) | Unmeasured | 0.01853 | 0.01849–0.02023 | 33,680 |

The targets use medians. A sample averages ten passes over the guides or design document, or 450 parses for the single guide. Individual design samples ranged from 0.99370 to 2.98526 ms. Scheduling and collection pauses can affect any request. These observations establish no worst-case guarantee.

## Mapping a decoded character

Each sample looks up 1,000 single-character ranges at varying positions. The table gives microseconds per lookup. Validation checks the five original characters of each `&amp;` token for both a projection and a two-stage map.

| Segments | v3 projection | v4 projection | v3 composed | v4 composed |
| ---: | ---: | ---: | ---: | ---: |
| 100 | 0.843 | 0.119 | 1.445 | 0.608 |
| 1,000 | 7.325 | 0.154 | 6.200 | 0.706 |
| 10,000 | 83.575 | 0.197 | 60.487 | 1.091 |

Binary search finds the first candidate. The subsequent scan visits the overlapping segments. Per-map lookup costs O(log S + K) for S segments and K overlaps. A composed map indexes its upstream snapshots on the first call.

## Reproduce the comparison

Use the [three-process procedure](../benchmarks/Syntamark.Comparison/README.md). To reproduce the Windows CPU setting, first run `(Get-Process -Id $PID).ProcessorAffinity = 2` in a dedicated PowerShell process. Each report includes raw samples and corpus hashes. The summarizer checks that assembly and input hashes match across reports.

A separate CommonMark comparison at `1818827` used the `larger` fixture and four processes. Extracting equivalent headings, links and fences took 0.49748 ms with Syntamark and 0.29305 ms with Markdig. The relative performance on the guides does not generalize to every syntax mix or operation.

| Measured assembly | SHA-256 |
| --- | --- |
| `Syntamark.V3.dll` | `c314126ffbd72c5a2a475bca9ed60ab580ae54a3440200f2442ce972ab9cd00c` |
| `Syntamark.dll` (net11.0) | `2865a07f0f5113bf289a30bb187d1de27bbf3c138c20414c64f7731fc556aa09` |
| `Markdig.dll` | `1386c42c5e40e6b746673a068e32e95e8fbf31017b05784d47e4ea695c82eb63` |

[Previous measurements](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/performance.md) · [Conformance tests](../tests/Syntamark.Conformance/README.md)
