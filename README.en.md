# Syntamark

English | [日本語](README.md)

Syntamark extracts Markdown and YAML syntax, headings, links, text and positions in the original source. Consumers provide HTML rendering, site rules and C# type binding. The `Syntamark` runtime package targets .NET 10 and .NET 11. `Syntamark.Source` requires C# 14 or later and supports `netstandard2.0` compiler-host projects.

## Installation

The examples use version `3.0.0` from a verified package pair. Replace `/path/to/verified-pair/feed` with the directory containing the pair's `.nupkg` files. Local verification, formal issuance and NuGet.org publication each have their own evidence. See the [3.0.0 migration guide](docs/migration-v3.md) and [changelog](CHANGELOG.md).

```powershell
$feed = '/path/to/verified-pair/feed'
dotnet add package Syntamark --version 3.0.0 --source "$feed"
```

```csharp
using Syntamark;

var document = MarkdownParser.Parse("# Hello", "example", "hello.md");
Console.WriteLine(document.Status);
Console.WriteLine(document.Headings.Count);
```

The caller supplies `scopeId` and `sourceId` to identify the input. Offsets and lengths use UTF-16 code units in the original input. Inspect `Status`, `Coverage` and `Diagnostics` to determine what the result establishes.

`Syntamark.Source` explicitly adds portable source to `Compile`. Configure the consumer's NuGet sources to restore it from the same verified feed, and keep both packages on the same immutable pair if you use both. Use a .NET 10 or newer SDK that supports C# 14, with the .NET 11 SDK required for `net11.0`. The package exposes the internal portable API and includes native YAML without a YamlDotNet dependency.

```xml
<PropertyGroup>
  <LangVersion>14.0</LangVersion>
  <SyntamarkIncludeSource>true</SyntamarkIncludeSource>
  <SyntamarkSourceVersion>3.0.0</SyntamarkSourceVersion>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Syntamark.Source" Version="[3.0.0]"
                    PrivateAssets="all" IncludeAssets="build" />
</ItemGroup>
```

## Parsing

The default Markdown profile is `lithosharp-markdown/1`. Select `commonmark/0.31.2` explicitly for standard Markdown, or `syntamark-docs/2` for documentation syntax with footnotes and directive attributes. See the [public feature guide](docs/public-features.md#profiles) for their scope.

```csharp
var options = new MarkdownParseOptions(profileId: "syntamark-docs/2");
var syntax = MarkdownParser.ParseWithSyntax("# Guide\n", "docs", "guide.md", options: options);
```

`Parse` returns facts; `ParseWithSyntax` returns facts and read-only syntax from the same parse. `Analyze` selects particular outputs, `ScanFrontMatter` scans header delimiters only, `MarkdownInputKind.Body` accepts an already transformed body, and `CreateSession` accepts edits against a previous snapshot. Completion of parsing does not establish complete support for every syntax feature or complete positional coverage.

| Purpose | Guide |
|---|---|
| All public features, paired language guides, APIs and examples | [Public features](docs/public-features.md) |
| Selected analysis, body input, header scan and incremental parsing | [Analysis and editing](docs/public-features.md#analysis) |
| Syntax traversal, content/label positions and directive attributes | [Syntax API](docs/syntax-design.en.md) |
| .NET 11 assets and the C# 14 requirement | [Migration to 3.0.0](docs/migration-v3.md) |
| Footnotes, profiles, source maps and dependency migration | [Migration to 2.0](docs/migration-v2.md) |
| Generic YAML, original input, diagnostics and limits | [Native YAML](docs/native-yaml.md) |
| Prose selection, explicit Yomiyasu invocation and diagnostic mapping | [Proofreading integration](docs/public-features.md#prose) |
| Compiler hosts and the Source package | [Roslyn integration](docs/roslyn-integration.md) |
| Resource budgets, cancellation and input checks | [Resources and cancellation](docs/public-features.md#resources) |
| Resource stops and budget replay when a session reuses paragraphs | [Verification guide](docs/formal-verification.md) |
| 3.0.0 allocation measurements and query costs | [Performance](docs/performance.md) |

The project is licensed under MIT. Copyright and third-party data notices are in `LICENSE`, `THIRD-PARTY-NOTICES.md` and `licenses/`.
