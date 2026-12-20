# Use Syntamark 4 in a Roslyn analyzer

English | [日本語](roslyn-integration.ja.md)

[MarkdownTodoAnalyzer](../samples/Syntamark.Roslyn/MarkdownTodoAnalyzer.cs) reports headings that need review in `.md` files. The analyzer targets `netstandard2.0` and uses the same public API as an application.

## Include the parser with the analyzer

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.0</TargetFramework>
    <LangVersion>12.0</LangVersion>
    <Nullable>enable</Nullable>
    <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Syntamark" Version="[4.0.0]" PrivateAssets="all" />
    <PackageReference Include="Microsoft.CodeAnalysis.Common" Version="[4.14.0]" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

Place the output `Syntamark.dll` beside the analyzer assembly. When distributing an analyzer on NuGet, include both DLLs in `analyzers/dotnet/cs`. `PrivateAssets="all"` alone does not include the dependency in the analyzer package. The host supplies Roslyn.

The [compiler test project](../tests/Syntamark.Roslyn.Integration/CompilerHost/CompilerHost.csproj) lists both DLLs as `Analyzer` items and adds the Markdown input to `AdditionalFiles`.

## Locate diagnostics on one snapshot

Retain the `SourceText` returned by `AdditionalText.GetText(token)`. Pass `snapshot.Length` and `index => snapshot[index]` to `MarkdownParser.Analyze`. This also reads a `SubText` without allocating a full string. For chunked input, pass `snapshot.CopyTo`.

Convert each heading’s `RawSpan` to a `TextSpan`. Resolve it with `Lines.GetLinePositionSpan` on the same snapshot. Roslyn uses zero-based lines and columns. After editing, parse the new snapshot and recompute the locations.

The sample uses `SMC000` to report the CommonMark parse and a separate YAML prefix check with the documentation preset. `SMC001` identifies a heading to review. `SMC002` signals an unreadable file. Incomplete syntax or headings suppress `SMC001`.

## Read a snapshot by chunk

This standalone C# example uses the same callback signature as `SourceText.CopyTo`. It prints `guide`. In an analyzer, use the snapshot returned by `GetText` and pass the analysis cancellation token.

```csharp
using System;
using Syntamark;

const string snapshot = "# Guide\n";
var result = MarkdownParser.Analyze(snapshot.Length, snapshot.CopyTo,
    MarkdownAnalysisParts.Headings, "docs", "guide.md", "v1");
Console.WriteLine(result.Headings?[0].Slug);
```

## Verify the package in the compiler

Install the .NET 10 and 11 SDKs and PowerShell 7. Run these commands from the repository root.

```powershell
dotnet pack src/Syntamark -c Release -o .local/roslyn-feed
pwsh -NoProfile -File tests/Syntamark.Roslyn.Integration/Verify.ps1 -CandidateVersion 4.0.0 -CandidateFeed .local/roslyn-feed
```

The script restores the candidate into an isolated cache and runs the driver and compiler checks on both runtimes. The original `SMC001` SARIF range starts at line 4, column 3 and ends before column 15. The diagnostic must disappear after rebuilding with `# Done`.

Inspect `.local/roslyn-canary/<TFM>/result.json` and the SARIF files. Omit the arguments for a project-reference run. The compiler check does not exercise an IDE.
