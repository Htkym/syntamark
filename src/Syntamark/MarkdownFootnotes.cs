using System;
using System.Collections.Generic;
using System.Threading;

namespace Syntamark;

internal sealed class MarkdownFootnoteBinding
{
    internal bool Defined { get; set; }
    internal int? Number { get; set; }
    internal int Occurrences { get; set; }
}

internal sealed class MarkdownFootnoteState
{
    private readonly Dictionary<string, MarkdownFootnoteBinding> bindings = new(StringComparer.Ordinal);
    private int numbers;
    internal List<MarkdownDiagnostic> Diagnostics { get; } = new();

    internal (MarkdownFootnoteBinding Binding, bool Duplicate) Define(string normalized, SourceSpan labelSpan,
        ParseContext context)
    {
        if (!bindings.TryGetValue(normalized, out var binding))
            bindings.Add(normalized, binding = new MarkdownFootnoteBinding());
        var duplicate = binding.Defined;
        binding.Defined = true;
        if (duplicate)
        {
            context.Emit();
            Diagnostics.Add(new MarkdownDiagnostic("LMD030", MarkdownDiagnosticSeverity.Warning,
                "A footnote label is defined more than once; references use the first definition.",
                new SourceSpan(labelSpan.Start, labelSpan.Length), "footnote", "duplicateFootnote"));
        }
        return (binding, duplicate);
    }

    internal MarkdownFootnoteReferenceNode Reference(string label, string normalized, SourceSpan labelSpan,
        SourceSpan span, ParseContext context)
    {
        if (!bindings.TryGetValue(normalized, out var binding))
            bindings.Add(normalized, binding = new MarkdownFootnoteBinding());
        if (!binding.Defined)
        {
            context.Emit();
            Diagnostics.Add(new MarkdownDiagnostic("LMD031", MarkdownDiagnosticSeverity.Warning,
                "A footnote reference has no definition.", new SourceSpan(labelSpan.Start, labelSpan.Length),
                "footnote", "unresolvedFootnote"));
        }
        else if (!binding.Number.HasValue)
            binding.Number = ++numbers;
        return new MarkdownFootnoteReferenceNode(label, normalized, binding.Number, ++binding.Occurrences, labelSpan, span);
    }
}

public sealed class MarkdownFootnoteDefinition(MarkdownFootnoteDefinitionNode node, int offset)
{
    public string Label => node.Label;
    public string NormalizedLabel => node.NormalizedLabel;
    public int? Number => node.Number;
    public bool IsDuplicate => node.IsDuplicate;
    public SourceSpan RawSpan { get; } = new(checked(node.Span.Start + offset), node.Span.Length);
    public SourceSpan LabelRawSpan { get; } = new(checked(node.LabelSpan.Start + offset), node.LabelSpan.Length);
    public IReadOnlyList<SourceSpan> ContentRawSpans { get; } = Content(node, offset);

    private static IReadOnlyList<SourceSpan> Content(MarkdownFootnoteDefinitionNode node, int offset)
    {
        var spans = new SourceSpan[node.Children.Count];
        for (var index = 0; index < spans.Length; index++)
            spans[index] = new SourceSpan(checked(node.Children[index].Span.Start + offset), node.Children[index].Span.Length);
        return Freeze.Owned(spans);
    }
}

public sealed class MarkdownFootnoteReference(MarkdownFootnoteReferenceNode node, int offset)
{
    public string Label => node.Label;
    public string NormalizedLabel => node.NormalizedLabel;
    public int? Number => node.Number;
    public int Occurrence => node.Occurrence;
    public bool IsResolved => node.Number.HasValue;
    public SourceSpan RawSpan { get; } = new(checked(node.Span.Start + offset), node.Span.Length);
    public SourceSpan LabelRawSpan { get; } = new(checked(node.LabelSpan.Start + offset), node.LabelSpan.Length);
}

