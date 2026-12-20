using System;
using System.Collections.Generic;
using System.Threading;

namespace Syntamark;

public enum MarkdownSyntaxKind
{
    Unknown, Document, Paragraph, Heading, BlockQuote, OrderedList, UnorderedList, ListItem,
    ThematicBreak, FencedCodeBlock, IndentedCodeBlock, HtmlBlock, Text, Emphasis, StrongEmphasis,
    CodeSpan, Link, Image, Autolink, HtmlInline, SoftLineBreak, HardLineBreak,
    Table, TableCell, Strikethrough, Admonition, Directive, MathBlock, MathInline,
    FootnoteDefinition, FootnoteReference,
}

public sealed class MarkdownSyntaxDocument(MarkdownDocument facts, MarkdownSyntaxNode? root)
{
    public MarkdownDocument Facts { get; } = facts;
    public MarkdownSyntaxNode? Root { get; } = root;
}

internal sealed record MarkdownRoot(TextSlice Raw, IReadOnlyList<MarkdownBlock> Blocks) : MarkdownSyntaxNode(new SourceSpan(0, Raw.Length));

public abstract record MarkdownSyntaxNode(SourceSpan Span)
{
    internal TextSlice Source { get; set; }
    public SourceSpan? RawSpan => this is MarkdownTableCellSyntax cell ? cell.Position : Span;
    public string? GetRawText() => RawSpan is { } span && span.End <= Source.Length ? Source.Substring(span.Start, span.Length) : null;
    public MarkdownSyntaxKind Kind => this switch
    {
        MarkdownRoot => MarkdownSyntaxKind.Document,
        MarkdownHeadingNode => MarkdownSyntaxKind.Heading,
        MarkdownParagraphNode => MarkdownSyntaxKind.Paragraph,
        MarkdownQuoteNode => MarkdownSyntaxKind.BlockQuote,
        MarkdownListNode list => list.Ordered ? MarkdownSyntaxKind.OrderedList : MarkdownSyntaxKind.UnorderedList,
        MarkdownItemNode => MarkdownSyntaxKind.ListItem,
        MarkdownCodeNode code => code.Fenced ? MarkdownSyntaxKind.FencedCodeBlock : MarkdownSyntaxKind.IndentedCodeBlock,
        MarkdownLinkNode link => link.Image ? MarkdownSyntaxKind.Image : MarkdownSyntaxKind.Link,
        MarkdownAutolinkNode => MarkdownSyntaxKind.Autolink,
        MarkdownBreakNode => MarkdownSyntaxKind.ThematicBreak,
        MarkdownHtmlBlockNode => MarkdownSyntaxKind.HtmlBlock,
        MarkdownTextNode => MarkdownSyntaxKind.Text,
        MarkdownEmphasisNode emphasis => emphasis.Level == 1 ? MarkdownSyntaxKind.Emphasis : MarkdownSyntaxKind.StrongEmphasis,
        MarkdownCodeSpanNode => MarkdownSyntaxKind.CodeSpan,
        MarkdownHtmlInlineNode => MarkdownSyntaxKind.HtmlInline,
        MarkdownLineBreakNode line => line.Hard ? MarkdownSyntaxKind.HardLineBreak : MarkdownSyntaxKind.SoftLineBreak,
        MarkdownTableNode => MarkdownSyntaxKind.Table,
        MarkdownTableCellSyntax => MarkdownSyntaxKind.TableCell,
        MarkdownStrikeNode => MarkdownSyntaxKind.Strikethrough,
        MarkdownAdmonitionNode => MarkdownSyntaxKind.Admonition,
        MarkdownDirectiveNode => MarkdownSyntaxKind.Directive,
        MarkdownFootnoteDefinitionNode => MarkdownSyntaxKind.FootnoteDefinition,
        MarkdownFootnoteReferenceNode => MarkdownSyntaxKind.FootnoteReference,
        MarkdownMathNode => MarkdownSyntaxKind.MathBlock,
        MarkdownMathInlineNode => MarkdownSyntaxKind.MathInline,
        _ => MarkdownSyntaxKind.Unknown,
    };

    public IReadOnlyList<MarkdownSyntaxNode> Children => this switch
    {
        MarkdownRoot root => root.Blocks,
        MarkdownParagraphNode paragraph => paragraph.Inlines,
        MarkdownHeadingNode heading => heading.Inlines,
        MarkdownQuoteNode quote => quote.Children,
        MarkdownListNode list => list.Items,
        MarkdownItemNode item => item.Children,
        MarkdownEmphasisNode emphasis => emphasis.Children,
        MarkdownStrikeNode strike => strike.Children,
        MarkdownLinkNode link => link.Label,
        MarkdownAdmonitionNode admonition => admonition.Children,
        MarkdownDirectiveNode directive => directive.Children,
        MarkdownFootnoteDefinitionNode footnote => footnote.Children,
        MarkdownTableNode table => table.Cells,
        MarkdownTableCellSyntax cell => cell.Inlines,
        _ => Array.Empty<MarkdownSyntaxNode>(),
    };

