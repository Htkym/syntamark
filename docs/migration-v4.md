# Migrate to Syntamark 4.0.1

English | [日本語](migration-v4.ja.md)

Update the package reference, choose a grammar for each input, then rebuild saved indexes.

## Replace the package references

Use `Syntamark` 4.0.1 in applications, analyzers and source generators. Remove `Syntamark.Source`, `SyntamarkIncludeSource`, `SyntamarkSourceVersion` and build steps that compile parser sources. Replace internal types from `Syntamark.Compilation` with public types from `Syntamark`.

```xml
<PropertyGroup>
  <RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Syntamark" Version="[4.0.1]" />
</ItemGroup>
```

Run `dotnet restore --force-evaluate` in the consuming project. Review the new `packages.lock.json` and use `dotnet restore --locked-mode` in CI. Remove checks for the old package pair. Read `MarkdownDocument.ParserVersion` for the version that produced a result.

For Roslyn, place the `netstandard2.0` DLL beside the analyzer. Follow the [compiler host instructions](roslyn-integration.md).

## Choose the grammar

| v3 profile | v4 choice |
| --- | --- |
| Default `lithosharp-markdown/1` | Use the default for CommonMark or specify the extensions your content needs through `MarkdownFeatures`. |
| `syntamark-docs/2` | Select `MarkdownProfile.Documentation` for front matter, footnotes, directives and the other documentation extensions. |
| `commonmark/0.31.2` | Keep `MarkdownProfile.CommonMark` or omit the profile. |

Both presets use CommonMark rules for blocks, emphasis and raw HTML. Enable `FrontMatter` to interpret an initial `---` as a YAML delimiter. Check representative pages for differences in rendering, headings and link targets.

## Update parsing calls

| Previous use | Replacement |
| --- | --- |
| `RawSpan` type | Use `SourceSpan`. Properties named `RawSpan` still describe the original range. |
| `MarkdownParseSession` and `ApplyEdits` | Pass the edited snapshot and its new `sourceVersion` to `Parse` or `Analyze`. |
| Internal block and inline classes | Traverse public `MarkdownBlock` and `MarkdownInline` nodes from `ParseWithSyntax(...).Root.Children`. |
| Walk the tree for inline code | Read `RawSpan`, `ContentSpan` and `Code` from `CodeSpans`. |
| Search for a containing section | Match `SectionLocalKey` to `MarkdownSection.LocalKey`. |
| Generate anchor IDs | Read `MarkdownHeading.Slug` and call `MarkdownDocument.ResolveAnchor`. |
| `FrontMatter.GetYamlSyntax()` | Read `FrontMatter.YamlSyntax`. Node and diagnostic positions already use the original Markdown coordinates. |

```csharp
using System;
using System.Linq;
using Syntamark;

var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
const string source = "# Display\n\n`Show` [spec](#display)\n";
var parts = MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Sections
          | MarkdownAnalysisParts.Links | MarkdownAnalysisParts.CodeSpans;
var result = MarkdownParser.Analyze(source, parts, "docs", "guide.md", "7", options);
if (result.Status == MarkdownParseStatus.Complete)
{
    var code = result.CodeSpans!.Single();
    var section = result.Sections!.Single(s => s.LocalKey == code.SectionLocalKey);
    var target = result.Document.ResolveAnchor(result.Links!.Single().Target!);
    Console.WriteLine($"{code.Code} {section.LocalKey} {target?.Slug}");
}
```

This example prints `Show section-0 display`. Request `MarkdownAnalysisParts.AllFacts` if the index also needs YAML, fences and paragraphs. Report incomplete coverage on `LMD003`. Repeating the same parse with the same limits cannot restore completeness.

## Check one document before rebuilding

- Compare both profiles on a file containing YAML, a table, raw HTML and two equal headings. Check the new slugs and links before changing published URLs.
- With a BOM and CRLF present, slice the original string at the reported span. Check a decoded entity, an empty destination and a reference definition.
- Give the editor a new snapshot with a new version. Reject any edit still pointing to the previous version.
- Limit the scan budget to force a partial result. Verify that it cannot overwrite a complete index.

The [v4 consumer examples](contracts/markdown-consumer-conformance-v4.json) give exact strings and expected values for checking a client.

## Rebuild stored data

The contract version is `4.0`. The effective feature mask contributes to `OptionsHash`. Separate old cache entries and rebuild heading IDs, references and ranges. Section keys identify sections within one result.

[Public API](public-features.md) · [Syntax](syntax-design.en.md) · [YAML](native-yaml.md) · [Measurements](performance.md)