public sealed class MarkdownFootnoteDocument(MarkdownAnalysisResult analysis, IReadOnlyList<MarkdownFootnoteDefinition> definitions,
    IReadOnlyList<MarkdownFootnoteReference> references)
{
    public bool IsEnabled => Analysis.Document.Features.HasFlag(MarkdownFeatures.Footnotes);
    public static MarkdownFootnoteDocument FromAnalysis(MarkdownAnalysisResult analysis, CancellationToken cancellationToken = default) =>
        MarkdownFootnotes.FromAnalysis(analysis, cancellationToken);
    public MarkdownAnalysisResult Analysis { get; } = analysis;
    public IReadOnlyList<MarkdownFootnoteDefinition> Definitions { get; } = Freeze.Owned(definitions);
    public IReadOnlyList<MarkdownFootnoteReference> References { get; } = Freeze.Owned(references);
}

internal static class MarkdownFootnotes
{
    internal static bool TryMarker(TextSlice text, int start, ParseContext context, out string label, out int end)
    {
        label = string.Empty;
        end = start;
        if (start + 3 >= text.Length || text[start] != '[' || text[start + 1] != '^')
            return false;
        for (var cursor = start + 2; cursor < text.Length && cursor - start <= ParserLimits.MaxReferenceLabelLength + 2; cursor++)
        {
            context.Scan();
            var ch = text[cursor];
            if (ch is '\r' or '\n' or '[')
                return false;
            if (ch == '\\' && cursor + 1 < text.Length && text[cursor + 1] is not ('\r' or '\n'))
            {
                cursor++;
                continue;
            }
            if (ch != ']')
                continue;
            label = text.Substring(start + 2, cursor - start - 2);
            if (label.Trim().Length == 0)
                return false;
            end = cursor + 1;
            return true;
        }
        return false;
    }

    internal static MarkdownFootnoteDocument Analyze(string raw, string scopeId, string sourceId, string? sourceVersion,
        MarkdownParseOptions options, CancellationToken cancellationToken)
    {
        var analysis = MarkdownParser.Analyze(raw, MarkdownAnalysisParts.All, scopeId, sourceId,
            sourceVersion, options, cancellationToken);
        return FromAnalysis(analysis, cancellationToken);
    }

    internal static MarkdownFootnoteDocument FromAnalysis(MarkdownAnalysisResult analysis, CancellationToken cancellationToken)
    {
        if (analysis.Blocks is null)
            return new MarkdownFootnoteDocument(analysis, Freeze.Empty<MarkdownFootnoteDefinition>(), Freeze.Empty<MarkdownFootnoteReference>());
        var definitions = new List<MarkdownFootnoteDefinition>();
        var references = new List<MarkdownFootnoteReference>();
        const int offset = 0;
        var pending = new Stack<MarkdownBlock>();
        for (var index = analysis.Blocks.Count - 1; index >= 0; index--)
            pending.Push(analysis.Blocks[index]);
        while (pending.Count != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var block = pending.Pop();
            IReadOnlyList<MarkdownBlock>? children = block switch
            {
                MarkdownFootnoteDefinitionNode definition => definition.Children,
                MarkdownQuoteNode quote => quote.Children,
                MarkdownDirectiveNode directive => directive.Children,
                MarkdownAdmonitionNode admonition => admonition.Children,
                _ => null,
            };
            if (block is MarkdownFootnoteDefinitionNode footnote)
                definitions.Add(new MarkdownFootnoteDefinition(footnote, offset));
            if (block is MarkdownListNode list)
                for (var item = list.Items.Count - 1; item >= 0; item--)
                    for (var index = list.Items[item].Children.Count - 1; index >= 0; index--)
                        pending.Push(list.Items[item].Children[index]);
            if (children is not null)
                for (var index = children.Count - 1; index >= 0; index--)
                    pending.Push(children[index]);
            if (block is MarkdownParagraphNode paragraph)
                Collect(paragraph.Inlines);
            else if (block is MarkdownHeadingNode heading)
                Collect(heading.Inlines);
            else if (block is MarkdownTableNode table)
                foreach (var row in table.Rows)
                    foreach (var cell in row)
                        Collect(cell);
        }
        references.Sort(static (left, right) => left.RawSpan.Start.CompareTo(right.RawSpan.Start));
        return new MarkdownFootnoteDocument(analysis, definitions, references);

        void Collect(IReadOnlyList<MarkdownInline> inlines)
        {
            foreach (var (node, exit) in MarkdownInline.Walk(inlines, cancellationToken: cancellationToken))
                if (!exit && node is MarkdownFootnoteReferenceNode reference)
                    references.Add(new MarkdownFootnoteReference(reference, offset));
        }
    }
}

