# Parse native YAML

[English](native-yaml.md) | [日本語](native-yaml.ja.md)

`YamlParser` implements the single-document `native-yaml/1` profile. The `Syntamark` package includes the parser for applications and analyzers without a YamlDotNet dependency. Consumers handle schema validation and object construction.

```csharp
using System;
using Syntamark;

var yaml = YamlParser.Parse("title: Guide\ntags: [docs, api]\nenabled: true\n");
if (yaml.Status == MarkdownParseStatus.Complete && yaml.Root is { Kind: MarkdownYamlKind.Mapping } root)
{
    foreach (var entry in root.Entries)
        Console.WriteLine($"{entry.Key.Value}: {entry.Value.Kind}");
}
```

## Supported grammar

The profile accepts block and flow mappings and sequences, nesting, empty collections, plain and single/double-quoted scalars, quoted escapes, and literal/folded block scalars with indentation and chomping indicators. It implements a documented subset rather than the complete YAML grammar. A generic document root may be a mapping, sequence, or scalar. An optional document boundary belongs to that single YAML document; multiple documents produce a diagnostic. Empty input can complete with a null `Root`; this differs from a missing Markdown front matter envelope.

Mapping `Entries` preserve key and value pairs in source order. Keys must be non-null scalars. Duplicate-key detection compares Core scalar kinds and canonical values. For example, `true` and `True` match. Integer `1` and string `"1"` differ. The parser preserves Unicode code points in string keys. Sequences expose `Children`. Scalars expose `Value`, `ScalarStyle`, `ScalarKind` and `Projection`. Containers have null values. Use a node’s `RawSpan` to read its source from `YamlDocument.RawText`.

`ScalarKind` separates `String`, `Null`, `Boolean`, `Integer`, `Float`, and `Unknown` using YAML 1.2 Core interpretation. Quoted `"false"` and `"null"` are strings. Date-like values remain strings. Numeric width, overflow, non-finite values and conversion into a particular .NET type belong to the consumer; the parser does not choose them implicitly.

Anchors, aliases, merge expansion, explicit tags, directives and complex keys are outside this profile. A normal string key `<<` is allowed and does not request merge expansion. Unsupported input keeps its original source and produces an `Unsupported` diagnostic; that is not a successful typed interpretation of the feature.

## Diagnostics and partial results

`Status` is `Complete`, `Partial`, or `Failed`. Inspect it with `Diagnostics`, `Root`, and each node's `IsComplete`. Duplicate mapping keys remain separate entries and produce a diagnostic instead of last-wins behavior. A partially recovered tree can support editor display without proving that a key or reference is absent.

Diagnostics carry `Kind`, `Reason`, `Message`, and a decoded-source `RawSpan`. The `YamlDiagnosticKind` values are:

| Kind | Meaning |
|---|---|
| `Syntax` | Invalid grammar, duplicate keys, invalid keys, or non-printable source characters |
| `Unsupported` | A construct outside this profile, such as an alias or explicit tag |
| `ResourceLimit` | An input, depth, node, scalar, or processing budget was exceeded |
| `Canceled` | The generic parser observed cancellation |
| `InvalidEncoding` | Invalid UTF-8 bytes or an unpaired UTF-16 surrogate |

These categories describe parsing rather than schema validity. An empty diagnostic list does not certify a consumer's required fields or types.

## Cancellation

When standalone `YamlParser.Parse` or `ParseUtf8` observes cancellation, the result has `Failed` status, a null root and a `Canceled` diagnostic. Cancellation during Markdown parsing, including YAML front matter, raises `OperationCanceledException`.

## Original bytes and positions

```csharp
using System.IO;
using Syntamark;

var original = File.ReadAllBytes("metadata.yaml");
var yaml = YamlParser.ParseUtf8(original);
if (yaml.GetOriginalUtf8() is { } retained)
    File.WriteAllBytes("unchanged.yaml", retained);
```

`ParseUtf8` uses strict UTF-8 and retains the original bytes, including BOM, comments, quote choices, key order and line endings. The byte snapshot and each returned copy are owned separately. `HasOriginalUtf8` and `GetOriginalUtf8()` report whether a snapshot was retained; early rejection or cancellation can prevent retention. An input rejected by the byte limit is not retained. Returning retained bytes unchanged preserves the original document even when its syntax is unsupported. It does not make the unsupported syntax usable as typed values.

