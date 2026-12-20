# Changelog

## v4.0.0 (unreleased)

- Applications and compiler hosts share one dependency-free `Syntamark` package targeting `netstandard2.0`, `net10.0` and `net11.0`. Removed `Syntamark.Source` and pair verification.
- CommonMark 0.31.2 is the default. Select `MarkdownProfile.Documentation` for `syntamark/4` or choose individual `MarkdownFeatures`.
- A single public tree uses original UTF-16 `SourceSpan` values throughout Markdown and YAML. Removed friend assemblies and editing sessions.
- `Analyze` skips unrequested work. Inline code, section membership, heading slugs and anchor lookup are available as facts.
- Added indexed and chunked input, coordinate conversion, prose extraction and binary search for source mappings. Markdown depth limits now range from 1 to 200.

[Migration steps](docs/migration-v4.md) · [Measurements](docs/performance.md) · [Verification](docs/formal-verification.md)

## v3.0.0

- The `Syntamark` runtime package adds `lib/net11.0/Syntamark.dll` alongside `lib/net10.0/Syntamark.dll`.
- Breaking change for `Syntamark.Source`. Consumer projects now need C# 14 or later. A local build forced to C# 13 reported `CS0103` for the `field` keyword. The Roslyn sample still targets `netstandard2.0` and references Roslyn API 4.14.0. [Migration to 3.0.0](docs/migration-v3.md)
- Markdown indentation, table rows and YAML block scalars allocate less on the measured fixtures. Strict CommonMark passed all 652 examples across both runtime targets and the `netstandard2.0` build. [Performance measurements](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/performance.md)
- The repository includes a bounded check for resource limits and for replaying work budgets when an edited session reuses paragraphs. The local Windows check passed on .NET 10 and .NET 11 and caught a deliberately removed scan charge. [Verification guide](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/docs/formal-verification.md)

The verification results described here cover local candidates. Formal issuance and NuGet.org publication require separate release records.