internal static partial class BlockParser
{
    private sealed partial class Parser
    {
        private bool IsFootnoteStart(Line line)
        {
            if (context?.Options.HasFootnotes != true)
                return false;
            var indent = CountIndent(line.Text, 0, context);
            return indent.Columns < 4
                && MarkdownFootnotes.TryMarker(line.Text, indent.Chars, context, out _, out var end)
                && end < line.Text.Length && line.Text[end] == ':';
        }

        private bool TryParseFootnote(int index, int to, int depth, out MarkdownFootnoteDefinitionNode? footnote, out int next)
        {
            footnote = null;
            next = index;
            var first = Lines[index];
            if (!IsFootnoteStart(first))
                return false;
            var activeContext = context!;
            var indent = CountIndent(first.Text, 0, context);
            MarkdownFootnotes.TryMarker(first.Text, indent.Chars, activeContext, out var label, out var markerEnd);
            var labelSpan = new SourceSpan(first.Offset + indent.Chars + 2, markerEnd - indent.Chars - 3);
            var normalized = NormalizeLabel(InlineParser.DecodeEscapesAndEntities(label, context), context);
            var binding = Resolve ? activeContext.Footnotes.Define(normalized, labelSpan, activeContext)
                : (Binding: new MarkdownFootnoteBinding(), Duplicate: false);
            if (Resolve)
                activeContext.Emit();
            var contentStart = markerEnd + 1;
            while (contentStart < first.Text.Length && first.Text[contentStart] is ' ' or '\t')
            {
                activeContext.Scan();
                contentStart++;
            }
            using var content = new LineBuffer();
            content.Add(new Line(first.Text[contentStart..], first.Offset + contentStart, first.Break));
            var cursor = index + 1;
            var last = index;
            while (cursor < to)
            {
                activeContext.Scan();
                var line = Lines[cursor];
                if (IsBlank(line.Text, context))
                {
                    var probe = cursor + 1;
                    while (probe < to && IsBlank(Lines[probe].Text, context))
                    {
                        activeContext.Scan();
                        probe++;
                    }
                    if (probe >= to || CountIndent(Lines[probe].Text, 0, context).Columns < 4)
                        break;
                    while (cursor < probe)
                    {
                        activeContext.Scan();
                        var blank = Lines[cursor++];
                        content.Add(new Line(string.Empty, blank.Offset + blank.Text.Length, blank.Break));
                    }
                    continue;
                }
                if (CountIndent(line.Text, 0, context).Columns < 4)
                    break;
                var stripped = StripColumns(line.Text, 4, context);
                content.Add(new Line(stripped.Text, line.Offset + stripped.Chars, line.Break));
                last = cursor++;
            }
            var children = new Parser(content, cancellationToken, resolveInlines: Resolve, references: References,
                context: context).ParseRange(0, content.Count, depth + 1);
            var end = Lines[last].Offset + Lines[last].Text.Length;
            footnote = new MarkdownFootnoteDefinitionNode(label, normalized, labelSpan, children.AsReadOnly(),
                new SourceSpan(first.Offset + indent.Chars, end - first.Offset - indent.Chars))
            { Binding = binding.Binding, IsDuplicate = binding.Duplicate };
            next = cursor;
            return true;
        }
    }
}
