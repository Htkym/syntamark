# Syntamark release notes

English | [日本語](CHANGELOG.ja.md)

## v4.1.0

Use `MarkdownParseOptions.ExternalFootnoteLabels` with the documentation profile to accept IDs from an external source such as OKF `sources[].id`. Matching is ordinal and case-sensitive. An exact match suppresses `LMD031` without adding a local definition or changing footnote numbers. For fenced code, pass a UTF-16 range relative to `fence.Content.Text` to `fence.MapContentSpan(range)`. Check every fragment before applying an edit.

The parser now reuses UTF-8 buffers for hashing and avoids temporary strings and arrays when decoding links, scanning HTML tags and mapping source ranges.

## v4.0.2

With `GitHubAlerts` enabled, `> [!WARNING] Deprecated` now sets `MarkdownAdmonitionNode.Title` to `Deprecated`. The parser also accepts a single `+` or `-` after the marker. See [alert titles](docs/profile-design.en.md#alert-titles).

## v4.0.1

GitHub and the NuGet package now open the [English README](README.md) by default. The [Japanese guide](README.ja.md) and [AI index](llms.txt) link to the same examples. Parsing behavior and the public API are unchanged. The parser reports version `4.0.1`.

## v4.0.0

Syntamark 4 uses one public syntax tree and one NuGet package for applications, analyzers and source generators. Start with the [upgrade guide](docs/migration-v4.md).

### Breaking changes

- Reference only `Syntamark`. The package contains `netstandard2.0`, `net10.0` and `net11.0` assemblies. Source inclusion and paired-package checks have been removed.
- Document parsing defaults to CommonMark 0.31.2. Enable YAML front matter and other extensions with [the documentation profile](docs/profile-design.en.md) or an explicit feature mask.
- Replace editing sessions with a fresh parse of the current snapshot. Use public `MarkdownBlock` and `MarkdownInline` nodes. Source positions use `SourceSpan` in the original UTF-16 input.
- Rebuild indexes for contract `4.0`. Validate nesting settings in the range 1–200. Invalid ranges and overflowing shifts are rejected.

### New capabilities

- Collect inline code and section keys in a single [selective analysis](docs/selective-analysis.md). Resolve duplicate headings with `Slug` and `ResolveAnchor`.
- Read an immutable text snapshot through a character indexer or chunk copy callback. See [Roslyn integration](docs/roslyn-integration.md).
- Use [coordinate conversion and prose extraction](docs/prose-consumer.en.md) to map diagnostics back to the source. Source maps locate segments by binary search.

### Verification

[CommonMark examples](docs/commonmark-support.en.md) · [Measured performance](docs/performance.md) · [Resource checks](docs/formal-verification.md) · [Earlier release notes](https://github.com/Htkym/syntamark/blob/41d47084b7bf20dccafce107601fecc272a04ca6/CHANGELOG.md)
