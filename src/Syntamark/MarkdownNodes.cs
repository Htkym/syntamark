using System;
using System.Collections.Generic;
using System.Threading;

namespace Syntamark;

/// <summary>A block node.</summary>
public abstract record MarkdownBlock(SourceSpan Span) : MarkdownSyntaxNode(Span)
{
    internal IReadOnlyList<MarkdownBlock>? NestedBlocks => this switch
    {
        MarkdownQuoteNode quote => quote.Children,
        MarkdownAdmonitionNode admonition => admonition.Children,
        MarkdownDirectiveNode directive => directive.Children,
        MarkdownFootnoteDefinitionNode note => note.Children,
        _ => null,
    };
}

/// <summary>A paragraph with parsed inlines.</summary>
public sealed record MarkdownParagraphNode(IReadOnlyList<MarkdownInline> Inlines, SourceSpan Span) : MarkdownBlock(Span)
{
    public IReadOnlyList<MarkdownInline> Inlines { get; internal set; } = Inlines;
    internal MarkdownTextProjection? Projected { get; set; }
    internal RawText? RawContent { get; set; }
}

/// <summary>A heading with parsed inlines.</summary>
public sealed record MarkdownHeadingNode(int Level, IReadOnlyList<MarkdownInline> Inlines, SourceSpan Span) : MarkdownBlock(Span)
{
    public IReadOnlyList<MarkdownInline> Inlines { get; internal set; } = Inlines;
    internal SourceSpan? LiteralSpan { get; set; }
    internal MarkdownTextProjection? Projected { get; set; }
    internal RawText? RawContent { get; set; }
}

/// <summary>A fenced or indented code block. Text excludes the fence lines.</summary>
public sealed record MarkdownCodeNode(string Text, string? Info, bool Fenced, SourceSpan Span, MarkdownCodeMeta? Meta = null) : MarkdownBlock(Span)
{
    public new string Text { get; init; } = Text;
    internal MarkdownFenceSyntax? FenceSyntax { get; init; }
}

/// <summary>Code fence metadata mirroring the MDX worker names (title, highlight, line numbers).</summary>
/// <param name="Title">The <c>title="..."</c> value, or null when absent.</param>
/// <param name="Highlight">The raw <c>{...}</c> line specification, or null when absent.</param>
/// <param name="ShowLineNumbers">Whether <c>showLineNumbers</c> was given.</param>
/// <param name="StartLine">The <c>start=N</c> value (1 when absent).</param>
public sealed record MarkdownCodeMeta(string? Title, string? Highlight, bool ShowLineNumbers, int StartLine);

/// <summary>
/// An admonition: a known directive name (note, tip, info, warning, danger,
/// caution, important) from either <c>:::name</c> fences or <c>&gt; [!NAME]</c>
/// alert quotes. Title defaults to the kind name (Docusaurus behavior).
/// </summary>
public sealed record MarkdownAdmonitionNode(string Name, string Title, IReadOnlyList<MarkdownBlock> Children, SourceSpan Span) : MarkdownBlock(Span)
{
    internal MarkdownDirectiveSyntax? Details { get; set; }
    public new string Title { get; init; } = Title;
    public new IReadOnlyList<MarkdownBlock> Children { get; init; } = Children;
}

/// <summary>A generic <c>:::name</c> container with an unrecognized name. Rendered as a div (Markdig parity); never silently dropped.</summary>
public sealed record MarkdownDirectiveNode(string Name, IReadOnlyList<MarkdownBlock> Children, SourceSpan Span) : MarkdownBlock(Span)
{
    internal MarkdownDirectiveSyntax? Details { get; set; }
    public new IReadOnlyList<MarkdownBlock> Children { get; init; } = Children;
}

/// <summary>A documentation-profile footnote definition. Labels retain their original spelling.</summary>
public sealed record MarkdownFootnoteDefinitionNode(string Label, string NormalizedLabel, SourceSpan LabelSpan,
    IReadOnlyList<MarkdownBlock> Children, SourceSpan Span) : MarkdownBlock(Span)
{
    public new IReadOnlyList<MarkdownBlock> Children { get; init; } = Children;
    internal MarkdownFootnoteBinding Binding { get; init; } = new();
    public int? Number => Binding.Number;
    public bool IsDuplicate { get; init; }
}