    public string? Text => this switch
    {
        MarkdownCodeNode code => code.Text,
        MarkdownHtmlBlockNode html => html.Text,
        MarkdownHtmlInlineNode html => html.Text,
        MarkdownMathNode math => math.Content,
        MarkdownInline inline => MarkdownInlineFacts.LeafText(inline),
        _ => null,
    };
    public int? HeadingLevel => (this as MarkdownHeadingNode)?.Level;
    public int? OrderedListStart => this is MarkdownListNode { Ordered: true } list ? list.Start : null;
    public bool? IsTightList => (this as MarkdownListNode)?.Tight;
    public bool? TaskChecked => (this as MarkdownItemNode)?.Checked;
    public string? CodeInfo => (this as MarkdownCodeNode)?.Info;
    public string? Target => (this as MarkdownLinkNode)?.Url ?? (this as MarkdownAutolinkNode)?.Href;
    public SourceSpan? TargetRawSpan => this switch
    {
        MarkdownLinkNode link => link.Destination,
        MarkdownAutolinkNode { Projection.SourceSegments.Count: 1 } auto => auto.Projection.SourceSegments[0].RawSpan,
        _ => null,
    };
    public string? Title => (this as MarkdownLinkNode)?.Title ?? (this as MarkdownAdmonitionNode)?.Title;
    public string? ReferenceLabel => this switch
    {
        MarkdownLinkNode link => link.LinkSyntax?.ReferenceLabel,
        MarkdownFootnoteDefinitionNode note => note.Label,
        MarkdownFootnoteReferenceNode note => note.Label,
        _ => null,
    };
    public SourceSpan? ReferenceLabelRawSpan => this switch
    {
        MarkdownLinkNode { LinkSyntax.Kind: MarkdownLinkKind.ReferenceUse } => MarkdownSyntaxDetails.LinkLabel(Source, Span, true, null),
        MarkdownFootnoteDefinitionNode note => note.LabelSpan,
        MarkdownFootnoteReferenceNode note => note.LabelSpan,
        _ => null,
    };
    public SourceSpan? ContentRawSpan => this switch
    {
        MarkdownHeadingNode heading => MarkdownSyntaxDetails.RawContent(heading.RawContent),
        MarkdownCodeNode code => code.FenceSyntax?.Content,
        MarkdownLinkNode => MarkdownSyntaxDetails.LinkLabel(Source, Span, false, null),
        _ => null,
    };
    public MarkdownTextProjection? Content => this switch
    {
        MarkdownTableCellSyntax cell => cell.Content,
        MarkdownHeadingNode heading => heading.Projected ?? MarkdownInlineFacts.Text(heading.Inlines, default, includeImageLabels: false).Verify(Source),
        MarkdownCodeNode code => code.FenceSyntax?.Text.Verify(Source) ?? MarkdownSourceMapping.Unknown(code.Text),
        MarkdownLinkNode link => link.Projection ?? MarkdownInlineFacts.Text(link.Label, default).Verify(Source),
        _ => null,
    };
    public MarkdownDirectiveSyntax? Directive => (this as MarkdownDirectiveNode)?.Details ?? (this as MarkdownAdmonitionNode)?.Details;
    public IReadOnlyList<MarkdownTableCellSyntax> TableCells => (this as MarkdownTableNode)?.Cells ?? Array.Empty<MarkdownTableCellSyntax>();
    public int? FootnoteNumber => (this as MarkdownFootnoteDefinitionNode)?.Number ?? (this as MarkdownFootnoteReferenceNode)?.Number;
    public int? FootnoteOccurrence => (this as MarkdownFootnoteReferenceNode)?.Occurrence;
    public string? FootnoteNormalizedLabel => (this as MarkdownFootnoteDefinitionNode)?.NormalizedLabel ?? (this as MarkdownFootnoteReferenceNode)?.NormalizedLabel;
    public bool? FootnoteIsDuplicate => (this as MarkdownFootnoteDefinitionNode)?.IsDuplicate;

    public IEnumerable<MarkdownSyntaxNode> DescendantsAndSelf(CancellationToken cancellationToken = default)
    {
        var pending = new Stack<MarkdownSyntaxNode>();
        pending.Push(this);
        while (pending.Count != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = pending.Pop();
            yield return node;
            var children = node.Children;
            for (var i = children.Count - 1; i >= 0; i--)
                pending.Push(children[i]);
        }
    }
}
