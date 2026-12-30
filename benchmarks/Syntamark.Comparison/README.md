# Compare Syntamark 4 with Markdig and Syntamark 3

Choose the runner by the question you need to answer. The [performance report](../../docs/performance.md) lists the measured assemblies and input sizes.

| Question | Runner | Scope |
| --- | --- | --- |
| How much time and memory does a complete parse use? | `Run-Proposal.ps1` | The same input, with each library returning its own representation |
| How fast can both parsers extract equivalent values? | `Run.ps1` | Matching facts and Roslyn positions on common fixtures |
| How do selective queries compare? | `--requested-common` | Headings, links and fences only |

## Run the .NET 10 and .NET 11 comparisons

Build the current parser and the comparison runner with the .NET 11 SDK. Install both runtimes. From the repository root, use a fresh output directory for each set of results.

~~~powershell
$env:DOTNET_TieredCompilation = '0'
dotnet build benchmarks/Syntamark.Comparison -c Release
foreach ($tfm in 'net10.0', 'net11.0') {
    foreach ($run in 1..3) {
        dotnet "benchmarks/Syntamark.Comparison/bin/Release/$tfm/Syntamark.Comparison.dll" --proposal ".local/comparison/$tfm-$run.json"
        if ($LASTEXITCODE) { throw "Comparison failed for $tfm" }
    }
}
~~~

The mixed HTML workload checks opaque regions, decoded link destinations, titles and the UTF-8 hash. It expects one LMD006 diagnostic. Use the median of the three process medians for each row.

## Compare with v3

Use a checkout that contains the v3 commit `41d47084b7bf20dccafce107601fecc272a04ca6`.
Run the command from the repository root with PowerShell 7 and the .NET 11 SDK.

~~~powershell
pwsh -NoProfile -File benchmarks/Syntamark.Comparison/Run-Proposal.ps1 -Output .local/comparison/v4.json
~~~

Omit `-Output` to create a new directory under `.local/comparison`. The script refuses to replace an existing report.

The script extracts v3 with `git archive`, renames the assembly to `Syntamark.V3` and builds both revisions in Release.
It loads both assemblies and Markdig 1.5.1 into the same .NET 11 process. The report records their versions and file digests.
Syntamark v3 uses its default profile. Syntamark v4 uses `MarkdownProfile.Documentation`.
Markdig uses `UseAdvancedExtensions()` and `UsePreciseSourceLocation()`.

### Inputs and checks

`GuideCorpus.cs` generates a substitute for the private DigitalSignage corpus. The content is synthetic.

| Workload | Input per operation |
| --- | --- |
| Guides | 45 Japanese guides, 96,946 UTF-16 code units and 1,810 nonblank lines |
| Design | One 175,447-unit Japanese design document after a one-character replacement |
| Map | One decoded character in a projection or a two-stage source map with 100, 1,000 or 10,000 segments |

The guides include YAML, headings, ordered and unordered lists, block quotes, fences, inline code, images, tables and references.
The design document contains 242 groups with headings, inline code, links and JSON fences. Editing happens before timing.

Preflight rejects incomplete guide parses and unexpected diagnostics. It checks selected heading and link values against full parses.
It also checks raw UTF-16 ranges for every query in the map workload. Each query points to one `&amp;` token.

### Interpret the report

Each run warms up for four rounds and measures fifteen rounds. The runner reverses the workload order each round.
One sample covers ten passes over the guides or the design document, 450 parses of the median-length guide, or 1,000 source map queries.
The runner retains one result at a time and lets the runtime schedule collections. The script disables tiered compilation.
The report gives the median, minimum, maximum and raw samples in milliseconds and managed bytes per operation.
The allocation counter covers the current thread. Machine load and collection timing affect elapsed time.

To reproduce the three-process comparison, start from the same clean commit. Use a fresh output directory.

~~~powershell
$reports = 1..3 | ForEach-Object { ".local/comparison/repeat/$_.json" }
foreach ($report in $reports) {
    pwsh -NoProfile -File benchmarks/Syntamark.Comparison/Run-Proposal.ps1 -Output $report
    if ($LASTEXITCODE) { throw 'Comparison failed.' }
}
./benchmarks/Syntamark.Comparison/Summarize-Proposal.ps1 -Reports $reports | Format-Table
~~~

The summary checks the assembly digests, fixtures, environment, sample counts and medians before combining runs.
It reports the median of process medians, their range and the range of individual samples.
The baseline build maps its temporary extraction directory to a fixed compiler path.

| Row | Operation |
| --- | --- |
| `Guides.Markdig` | Build the Markdig syntax tree with precise source locations |
| `Guides.Parse` | Parse all facts |
| `Guides.AST` | Parse facts with a syntax root |
| `Guides.FrontOnly` | Analyze only the YAML prefix |
| `Guides.Structure` | Analyze headings, sections and fences |
| `Guide.Parse` | Parse the median-length guide |
| `Guides.FrontOnly` | Parse the YAML values, skipping the body |
| `Guides.Structure` | Select headings, sections and fenced code |
| `Guide.Parse` | Parse one median-length guide |
| `Guides.Selected` | Analyze headings and links |
| `Guides.AllFacts` | Analyze all facts available in that version |
| `Guides.ScanFrontMatter` | Scan header delimiters and the body boundary |
| `Design.Parse` | Parse the edited document without session state |
| `Map.Projection` | Map a decoded character back to its source |
| `Map.Composed` | Map through an intermediate snapshot to the original source |

Markdig and Syntamark return different representations. Use the common-output comparison below to compare equivalent extracted values.

## Compare common output and Roslyn locations

Build the project without a baseline assembly to use the current source tree.

~~~powershell
$project = 'benchmarks/Syntamark.Comparison'
dotnet restore $project --locked-mode
dotnet build $project -c Release --no-restore
pwsh -NoProfile -File "$project/Run.ps1"
pwsh -NoProfile -File "$project/Summarize.ps1" -ResultsDirectory .local/comparison/common
~~~

The four processes switch engine order in the sequence A, B, B, A.
The runner checks heading text, link labels and destinations, fenced code, original spans and Roslyn line positions.
Syntamark reads a Roslyn `SubText` through its indexer. Markdig receives the same text through `ToString()`.
The default run compares plain CommonMark profiles. It also measures the extra work needed for each tree representation.

For one selective comparison, use the following commands.

~~~powershell
$env:DOTNET_TieredCompilation = '0'
dotnet "$project/bin/Release/net11.0/Syntamark.Comparison.dll" A selected .local/comparison/selected.json --requested-common
~~~

The selective path requests headings, links and fences. It checks that unrequested outputs stay unavailable to the caller.
Files under `results/2026-11-06-current` preserve an earlier 1.x comparison.