/// <summary>Block math content. Renders as a div (Markdig parity).</summary>
public sealed record MarkdownMathNode(string Formula, SourceSpan Span) : MarkdownBlock(Span);

/// <summary>A blockquote.</summary>
public sealed record MarkdownQuoteNode(IReadOnlyList<MarkdownBlock> Children, SourceSpan Span) : MarkdownBlock(Span)
{
    public new IReadOnlyList<MarkdownBlock> Children { get; init; } = Children;
}

/// <summary>A list item. Checked holds task state, or null for plain items.</summary>
public sealed record MarkdownItemNode(IReadOnlyList<MarkdownBlock> Children, bool? Checked, SourceSpan Span) : MarkdownSyntaxNode(Span)
{
    public new IReadOnlyList<MarkdownBlock> Children { get; init; } = Children;
}

/// <summary>An ordered or unordered list.</summary>
public sealed record MarkdownListNode(
    bool Ordered,
    int Start,
    IReadOnlyList<MarkdownItemNode> Items,
    bool Tight,
    SourceSpan Span) : MarkdownBlock(Span);

/// <summary>A GFM pipe table. The first row is the header. Align entries are "", "left", "center", or "right".</summary>
public sealed record MarkdownTableNode(
    IReadOnlyList<string> Align,
    IReadOnlyList<IReadOnlyList<IReadOnlyList<MarkdownInline>>> Rows,
    SourceSpan Span) : MarkdownBlock(Span)
{
    public IReadOnlyList<IReadOnlyList<IReadOnlyList<MarkdownInline>>> Rows { get; internal set; } = Rows;
    internal IReadOnlyList<MarkdownTableCellSyntax> Cells { get; set; } = [];
    internal IReadOnlyList<IReadOnlyList<SourceSpan?>> CellSpans { get; init; } = [];
}

/// <summary>A thematic break.</summary>
public sealed record MarkdownBreakNode(SourceSpan Span) : MarkdownBlock(Span);

/// <summary>A CommonMark HTML block, recognized without rendering or evaluating it.</summary>
public sealed record MarkdownHtmlBlockNode(string Text, SourceSpan Span) : MarkdownBlock(Span)
{
    public new string Text { get; init; } = Text;
}

/// <summary>An inline node.</summary>
public abstract record MarkdownInline(SourceSpan Span) : MarkdownSyntaxNode(Span)
{
    internal IReadOnlyList<MarkdownInline>? NestedInlines => this switch
    {
        MarkdownEmphasisNode emphasis => emphasis.Children,
        MarkdownStrikeNode strike => strike.Children,
        MarkdownLinkNode link => link.Label,
        _ => null,
    };

    internal MarkdownTextProjection? Projection { get; init; }
    internal MarkdownLink? UnresolvedReference { get; init; }
    /// <summary>Visits inline nodes without using the call stack for document nesting.</summary>
    public static IEnumerable<(MarkdownInline Node, bool Exit)> Walk(
        IReadOnlyList<MarkdownInline> nodes, bool includeImageLabels = true,
        CancellationToken cancellationToken = default)
    {
        var pending = new Stack<(IReadOnlyList<MarkdownInline> Nodes, int Index, MarkdownInline? Parent)>();
        pending.Push((nodes, 0, null));
        while (pending.TryPop(out var frame))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (frame.Index == frame.Nodes.Count)
            {
                if (frame.Parent is not null)
                    yield return (frame.Parent, true);
                continue;
            }

            var node = frame.Nodes[frame.Index];
            pending.Push((frame.Nodes, frame.Index + 1, frame.Parent));
            yield return (node, false);
            var children = !includeImageLabels && node is MarkdownLinkNode { Image: true } ? null : node.NestedInlines;
            if (children is not null)
                pending.Push((children, 0, node));
        }
    }
}

internal sealed record RawText(TextSlice Value, LineMap Map) : MarkdownInline(SourceSpan.Empty)
{
    public new string Text => field ??= Value.ToString();
}

