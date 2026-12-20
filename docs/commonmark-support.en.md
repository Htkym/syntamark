# CommonMark 0.31.2 conformance in Syntamark 4

English | [日本語](commonmark-support.md)

The default `MarkdownProfile.CommonMark` passed all 652 [pinned specification examples](../tests/Fixtures/CommonMark/0.31.2/README.md) with the `net10.0`, `net11.0` and `netstandard2.0` assemblies.

## Reproduce the checks

From the repository root with the .NET 11 SDK and both runtimes, run the five test projects.

```powershell
dotnet restore Syntamark.slnx --locked-mode
dotnet test -c Release --no-restore
```

| Check | What determines the result |
| --- | --- |
| [Conformance](../tests/Syntamark.Conformance/CommonMarkTests.cs) | The loader verifies the checksum and example numbers. A test renderer converts the public tree to HTML for an exact comparison. Tests also check parent ranges, sibling order, original slices and selected facts. |
| [Portability](../tests/Syntamark.Portability/PackageTests.cs) | An isolated assembly load context runs the same examples against the .NET Standard DLL. |
| [Comparison](../tests/Syntamark.Comparison/CommonMarkComparison.cs) | The test reports differences from Markdig. The official expected HTML determines conformance. |

## Scope

Syntamark exposes raw HTML nodes. Rendering and HTML sanitization belong to the consuming application. A complete parse can have incomplete decoded mappings.

The [documentation preset](profile-design.en.md) changes how some inputs parse. For example, it can recognize a YAML header before the first heading. The 652-example result applies to the default grammar with extensions disabled.
