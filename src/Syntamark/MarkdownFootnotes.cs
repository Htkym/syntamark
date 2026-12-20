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

public sealed class MarkdownFootnoteDocument
{
    private MarkdownFootnoteDocument(MarkdownAnalysisResult analysis, List<MarkdownFootnoteDefinitionNode> definitions,
        List<MarkdownFootnoteReferenceNode> references)
    {
        Analysis = analysis;
        Definitions = Freeze.Owned(definitions);
        References = Freeze.Owned(references);
    }

    public bool IsEnabled => (Analysis.Document.Features & MarkdownFeatures.Footnotes) != 0;
    public MarkdownAnalysisResult Analysis { get; }
    public IReadOnlyList<MarkdownFootnoteDefinitionNode> Definitions { get; }
    public IReadOnlyList<MarkdownFootnoteReferenceNode> References { get; }

    public static MarkdownFootnoteDocument FromAnalysis(MarkdownAnalysisResult analysis, CancellationToken cancellationToken = default)
    {
        if (analysis is null)
            throw new ArgumentNullException(nameof(analysis));
        if ((analysis.RequestedParts & MarkdownAnalysisParts.Syntax) == 0)
            throw new ArgumentException("Footnotes require a syntax tree. Request MarkdownAnalysisParts.Syntax.", nameof(analysis));
        cancellationToken.ThrowIfCancellationRequested();
        var definitions = new List<MarkdownFootnoteDefinitionNode>();
        var references = new List<MarkdownFootnoteReferenceNode>();
        if (analysis.Root is { } root && (analysis.Document.Features & MarkdownFeatures.Footnotes) != 0)
        {
            foreach (var node in root.DescendantsAndSelf(cancellationToken))
            {
                if (node is MarkdownFootnoteDefinitionNode definition)
                    definitions.Add(definition);
                else if (node is MarkdownFootnoteReferenceNode reference)
                    references.Add(reference);
            }
        }
        return new(analysis, definitions, references);
    }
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