`Parse(string)` creates its byte snapshot by encoding the supplied text as strict UTF-8. It cannot recover the original encoding of a file that the caller has already decoded. Use `ParseUtf8` when the original file bytes matter.

Node and diagnostic ranges use the decoded source's UTF-16 coordinates, including a retained BOM. They are not byte offsets. Rejection before decoding can leave `RawText` empty and a diagnostic span of `[0, 0)`; this is not a byte-error offset.

`Projection.Map` maps a decoded scalar range back to source fragments. A quoted escape can cover an entire token. A folded or block scalar may have `Unknown` precision. Check `Precision` and `RawFragments` before editing. See [the source mapping examples](public-features.md).

The syntax parser does not provide a general formatter or arbitrary YAML editor. For an unchanged document, write the retained bytes. For a supported explicit edit, validate the original snapshot and expected text before changing a range. A consumer that writes new YAML must choose quoting and scalar types explicitly and verify the result by reading it again.

## Limits

`YamlParseOptions` configures the standalone YAML entry points. All six arguments must be positive integers; `maxNestingDepth` must also be at most 256. Invalid option values throw `ArgumentOutOfRangeException` when options are constructed.

| Constructor argument / property | Default | Meaning |
|---|---:|---|
| `maxInputBytes` / `MaxInputBytes` | 4,194,304 | Input UTF-8 bytes, including a BOM |
| `maxInputUtf16` / `MaxInputUtf16` | 1,048,576 | Decoded UTF-16 units |
| `maxNestingDepth` / `MaxNestingDepth` | 128 | Syntax-node depth; the root is 1, and scalar keys and values also count |
| `maxNodes` / `MaxNodes` | 131,072 | Syntax nodes; also bounds accumulated diagnostics and block scalar lines |
| `maxScalarUtf16` / `MaxScalarUtf16` | 1,048,576 | Decoded scalar UTF-16 units |
| `maxScanUnits` / `MaxScanUnits` | 16,777,216 | Logical processing budget, including numeric-key normalization |

```csharp
using Syntamark;

var options = new YamlParseOptions(
    maxInputBytes: 1_048_576,
    maxInputUtf16: 262_144,
    maxNestingDepth: 64,
    maxNodes: 32_768,
    maxScalarUtf16: 65_536,
    maxScanUnits: 4_194_304);
var yaml = YamlParser.Parse("title: Guide\n", options);
```

These are processing limits, not elapsed-time or allocation measurements. `OptionsHash`, `ProfileId`, and `ParserVersion` identify effective parsing behavior for a cache; add the caller's input identity as well. A resource-limited result must not enter a cache as a complete document.

## Markdown front matter

Select `MarkdownProfile.Documentation` or enable `MarkdownFeatures.FrontMatter` on document input. `MarkdownInputKind.Body` treats the delimiters as body text.

A valid Markdown header requires a mapping root. `FrontMatter.Root` and `FrontMatter.YamlSyntax.Root` share that mapping. Read YAML diagnostics from `YamlSyntax`. Check `FrontMatter.State` before using partial data. If no YAML parse ran, `YamlSyntax` is null.

Node and diagnostic ranges start at the beginning of the original Markdown, including any BOM and original line endings. Use these offsets directly. The example prints `😀`.

```csharp
using System;
using Syntamark;

const string markdown = "\uFEFF---\r\ntitle: 😀\r\n---\r\n# Guide\r\n";
var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
var document = MarkdownParser.Parse(markdown, "site", "guide.md", options: options);
if (document.FrontMatter.State == MarkdownFrontMatterState.Parsed
    && document.FrontMatter.Root is { } root)
{
    var span = root.Entries[0].Value.RawSpan;
    Console.WriteLine(markdown.Substring(span.Start, span.Length));
}
```

`ScanFrontMatter` locates delimiters and ranges. Request only `MarkdownAnalysisParts.FrontMatter` from `Analyze` to read YAML values without parsing the body. Markdown resource limits cover front matter. Keep the original Markdown bytes if you need byte-for-byte preservation.
