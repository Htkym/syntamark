# Changelog

## 3.0.0

- The `Syntamark` runtime package adds `lib/net11.0/Syntamark.dll` alongside `lib/net10.0/Syntamark.dll`.
- Breaking change for `Syntamark.Source`. Consumer projects now need C# 14 or later. A local build forced to C# 13 reported `CS0103` for the `field` keyword. The Roslyn sample still targets `netstandard2.0` and references Roslyn API 4.14.0. [Migration to 3.0.0](docs/migration-v3.md)
- Markdown indentation, table rows and YAML block scalars allocate less on the measured fixtures. Strict CommonMark passed all 652 examples across both runtime targets and the `netstandard2.0` build. [Performance measurements](docs/performance.md)
- The repository includes a bounded check for resource limits and for replaying work budgets when an edited session reuses paragraphs. The local Windows check passed on .NET 10 and .NET 11 and caught a deliberately removed scan charge. [Verification guide](docs/formal-verification.md)

The verification results described here cover local candidates. Formal issuance and NuGet.org publication require separate release records.
