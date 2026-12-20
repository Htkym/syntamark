# Measure Syntamark 4 parsing and source queries

Use this runner to separate the cost of parsing a document from the first query and subsequent lookups. For Japanese guides, edit latency and a Markdig baseline, use [the comparison runner](../Syntamark.Comparison/README.md).

## Run on a single runtime

Run these commands from the repository root in PowerShell. Choose a fresh output directory for each run.

~~~powershell
$project = 'benchmarks/Syntamark.Benchmarks'
dotnet restore $project --locked-mode
dotnet build $project -c Release --no-restore
$runner = "$project/bin/Release/net11.0/Syntamark.Benchmarks.dll"
$env:DOTNET_TieredCompilation = '0'
dotnet $runner queries candidate .local/queries/current.json
dotnet $runner --syntax candidate .local/queries/syntax.json
dotnet $runner --list candidate .local/queries/lists.json
~~~

Use `net10.0` in the runner path for .NET 10. Each report records the runtime, loaded assembly digest, parser version and options.
The second argument labels the source under test. The runner refuses to overwrite a report.

## Read the results

- `queries` measures parsing, raw source mapping and line lookup. The initial checks verify an HTML entity's UTF-16 range and a CRLF line boundary.
- `--syntax` checks that `Parse` and `ParseWithSyntax` return the same facts. It compares elapsed time, allocation and retained memory.
- `--list` measures lists with 200, 400 and 800 continuation lines. The report records the status of 1,600 lines separately.

Use `--snapshot` to print the entity projection digest after the initial checks.

The first query on a fresh document excludes parsing time. Repeated queries reuse a parsed document.
Each workload has five measured samples after warmup. Timings use nanoseconds per operation.
Allocation counts managed bytes on the current thread. Retained memory measures the heap difference while 32 documents remain live.

Compare runs with matching framework, input and options. The [published measurements](../../docs/performance.md) identify the exact assemblies used for the v4 comparison. Files under `Results/` preserve earlier experiments and workloads.
