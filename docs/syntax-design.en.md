# Traverse the Syntamark 4 Markdown AST

English | [日本語](syntax-design.md)

Use `MarkdownParser.Parse` to locate headings or code. Use `ParseWithSyntax` for nesting, list state or emphasis inside link labels.

```csharp
using System;
using Syntamark;

var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
const string raw = "# Display\n\n- [x] Read [spec](guide.md)\n";
var syntax = MarkdownParser.ParseWithSyntax(raw, "site", "index.md", options: options);
if (syntax.Root is { } root)
{
    foreach (var node in root.DescendantsAndSelf())
    {
        if (node is MarkdownItemNode item)
            Console.WriteLine(item.Checked);
        if (node is MarkdownLinkNode link)
            Console.WriteLine($"{link.Url} {link.GetRawText()}");
    }
}
```

This prints `True` for the completed task and `guide.md [spec](guide.md)` for the link destination and original spelling.

## Nodes and source positions

`MarkdownSyntaxDocument.Facts` and `Root` share one parse. If `Root` is null, inspect `Facts.Status` and `Facts.Diagnostics`. Request `MarkdownAnalysisParts.Syntax` from `Analyze` to access the same node types.

`MarkdownSyntaxNode.Children` lists immediate children. `DescendantsAndSelf()` visits the current node, then its descendants in depth-first order. Use `Kind` for generic visitors or match concrete types.

| Nodes | Members |
| --- | --- |
| `MarkdownHeadingNode` and `MarkdownParagraphNode` | `Inlines` contains the content. Heading `Level` runs from 1 to 6. |
| `MarkdownListNode` and `MarkdownItemNode` | `Items`, `Ordered`, `Start`, `Tight` and task state `Checked`. Plain items have a null state. |
| `MarkdownLinkNode` | `Label`, `Url`, `Title` and `Image`. A resolved reference can point to the definition through `TargetRawSpan`. |
| `MarkdownCodeNode` and `MarkdownCodeSpanNode` | Block `Text`, `Info` and `Meta`, or inline `Code` |
| `MarkdownMathNode` and `MarkdownMathInlineNode` | `Formula` holds the math content. |
| `MarkdownHtmlBlockNode` and `MarkdownHtmlInlineNode` | `Text` contains raw HTML. The renderer decides which content to permit or escape. |

`RawSpan` uses original UTF-16 offsets, including the BOM, front matter and line endings. `GetRawText()` returns that source slice. `ContentRawSpan` identifies an inner range when one span can represent it. Use `Content.Map` to trace decoded characters. Check for null ranges and `Unknown` precision.

## Choose the right range

For `[spec](guide.md)`, the link node covers the entire expression. Use `TargetRawSpan` to change just the destination. A reference link can share that destination with other uses. For a position inside the decoded label, map the corresponding projection and inspect its fragments. A zero-length destination in `[spec]()` is a valid position.

## Table cells

The first row of `MarkdownTableNode.Rows` is the header. Each cell holds inline nodes. `Align` lists column alignments. `TableCells` exposes `MarkdownTableCellSyntax` with zero-based row and column numbers. `Inlines` shares the nodes from `Rows`. A synthesized cell can have a null source position.

## Directives and footnotes

`MarkdownDirectiveNode` and `MarkdownAdmonitionNode` expose `Name` and child blocks. Where available, `Directive` describes the header, opening and closing markers, content, attributes and diagnostics. Attributes expose name, value and quote spans plus the decoded value. Missing markers have null ranges.

`MarkdownParser.AnalyzeFootnotes` defaults to the documentation preset. If you already requested `Syntax`, call `MarkdownFootnoteDocument.FromAnalysis(result)` to reuse the same definition and reference nodes. `LabelSpan` identifies the label. `Span` covers the whole node. Numbers follow first use. Duplicate definitions produce `LMD030`. Unresolved references produce `LMD031`.

## Edits

Keep the result with its input. Parse a new snapshot after editing. Before applying a proposed edit, check the document ID, version and expected text. See [destination edits](public-features.md) and [resource limits](safety.md).
