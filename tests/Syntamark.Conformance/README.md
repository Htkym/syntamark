# Verify Syntamark 4 conformance and source positions

This project covers the default grammar, source ranges inside Markdown containers and Unicode coordinate conversion. For cross-target assembly checks, see the [portability tests](../Syntamark.Portability/PackageTests.cs).

From the repository root, run the tests on .NET 10 and .NET 11.

```powershell
dotnet test --project tests/Syntamark.Conformance -c Release
```

To test one framework, add `--framework net11.0` or `--framework net10.0`.
To run all five test projects, run `dotnet test` from the repository root.

Each xUnit theory case identifies one [CommonMark 0.31.2 example](../Fixtures/CommonMark/0.31.2/README.md) by number and section.
The loader checks the fixture checksum and requires all 652 example IDs in order.

`SpecificationExample` calls `MarkdownParser.ParseWithSyntax` with the default profile and resource limits.
The test renderer compares HTML with the specification character for character.
A missing syntax tree, unknown range, overlapping sibling, or child outside its parent fails the case.
The tests also check raw bounds, decoded coverage, and exact agreement between linear segments and their source text.

## Reproduce a position failure

Use the example number to locate the corresponding entry in `spec.json`. For generated cases, capture the minimized input and follow the [CsCheck replay procedure](../../docs/formal-verification.md). Keep the source BOM, line endings and tab characters intact.
