# Choose a Markdown grammar in Syntamark 4

English | [日本語](profile-design.md)

Choose a preset through `MarkdownParseOptions`. The grammar determines which syntax the parser recognizes. [Output selection](selective-analysis.md) determines what it returns.

| Preset | Profile ID | Default features |
| --- | --- | --- |
| `MarkdownProfile.CommonMark` | `commonmark/0.31.2` | `MarkdownFeatures.None` |
| `MarkdownProfile.Documentation` | `syntamark/4` | `MarkdownFeatures.All` |

Supplying `features` replaces the preset mask. For example, enable only tables and task lists.

```csharp
using System;
using Syntamark;

var extensions = MarkdownFeatures.Tables | MarkdownFeatures.TaskLists;
var options = new MarkdownParseOptions(features: extensions);
var doc = MarkdownParser.Parse("- [x] Done\n", "notes", "work.md", options: options);
Console.WriteLine(doc.Features);
```

The output is `Tables, TaskLists`. Any nonempty mask selects the `syntamark/4` profile ID. Check `Features` to learn which flags are active. Include `OptionsHash` in cache keys because two documents with the same profile ID can use different flags.

## Feature combinations

- Use `Tables`, `TaskLists`, `Strikethrough`, `Autolinks` and `GitHubAlerts` for selected GitHub-style syntax.
- Use `Footnotes`, `Directives` and `Math` for references, fenced containers and formulas.
- Use `FrontMatter` to recognize a YAML envelope at the start of a document.

See the [flag reference](public-features.md) and [profile data](../src/Syntamark/Contracts/markdown-profile.json). The [CommonMark conformance results](commonmark-support.en.md) cover the default preset.

## Alert titles

With `GitHubAlerts` enabled, start the first line of a quote with `[!NOTE]`, `[!TIP]`, `[!INFO]`, `[!WARNING]`, `[!DANGER]`, `[!CAUTION]` or `[!IMPORTANT]`. Names are case-insensitive.

```markdown
> [!WARNING] Deprecated
> Use the new endpoint.

> [!NOTE]+ Limits &amp; quotas
> Check the daily limit.
```

Read `MarkdownAdmonitionNode.Title` for the plain text. The second example returns `Limits & quotas`. The parser decodes escapes and HTML entities and keeps the header out of the body and link list.

A single `+` or `-` can follow `]` immediately. The parser consumes the marker without storing a folding state. Separate the title with a space or tab. Without a title, `[!TIP]` yields `tip`. A quote starting with `[!WARNING]x` stays a quote.

## Distinguish a document from a body

`ScanFrontMatter` uses the documentation preset by default. It finds delimiters. For parsed values use `Analyze` with `MarkdownAnalysisParts.FrontMatter` and a grammar that enables the feature.

With `MarkdownInputKind.Body`, the parser reads the opening lines as Markdown even with the feature enabled. If the closing delimiter is missing on document input, the parser reports `LMD004`. Set `MarkdownFrontMatterRecovery.TreatAsBody` to keep the diagnostic and parse from the beginning.
