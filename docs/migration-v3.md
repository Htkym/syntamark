# Migrate to Syntamark 3.0.0

This page records the v3 procedure. For current packages, follow the [v4 migration guide](migration-v4.md).

If you are upgrading from 1.x, also review the changes to native YAML, profiles, footnotes and source positions. [Migration to 2.0](migration-v2.md)

## Runtime assets and SDKs

| Project | Requirements |
|---|---|
| `net10.0` app using the `Syntamark` runtime package | The .NET 10 SDK can build the app with the `lib/net10.0/Syntamark.dll` asset. Run it on .NET 10. |
| `net11.0` app using the `Syntamark` runtime package | Use the .NET 11 SDK and runtime. NuGet selects `lib/net11.0/Syntamark.dll`. |
| `Syntamark.Source` consumer targeting `netstandard2.0` or `net10.0` | Use a .NET 10 or newer SDK and C# 14 or later. |
| `Syntamark.Source` consumer targeting `net11.0` | Use the .NET 11 SDK and C# 14 or later. |
| Building this repository | The root `global.json` selects SDK `11.0.100` with `latestFeature` roll-forward and prereleases disabled. Running both verification targets also requires the .NET 10 runtime and build packs. |

C# 14 is a requirement for compiling the Source package. The runtime package contains precompiled assemblies. The repository and the local consumer matrix also build the portable code for `netstandard2.0`.

## Update the package pair

Choose a verified pair and use its feed. Replace `/path/to/verified-pair/feed` with the folder containing the `.nupkg` files.

```powershell
$feed = '/path/to/verified-pair/feed'
dotnet add package Syntamark --version 3.0.0 --source "$feed"
```

For projects that compile Source, update the exact `PackageReference` and `SyntamarkSourceVersion` together. Keep `SyntamarkIncludeSource` enabled and restore from the pair's feed. If you set `SyntamarkExpectedParserVersion`, take its new value from `parserVersion` in that same pair's `pair-manifest.json`. Use the new parser stamp in cache keys for parser results. [Source project example](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/README.en.md#installation)

The local 3.0.0 checks exercised the runtime package on `net10.0` and `net11.0`, including an isolated SDK 10 runtime-package consumer. They also compiled Source with C# 14 and 15 on `netstandard2.0`, `net10.0` and `net11.0`. A local feed and its verification receipt establish which candidate was tested. Formal issuance through `component.yml` and publication to NuGet.org each require separate evidence.

## Upgrade a C# 13 Source consumer

The local build of a 3.0.0 Source consumer with `LangVersion=13.0` failed with these two compiler diagnostics. The messages below are translated from the captured Japanese output, with machine-specific paths removed.

```text
src/Portable/MarkdownOptions.cs(65,44): error CS0103: The name 'field' does not exist in the current context
src/Portable/MarkdownOptions.cs(77,52): error CS0103: The name 'field' does not exist in the current context
```

The options hash accessor uses the C# 14 `field` keyword for its backing field. Select a compatible SDK and set `<LangVersion>14.0</LangVersion>` if your project would otherwise use an older language version. Keep your existing C# setting if it already selects 14 or later. If your build must stay on C# 13, keep using a verified 2.x Source pair that supports it. [Roslyn sample and host checks](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/roslyn-integration.md)

## Verification

The measured allocation changes and CommonMark results apply to the recorded fixtures. The resource-limit guide describes how to run the check on both runtime targets and read the results. [Performance](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/performance.md) · [Verification guide](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/formal-verification.md)