internal sealed record LineMap(int[] LocalStarts, int[] BodyStarts, int TextLength, int BodyEnd)
{
    internal int[] EscapedPipes { get; init; } = [];
    internal int[]? ParagraphIndentColumns { get; init; }

    internal int UnitLength(int local) => EscapedPipes.Length != 0 && Array.BinarySearch(EscapedPipes, local) >= 0 ? 2 : 1;

    internal int RawLength(int from, int length)
    {
        var first = Array.BinarySearch(EscapedPipes, from);
        var after = Array.BinarySearch(EscapedPipes, from + length);
        return length + (after < 0 ? ~after : after) - (first < 0 ? ~first : first);
    }

    internal int GlobalEnd(int localEnd) => localEnd <= 0 ? Global(0)
        : Global(localEnd - 1) + UnitLength(localEnd - 1);

    public static LineMap Contiguous(int bodyStart, int length) =>
        new([], [], length, bodyStart + length);

    public int Global(int local)
    {
        if (BodyStarts.Length == 0)
            return BodyEnd - TextLength + local;
        if (TextLength == 0 || local <= 0)
        {
            return BodyStarts.Length == 0 ? BodyEnd : BodyStarts[0];
        }

        if (local >= TextLength)
        {
            return BodyEnd;
        }

        var index = Array.BinarySearch(LocalStarts, local);
        if (index < 0)
        {
            index = ~index - 1;
        }

        return BodyStarts[index] + (local - LocalStarts[index]);
    }
}

/// <summary>Plain text (entities already decoded).</summary>
public sealed record MarkdownTextNode : MarkdownInline
{
    internal MarkdownTextNode(MarkdownTextProjection projection, SourceSpan span) : base(span) => Projection = projection;
    public new string Text => Projection!.Text!;
}

/// <summary>Emphasis (level 1) or strong (level 2).</summary>
public sealed record MarkdownEmphasisNode(int Level, IReadOnlyList<MarkdownInline> Children, SourceSpan Span) : MarkdownInline(Span)
{
    public new IReadOnlyList<MarkdownInline> Children { get; init; } = Children;
}

/// <summary>GFM strikethrough.</summary>
public sealed record MarkdownStrikeNode(IReadOnlyList<MarkdownInline> Children, SourceSpan Span) : MarkdownInline(Span)
{
    public new IReadOnlyList<MarkdownInline> Children { get; init; } = Children;
}

/// <summary>A code span.</summary>
public sealed record MarkdownCodeSpanNode(string Code, SourceSpan Span) : MarkdownInline(Span);

/// <summary>A footnote use. A null number represents an unresolved label.</summary>
public sealed record MarkdownFootnoteReferenceNode(string Label, string NormalizedLabel, int? Number, int Occurrence,
    SourceSpan LabelSpan, SourceSpan Span) : MarkdownInline(Span)
{
    public bool IsResolved => Number.HasValue;
}

/// <summary>A link or image.</summary>
public sealed record MarkdownLinkNode(
    IReadOnlyList<MarkdownInline> Label,
    string Url,
    string? Title,
    bool Image,
    SourceSpan Span) : MarkdownInline(Span)
{
    public new string? Title { get; init; } = Title;
    internal SourceSpan? Destination { get; set; }
    internal MarkdownLinkSyntax? LinkSyntax { get; init; }
}

/// <summary>An autolink. Href is the link target; Text is the display text.</summary>
public sealed record MarkdownAutolinkNode(string Href, string Text, SourceSpan Span) : MarkdownInline(Span)
{
    public new string Text { get; init; } = Text;
}

/// <summary>Inline math content. Renders as a span (Markdig parity).</summary>
public sealed record MarkdownMathInlineNode(string Formula, SourceSpan Span) : MarkdownInline(Span);

/// <summary>A line break.</summary>
public sealed record MarkdownLineBreakNode(bool Hard, SourceSpan Span) : MarkdownInline(Span);

/// <summary>A CommonMark inline HTML token; Markdown between tags remains separate syntax.</summary>
public sealed record MarkdownHtmlInlineNode(string Text, SourceSpan Span) : MarkdownInline(Span)
{
    public new string Text { get; init; } = Text;
}
