# Use Syntamark with Roslyn AdditionalFiles

The sample analyzer reads Markdown as a Roslyn `AdditionalFile` and reports a warning for headings that contain `TODO`. The analyzer supplies the Roslyn adapter. Syntamark itself has no Roslyn dependency. [Sample project](../samples/Syntamark.Roslyn/)

## Source package and host requirements

The analyzer targets `netstandard2.0`, compiles with C# 14 and references `Microsoft.CodeAnalysis.Common` 4.14.0. Use a .NET 10 or newer SDK to compile 3.0.0 Source with C# 14 or later. The repository's integration harness uses SDK `11.0.100` as specified in `global.json` and runs on `net10.0` and `net11.0`. Keep the Roslyn API reference, the SDK compiler and the analyzer's execution host distinct when checking compatibility. [SDK requirements and the C# 13 diagnostic](migration-v3.md)

By default, the sample compiles `Portable/**/*.cs` from the checkout. Candidate mode selects `Syntamark.Source`, enables `SyntamarkIncludeSource` and pins `SyntamarkSourceVersion` to the exact package version. Portable Markdown and native YAML compile directly into the analyzer assembly without requiring YamlDotNet. Call the internal `Syntamark.Compilation` API from your adapter. Leave Roslyn assemblies to the host.

The script checks the CLI compiler and the Roslyn analyzer driver. IDE integration, Visual Basic and .NET Framework compiler hosts are outside this matrix.

## Snapshots and diagnostic positions

Call `AdditionalText.GetText(cancellationToken)` and convert the returned snapshot to a string once. Use `snapshot.Lines.GetLinePositionSpan()` on that same snapshot for diagnostics. Raw offsets count UTF-16 code units in the snapshot. Roslyn's `SourceText` and `Syntamark.Compilation.SourceText` are distinct types.

The sample reports `SMC002` for an unreadable file. It uses a fixed scope ID and takes the source ID from the path supplied by Roslyn, preserving case and relative paths.

The syntax-based rule calls `MdParser.Analyze` with the `commonmark/0.31.2` profile and requests the needed `MdAnalysisParts`. It finds heading nodes and matches their raw ranges to heading facts, then checks the decoded text. When syntax is unavailable after a budget stop, the sample skips the rule that requires it. Treat `Partial` and `Failed` as incomplete evidence.

Use the first fragment from the heading projection's `Map` result as the primary location and the remaining fragments as `additionalLocations`. Keep the fragments separate so the diagnostic excludes gaps such as quote prefixes. Use mapping precision when offering locations or fixes. The sample provides no precise position for `Unknown` and offers no automatic fix for `CoveringTokens`.

`SMC000` reports the parser stamp, parse status, profile, syntax and HTML node counts, and YAML state. A separate compatibility-profile probe checks native YAML (`native-yaml/1`) and front matter. The CommonMark parse reports front matter as `Absent`.

## Run the integration checks

From the repository root, use PowerShell 7 with the .NET 10 and .NET 11 runtimes and build packs installed.

```powershell
pwsh -File tests/Syntamark.Roslyn.Integration/Verify.ps1
```

To test a local 3.0.0 pair, replace `/path/to/verified-pair` with the directory containing `pair-manifest.json` and the `feed` directory. The script checks that the compiler loaded the parser stamp from that manifest.

```powershell
$pair = '/path/to/verified-pair'
$feed = Join-Path $pair 'feed'
$manifest = Get-Content -LiteralPath (Join-Path $pair 'pair-manifest.json') -Raw | ConvertFrom-Json
pwsh -File tests/Syntamark.Roslyn.Integration/Verify.ps1 -CandidateVersion 3.0.0 -CandidateFeed "$feed" -ExpectedParserVersion $manifest.parserVersion
```

The checks cover edits that remove a warning, deletion, renaming, files that cease to match `.md`, unreadable input, resource stops and cancellation. The local candidate result covers those cases on the tested CLI and driver. Formal issuance and public package availability have separate records.

[AdditionalText.GetText](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.additionaltext.gettext?view=roslyn-dotnet-4.14.0) · [RegisterAdditionalFileAction](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.diagnostics.analysiscontext.registeradditionalfileaction?view=roslyn-dotnet-4.14.0) · [Location.Create](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.location.create?view=roslyn-dotnet-4.14.0)
