using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Syntamark;

using System.Text.RegularExpressions;

internal sealed record Reference(string Url, string? Title);

internal static partial class BlockParser
{
    internal readonly record struct Line(TextSlice Text, int Offset, string Break)
    {
        internal bool Lazy { get; init; }
        internal int ParagraphIndentColumns { get; init; }
        internal int Padding { get; init; }
        internal SourceSpan? ExpandedPrefix { get; init; }
        internal int Column { get; init; }
        internal string? IndentText { get; init; }
        internal int RawOffset(int local) => Offset + (local - Padding);
    }

    private sealed class LineBuffer(int capacity = 0) : IDisposable
    {
#if NETSTANDARD2_0
        private Line[] buffer = capacity == 0 ? Array.Empty<Line>() : new Line[capacity];
#else
        private Line[] buffer = capacity == 0 ? Array.Empty<Line>() : System.Buffers.ArrayPool<Line>.Shared.Rent(capacity);
#endif
        internal int Count { get; private set; }
        internal ref readonly Line this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Count)
                    throw new ArgumentOutOfRangeException(nameof(index));
                return ref buffer[index];
            }
        }

        internal void Add(in Line line)
        {
            if (Count == buffer.Length)
                Grow();
            buffer[Count++] = line;
        }

        private void Grow()
        {
#if NETSTANDARD2_0
            Array.Resize(ref buffer, Math.Max(4, Count * 2));
#else
            var expanded = System.Buffers.ArrayPool<Line>.Shared.Rent(Math.Max(1, Count * 2));
            Array.Copy(buffer, expanded, Count);
            ReturnBuffer();
            buffer = expanded;
#endif
        }

        internal void Clear()
        {
            Array.Clear(buffer, 0, Count);
            Count = 0;
        }

        internal void RemoveLast() => buffer[--Count] = default;

        public void Dispose()
        {
#if !NETSTANDARD2_0
            ReturnBuffer();
#endif
            buffer = Array.Empty<Line>();
            Count = 0;
        }

#if !NETSTANDARD2_0
        private void ReturnBuffer()
        {
            if (buffer.Length != 0)
            {
                Array.Clear(buffer, 0, Count);
                System.Buffers.ArrayPool<Line>.Shared.Return(buffer);
            }
        }
#endif
    }

    private static void SplitLines(TextSlice text, ParseContext context, int start, LineBuffer lines)
    {
#if NETSTANDARD2_0
        const bool hasNull = true;
#else
        var contiguous = text.IsContiguous;
        var span = contiguous ? text.Span : default;
        var hasNull = !contiguous || span[start..].Contains('\0');
#endif
        while (start < text.Length)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var end = start;
#if !NETSTANDARD2_0
            if (contiguous)
            {
                var distance = span[start..].IndexOfAny('\r', '\n');
                end = distance < 0 ? text.Length : start + distance;
            }
            else
#endif
            {
                while (end < text.Length && text[end] is not ('\r' or '\n'))
                    end++;
            }
            var value = text[start..end];
            if (hasNull && value.Contains('\0'))
                value = value.ToString().Replace('\0', '\uFFFD');
            var ending = end == text.Length ? "" : text[end] == '\n' ? "\n"
                : end + 1 < text.Length && text[end + 1] == '\n' ? "\r\n" : "\r";
            lines.Add(new Line(value, start, ending));
            if (ending.Length == 0)
                return;
            start = end + ending.Length;
        }
        lines.Add(new Line(string.Empty, start, string.Empty));
    }

    internal static IReadOnlyList<MarkdownBlock> ParseFactsBlocks(
        TextSlice body, ParseContext context, int start)
    {
        context.Scan(body.Length + 8L * (body.Length - start));
        var capacity = 0;
#if !NETSTANDARD2_0
        if (body.IsContiguous)
            capacity = Math.Min(4096, body.Span.Slice(start).Count('\n') + 1);
#endif
        using var lines = new LineBuffer(capacity);
        SplitLines(body, context, start, lines);
        var parser = new Parser(lines, context.CancellationToken, context: context);
        var raw = parser.ParseRange(0, parser.Lines.Count, 0);
        ResolveInlines(raw, parser.References, context);
        return raw.AsReadOnly();
    }

    private static IReadOnlyList<MarkdownBlock> ParseStructure(
        LineBuffer lines,
        int depth,
        CancellationToken cancellationToken, ParseContext? context = null)
    {
        var parser = new Parser(lines, cancellationToken, resolveInlines: false, context: context);
        return parser.ParseRange(0, lines.Count, depth);
    }

    private static void ResolveInlines(IReadOnlyList<MarkdownBlock> blocks,
        Dictionary<string, Reference> references, ParseContext context)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            context.Scan(8);
            switch (blocks[i])
            {
                case MarkdownParagraphNode paragraph when paragraph.RawContent is { } source:
                    paragraph.Inlines = ResolveRaw(source, references, context);
                    if (!context.CaptureUnsupportedSyntax)
                        paragraph.RawContent = null;
                    break;
                case MarkdownHeadingNode heading when heading.RawContent is { } source:
                    heading.Inlines = ResolveRaw(source, references, context, true);
                    break;
                case MarkdownTableNode table:
                    ResolveTable(table, references, context);
                    break;
                case MarkdownListNode list:
                    for (var item = 0; item < list.Items.Count; item++)
                        ResolveInlines(list.Items[item].Children, references, context);
                    break;
                case { NestedBlocks: { } children }:
                    ResolveInlines(children, references, context);
                    break;
            }
        }
    }

    private static void ResolveTable(MarkdownTableNode table, Dictionary<string, Reference> references, ParseContext context)
    {
        var rows = new IReadOnlyList<IReadOnlyList<MarkdownInline>>[table.Rows.Count];
        for (var row = 0; row < rows.Length; row++)
        {
            var cells = new IReadOnlyList<MarkdownInline>[table.Rows[row].Count];
            for (var col = 0; col < cells.Length; col++)
            {
                var cell = table.Rows[row][col];
                cells[col] = cell.Count == 0 ? Array.Empty<MarkdownInline>() : ResolveRaw((RawText)cell[0], references, context);
            }
            rows[row] = Freeze.Owned(cells);
        }
        table.Rows = Freeze.Owned(rows);
    }

    private static IReadOnlyList<MarkdownInline> ResolveRaw(
        RawText raw, Dictionary<string, Reference> references, ParseContext context, bool heading = false)
    {
        if (!context.Wants(MarkdownAnalysisParts.Syntax | MarkdownAnalysisParts.TextRegions | MarkdownAnalysisParts.UnsupportedSyntax)
            && !(heading && context.Wants(MarkdownAnalysisParts.Headings)))
        {
            var links = context.Wants(MarkdownAnalysisParts.Links);
            if (!links && !context.Wants(MarkdownAnalysisParts.CodeSpans))
                return Array.Empty<MarkdownInline>();
            context.Scan(raw.Value.Length);
            if (!NeedsInline(raw.Value, context))
                return Array.Empty<MarkdownInline>();
        }
        if (raw.Value.Length == 0)
            return Array.Empty<MarkdownInline>();
        if (!InlineParser.HasMarkup(raw.Value))
        {
            context.Scan(8L * raw.Value.Length);
            var span = new SourceSpan(raw.Map.Global(0), raw.Map.GlobalEnd(raw.Value.Length) - raw.Map.Global(0));
            var projection = MarkdownSourceMapping.Local(raw.Value, raw.Map, 0, raw.Value.Length);
            return [new MarkdownTextNode(projection, span)];
        }
        return InlineParser.Parse(raw.Value, raw.Map, references, context.CancellationToken, context).AsReadOnly();
    }

    private static bool NeedsInline(TextSlice text, ParseContext context)
    {
        if (context.Wants(MarkdownAnalysisParts.CodeSpans) && text.Contains('`'))
            return true;
        if (!context.Wants(MarkdownAnalysisParts.Links))
            return false;
#if !NETSTANDARD2_0
        if (text.IsContiguous)
        {
            var span = text.Span;
            return span.IndexOfAny('[', '<') >= 0 || context.Options.Has(MarkdownFeatures.Autolinks)
                && (span.Contains("http".AsSpan(), StringComparison.Ordinal) || span.Contains("www.".AsSpan(), StringComparison.Ordinal));
        }
#endif
        return text.IndexOfAny("[<") >= 0 || context.Options.Has(MarkdownFeatures.Autolinks)
            && (text.IndexOf("http", 0, StringComparison.Ordinal) >= 0 || text.IndexOf("www.", 0, StringComparison.Ordinal) >= 0);
    }

    internal static string NormalizeLabel(string label, ParseContext? context = null) =>
        Characters.NormalizeReferenceLabel(label, context);

    private sealed partial class Parser(LineBuffer lines, CancellationToken cancellationToken,
        bool resolveInlines = true, Dictionary<string, Reference>? references = null, ParseContext? context = null)
    {
        public LineBuffer Lines { get; } = lines;

        private bool Resolve => resolveInlines;

        public Dictionary<string, Reference> References { get; } =
            references ?? new(StringComparer.OrdinalIgnoreCase);

        public List<MarkdownBlock> ParseRange(int from, int to, int depth)
        {
            context?.Depth(depth);
            var blocks = new List<MarkdownBlock>(to - from == 1 ? 1 : 0);
            var index = from;
            while (index < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                ref readonly var line = ref Lines[index];
                context?.Scan(line.Text.Length);
                if (IsBlank(line.Text, context))
                {
                    index++;
                    continue;
                }

                var first = line.Text[0];
                var indented = first is ' ' or '\t';
                if (indented)
                    first = line.Text[CountIndent(line.Text, 0, context).Chars];
                if (line.Lazy || !indented && !CanStartBlock(first))
                {
                    ParseParagraph(blocks, index, to, out index);
                }
                else if (first is '`' or '~' && TryParseFenced(index, to, out var fenced, out var next))
                {
                    if (fenced is not null)
                        blocks.Add(fenced);
                    index = next;
                }
                else if (first == ':' && context?.Options.Has(MarkdownFeatures.Directives) == true && TryParseDirective(index, to, depth, out var directive, out next))
                {
                    blocks.Add(directive!);
                    index = next;
                }
                else if (first == '$' && context?.Options.Has(MarkdownFeatures.Math) == true && TryParseMath(index, to, out var math, out next))
                {
                    blocks.Add(math!);
                    index = next;
                }
                else if (first == '#' && TryParseAtx(line, out var heading))
                {
                    blocks.Add(heading!);
                    index++;
                }
                else if (first is '-' or '*' or '_' && TryParseThematic(line))
                {
                    blocks.Add(new MarkdownBreakNode(SpanOf(line)));
                    index++;
                }
                else if (first == '<' && TryParseHtml(index, to, out var html, out next))
                {
                    blocks.Add(html!);
                    index = next;
                }
                else if (first == '>' && TryParseQuote(index, to, depth, out var quote, out next))
                {
                    if (quote is not null)
                        blocks.Add(quote);
                    index = next;
                }
                else if (first is '-' or '*' or '+' or >= '0' and <= '9' && TryParseList(index, to, depth, out var list, out next))
                {
                    if (list is not null)
                        blocks.Add(list);
                    index = next;
                }
                else if (indented && TryParseIndentedCode(index, to, out var code, out next))
                {
                    blocks.Add(code!);
                    index = next;
                }
                else if (first == '[' && TryParseFootnote(index, to, depth, out var footnote, out next))
                {
                    blocks.Add(footnote!);
                    index = next;
                }
                else if (first == '[' && TryParseReference(index, to, out next))
                {
                    index = next;
                }
                else
                {
                    ParseParagraph(blocks, index, to, out index);
                }
            }

            return blocks;
        }

        private static bool CanStartBlock(char first) =>
            first is ' ' or '\t' or '#' or '`' or '~' or ':' or '$' or '*' or '_' or '-' or '+'
                or '<' or '>' or '[' or >= '0' and <= '9';

        private void ParseParagraph(List<MarkdownBlock> blocks, int from, int to, out int next)
        {
            var initial = StripLeading(Lines[from]);
            if (from + 1 == to || Lines[from + 1].Text.Length == 0)
            {
                next = from + 1;
                if (Resolve && !NeedsAllInlines && !NeedsInline(initial.Text))
                    return;
                var span = new SourceSpan(initial.Offset, initial.Text.Length);
                var literal = initial.Text.TrimEnd(' ', '\t');
                if (Resolve && !context!.CaptureUnsupportedSyntax && literal.Length != 0 && !InlineParser.HasMarkup(literal))
                {
                    context.Scan(8L * literal.Length);
                    var envelope = new SourceSpan(initial.Offset, literal.Length);
                    var projection = new MarkdownTextProjection(literal, envelope, MarkdownSegmentKind.Linear);
                    blocks.Add(new MarkdownParagraphNode([new MarkdownTextNode(projection, envelope)], span)
                    {
                        Projected = projection,
                    });
                    return;
                }
                if (context?.CaptureUnsupportedSyntax != true)
                {
                    blocks.Add(new MarkdownParagraphNode([], span)
                    {
                        RawContent = Resolve ? new RawText(literal, LineMap.Contiguous(initial.Offset, literal.Length)) : null,
                    });
                    return;
                }
            }
            using var acc = new LineBuffer();
            acc.Add(initial);
            var index = from + 1;
            var closingKind = 0;
            while (index < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                ref readonly var line = ref Lines[index];
                context?.Scan(line.Text.Length);
                if (IsBlank(line.Text, context))
                {
                    break;
                }

                var first = line.Text[0];
                if (!CanStartBlock(first) && first is not ('=' or '|'))
                {
                    acc.Add(line);
                    index++;
                    continue;
                }
                if (!line.Lazy && IsSetextUnderline(line.Text))
                {
                    closingKind = line.Text.TrimStart(' ', '\t')[0] == '=' ? 1 : 2;
                    index++;
                    break;
                }

                if (context?.Options.Has(MarkdownFeatures.Tables) == true && IsTableDelimiter(line.Text, acc))
                {
                    closingKind = 3;
                    break;
                }

                if (!line.Lazy && (TryParseFenced(index, to, out _, out _)
                    || TryParseAtx(line, out _)
                    || TryParseQuoteStart(line) >= 0
                    || (context?.Options.Has(MarkdownFeatures.Directives) == true && IsDirectiveStart(line.Text))
                    || IsThematic(line.Text)
                    || (TryParseListStart(line, out var marker) && CanInterruptParagraph(marker))
                    || (context?.Options.HasFootnotes == true && IsFootnoteStart(line))
                    || (context?.Options.Has(MarkdownFeatures.Math) == true && IsMathBlockStart(index, to))
                    || (HtmlStartKind(line) is > 0 and < 7)))
                {
                    break;
                }

                acc.Add(StripLeading(line));
                index++;
            }

            next = index;
            if (closingKind is 1 or 2)
            {
                var start = acc[0].Offset;
                var end = RawEnd(Lines[index - 1]);
                blocks.Add(new MarkdownHeadingNode(closingKind, [], new SourceSpan(start, end - start))
                {
                    RawContent = Resolve ? InlineContent(acc) : null,
                });
                return;
            }

            if (closingKind == 3 && TryParseTable(acc[^1], index, to, out var table, out var afterTable))
            {
                acc.RemoveLast();
                if (acc.Count != 0)
                    AddParagraph(acc, blocks);
                if (table is not null)
                    blocks.Add(table);
                next = afterTable;
                return;
            }
            AddParagraph(acc, blocks);
        }

        private void AddParagraph(LineBuffer acc, List<MarkdownBlock> blocks)
        {
            if (Resolve && !NeedsAllInlines)
            {
                var needed = false;
                for (var i = 0; i < acc.Count; i++)
                {
                    if (NeedsInline(acc[i].Text))
                    {
                        needed = true;
                        break;
                    }
                }
                if (!needed)
                    return;
            }
            var start = acc[0].Offset;
            var end = RawEnd(acc[^1]);
            var span = new SourceSpan(start, end - start);
            if (Resolve && !context!.CaptureUnsupportedSyntax && TryPlainLines(acc, span, out var paragraph))
            {
                blocks.Add(paragraph!);
                return;
            }
            blocks.Add(new MarkdownParagraphNode([], span)
            {
                RawContent = Resolve ? InlineContent(acc) : null,
            });
        }

        private bool TryPlainLines(LineBuffer lines, SourceSpan span, out MarkdownParagraphNode? paragraph)
        {
            paragraph = null;
            var linear = true;
            for (var i = 0; i < lines.Count; i++)
            {
                ref readonly var line = ref lines[i];
                if (line.Text.Length == 0 || line.Text[^1] is ' ' or '\t' || InlineParser.HasMarkup(line.Text))
                    return false;
                if (i == 0)
                    continue;
                ref readonly var previous = ref lines[i - 1];
                if (!previous.Text.Adjacent(line.Text, previous.Break.Length))
                    return false;
                linear &= previous.Break == "\n";
            }
            context!.Scan(8L * span.Length);
            var children = new MarkdownInline[lines.Count * 2 - 1];
            for (var i = 0; i < lines.Count; i++)
            {
                ref readonly var line = ref lines[i];
                var range = new SourceSpan(line.Offset, line.Text.Length);
                children[i * 2] = new MarkdownTextNode(new MarkdownTextProjection(line.Text, range, MarkdownSegmentKind.Linear), range);
                if (i > 0)
                {
                    var width = lines[i - 1].Break.Length;
                    var newline = new SourceSpan(line.Offset - width, width);
                    children[i * 2 - 1] = new MarkdownLineBreakNode(false, newline)
                    {
                        Projection = new MarkdownTextProjection("\n", newline, width == 1 ? MarkdownSegmentKind.Linear : MarkdownSegmentKind.Atomic),
                    };
                }
            }
            paragraph = new MarkdownParagraphNode(Freeze.Owned(children), span);
            if (linear)
                paragraph.Projected = new MarkdownTextProjection(lines[0].Text.Through(lines[^1].Text), span, MarkdownSegmentKind.Linear);
            return true;
        }

        private bool NeedsAllInlines => context!.Wants(MarkdownAnalysisParts.Syntax | MarkdownAnalysisParts.TextRegions
            | MarkdownAnalysisParts.UnsupportedSyntax);

        private bool NeedsInline(TextSlice text) => BlockParser.NeedsInline(text, context!);

        private RawText InlineContent(LineBuffer acc)
        {
            var joined = JoinLines(acc);
            return new RawText(joined.Text, joined.Map);
        }

        private Line StripLeading(in Line line)
        {
            if (line.Text.Length == 0 || line.Text[0] is not (' ' or '\t'))
                return line;
            var stripped = line.Text.TrimStart(' ', '\t');
            return stripped.Length == line.Text.Length
                ? line
                : new Line(stripped, line.RawOffset(line.Text.Length - stripped.Length), line.Break)
                {
                    Lazy = line.Lazy,
                    ParagraphIndentColumns = context?.CaptureUnsupportedSyntax == true ? CountIndent(line.Text, 0, context).Columns : 0,
                };
        }

        private (TextSlice Text, LineMap Map) JoinLines(LineBuffer acc)
        {
            var last = acc[^1];
            if (acc.Count == 1)
            {
                var lastText = last.Text.TrimEnd(' ', '\t');
                if (context?.CaptureUnsupportedSyntax != true)
                    return (lastText, LineMap.Contiguous(last.Offset, lastText.Length));
                return (lastText, new LineMap([0], [last.Offset], lastText.Length, last.Offset + lastText.Length)
                {
                    ParagraphIndentColumns = context?.CaptureUnsupportedSyntax == true ? [last.ParagraphIndentColumns] : null,
                });
            }
            var lastLength = last.Text.Length;
            while (lastLength > 0 && last.Text[lastLength - 1] is ' ' or '\t')
                lastLength--;

            if (context?.CaptureUnsupportedSyntax != true)
            {
                var contiguous = true;
                for (var i = 1; i < acc.Count; i++)
                    if (!acc[i - 1].Text.Adjacent(acc[i].Text, acc[i - 1].Break.Length))
                    {
                        contiguous = false;
                        break;
                    }
                if (contiguous)
                {
                    var joined = acc[0].Text.Through(last.Text.Slice(0, lastLength));
                    return (joined, LineMap.Contiguous(acc[0].Offset, joined.Length));
                }
            }
            var builder = new System.Text.StringBuilder();
            var localStarts = new List<int>(acc.Count);
            var bodyStarts = new List<int>(acc.Count);
            for (var i = 0; i < acc.Count; i++)
            {
                context?.Scan(8);
                localStarts.Add(builder.Length);
                bodyStarts.Add(acc[i].Offset);
                var source = acc[i].Text;
                builder.Append(source.Substring(0, i + 1 < acc.Count ? source.Length : lastLength));
                if (i + 1 < acc.Count)
                {
                    builder.Append(acc[i].Break);
                }
            }

            var text = builder.ToString();
            return (text, new LineMap([.. localStarts], [.. bodyStarts], text.Length, last.Offset + lastLength)
            {
                ParagraphIndentColumns = context?.CaptureUnsupportedSyntax == true ? Enumerable.Range(0, acc.Count).Select(i => acc[i].ParagraphIndentColumns).ToArray() : null,
            });
        }

        private bool TryParseFenced(int index, int to, out MarkdownCodeNode? code, out int next)
        {
            code = null;
            next = index;
            var line = Lines[index].Text;
            context?.Scan(line.Length);
            var indent = CountIndent(line, 0, context);
            if (indent.Columns >= 4 || indent.Chars >= line.Length)
            {
                return false;
            }

            var fenceChar = line[indent.Chars];
            if (fenceChar is not ('`' or '~'))
            {
                return false;
            }

            var run = 0;
            while (indent.Chars + run < line.Length && line[indent.Chars + run] == fenceChar)
            {
                context?.Scan(8);
                run++;
            }

            if (run < 3)
            {
                return false;
            }

            var infoSlice = line[(indent.Chars + run)..].Trim(' ', '\t');
            if (fenceChar == '`' && infoSlice.Contains('`'))
            {
                return false;
            }

            if (Resolve && !context!.Wants(MarkdownAnalysisParts.Fences | MarkdownAnalysisParts.Syntax | MarkdownAnalysisParts.UnsupportedSyntax))
            {
                next = index + 1;
                while (next < to && !IsClosingFence(Lines[next].Text, fenceChar, run))
                {
                    context.Scan(8);
                    next++;
                }
                if (next < to)
                    next++;
                return true;
            }

            var info = infoSlice.ToString();
            var infoEnd = 0;
            while (infoEnd < info.Length && info[infoEnd] is not (' ' or '\t'))
                infoEnd++;
            var infoWord = infoEnd == 0 ? null : info.Substring(0, infoEnd);
            if (infoWord is not null)
                infoWord = InlineParser.DecodeEscapesAndEntities(infoWord, context);
            var meta = infoEnd < info.Length && context?.Options.Has(MarkdownFeatures.Directives) == true ? ParseCodeMeta(info) : null;
            using var contentLines = new LineBuffer();
            SourceSpan? closing = null;
            var cursor = index + 1;
            while (cursor < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                var candidate = Lines[cursor].Text;
                context?.Scan(candidate.Length);
                if (cursor + 1 == to && candidate.Length == 0 && Lines[cursor].Break.Length == 0)
                {
                    cursor++;
                    break;
                }
                if (IsClosingFence(candidate, fenceChar, run))
                {
                    var closeIndent = CountIndent(candidate, 0, context);
                    var closeRun = 0;
                    while (closeIndent.Chars + closeRun < candidate.Length && candidate[closeIndent.Chars + closeRun] == fenceChar)
                    {
                        context?.Scan(8);
                        closeRun++;
                    }
                    closing = new SourceSpan(Lines[cursor].RawOffset(closeIndent.Chars), closeRun);
                    cursor++;
                    break;
                }

                var contentLine = indent.Columns == 0 ? Lines[cursor] : StripLine(Lines[cursor], Math.Min(indent.Columns, CountIndent(candidate, 0, context).Columns));
                contentLines.Add(contentLine);
                cursor++;
            }

            next = cursor;
            var start = RawStart(Lines[index]);
            var lastLine = cursor - 1;
            var end = RawEnd(Lines[lastLine]);
            if (context is not null)
            {
                var markerEnd = indent.Chars + run;
                var infoStart = markerEnd;
                while (infoStart < line.Length && (line[infoStart] is ' ' or '\t'))
                {
                    context.Scan(8);
                    infoStart++;
                }
                var openingOffset = Lines[index].Offset - Lines[index].Padding;
                var contentStart = RawEnd(Lines[index]) + Lines[index].Break.Length;
                var contentEnd = closing.HasValue ? RawStart(Lines[cursor - 1]) : end;
                var projected = FenceContent(contentLines);
                if (infoEnd == info.Length)
                    context.Scan(infoEnd);
                var syntax = new MarkdownFenceSyntax(new SourceSpan(openingOffset + indent.Chars, run),
                    info.Length == 0 ? null : new SourceSpan(openingOffset + infoStart, info.Length),
                    new SourceSpan(contentStart, Math.Max(0, contentEnd - contentStart)), closing,
                    infoEnd == info.Length ? infoWord : InlineParser.DecodeEscapesAndEntities(info, context), projected);
                var text = projected.Text!;
                if (contentLines.Count > 0 && contentLines[^1].Break.Length == 0)
                    text += "\n";
                code = new MarkdownCodeNode(text, infoWord, true, new SourceSpan(start, end - start), meta)
                {
                    FenceSyntax = syntax,
                };
            }
            return true;
        }

        private MarkdownTextProjection FenceContent(LineBuffer lines)
        {
            var pieces = new List<MarkdownTextProjection>(lines.Count * 2);
            for (var i = 0; i < lines.Count; i++)
            {
                ref readonly var source = ref lines[i];
                context!.Scan(8);
                if (source.Padding > 0 && source.ExpandedPrefix is { } prefix)
                {
                    var indent = source.IndentText ?? source.Text[..source.Padding];
                    pieces.Add(new MarkdownTextProjection(indent, prefix, MarkdownSegmentKind.Atomic));
                }
                var remaining = source.Text[source.Padding..];
                if (remaining.Length != 0)
                    pieces.Add(new MarkdownTextProjection(remaining, new SourceSpan(source.Offset, remaining.Length), MarkdownSegmentKind.Linear));
                if (source.Break.Length != 0)
                    pieces.Add(new MarkdownTextProjection("\n", new SourceSpan(RawEnd(source), source.Break.Length),
                        source.Break == "\n" ? MarkdownSegmentKind.Linear : MarkdownSegmentKind.Atomic));
            }
            return MarkdownSourceMapping.Join(pieces);
        }

        private int HtmlStartKind(in Line line)
        {
            var indent = CountIndent(line.Text, 0, context);
            return indent.Columns < 4 && indent.Chars < line.Text.Length && line.Text[indent.Chars] == '<' ? CommonMarkHtml.BlockKind(line.Text.ToString(), indent.Chars, context) : 0;
        }

        private bool TryParseHtml(int index, int to, out MarkdownHtmlBlockNode? html, out int next)
        {
            html = null;
            next = index;
            var kind = HtmlStartKind(Lines[index]);
            if (kind == 0)
                return false;
            var text = new System.Text.StringBuilder();
            var cursor = index;
            var end = Lines[index].Offset;
            while (cursor < to)
            {
                cancellationToken.ThrowIfCancellationRequested();
                context?.Scan(8);
                ref readonly var line = ref Lines[cursor];
                if (kind >= 6 && IsBlank(line.Text, context))
                    break;
                text.Append(CodeLineText(line));
                if (line.Break.Length != 0)
                    text.Append('\n');
                end = RawEnd(line) + line.Break.Length;
                cursor++;
                if (kind <= 5 && CommonMarkHtml.EndsBlock(line.Text.ToString(), kind, context))
                    break;
            }
            next = cursor;
            html = new MarkdownHtmlBlockNode(text.ToString(), new SourceSpan(RawStart(Lines[index]), end - RawStart(Lines[index])));
            return true;
        }

        private MarkdownCodeMeta? ParseCodeMeta(string info)
        {
            context?.Scan((long)info.Length * 4);
            var title = TitleAttribute().Match(info) is { Success: true } titleMatch
                ? titleMatch.Groups[1].Value
                : null;
            var highlight = HighlightAttribute().Match(info) is { Success: true } highlightMatch
                ? highlightMatch.Groups[1].Value
                : null;
            var numbered = LineNumbersAttribute().IsMatch(info);
            var start = StartAttribute().Match(info) is { Success: true } startMatch
                && int.TryParse(startMatch.Groups[1].Value, out var parsed)
                ? parsed
                : 1;
            return title is null && highlight is null && !numbered && start == 1
                ? null
                : new MarkdownCodeMeta(title, highlight, numbered, start);
        }

#if NETSTANDARD2_0
        private static readonly Regex TitleAttributeRegex = new("(?:^|\\s)title=\"([^\"]*)\"");
        private Regex TitleAttribute() => TitleAttributeRegex;
#else
        [System.Text.RegularExpressions.GeneratedRegex("(?:^|\\s)title=\"([^\"]*)\"")]
        private static partial Regex TitleAttribute();
#endif

#if NETSTANDARD2_0
        private static readonly Regex HighlightAttributeRegex = new("\\{([\\d, -]+)\\}");
        private Regex HighlightAttribute() => HighlightAttributeRegex;
#else
        [System.Text.RegularExpressions.GeneratedRegex("\\{([\\d, -]+)\\}")]
        private static partial Regex HighlightAttribute();
#endif

#if NETSTANDARD2_0
        private static readonly Regex LineNumbersAttributeRegex = new("(?:^|\\s)showLineNumbers(?:\\s|$)");
        private Regex LineNumbersAttribute() => LineNumbersAttributeRegex;
#else
        [System.Text.RegularExpressions.GeneratedRegex("(?:^|\\s)showLineNumbers(?:\\s|$)")]
        private static partial Regex LineNumbersAttribute();
#endif

#if NETSTANDARD2_0
        private static readonly Regex StartAttributeRegex = new("(?:^|\\s)start=(\\d+)");
        private Regex StartAttribute() => StartAttributeRegex;
#else
        [System.Text.RegularExpressions.GeneratedRegex("(?:^|\\s)start=(\\d+)")]
        private static partial Regex StartAttribute();
#endif

        private bool IsClosingFence(TextSlice text, char fenceChar, int minRun)
        {
            context?.Scan(text.Length);
            var indent = CountIndent(text, 0, context);
            if (indent.Columns >= 4)
            {
                return false;
            }

            var run = 0;
            while (indent.Chars + run < text.Length && text[indent.Chars + run] == fenceChar)
            {
                context?.Scan(8);
                run++;
            }

            if (run < Math.Max(3, minRun))
            {
                return false;
            }

            return IsBlank(text[(indent.Chars + run)..], context);
        }

        private bool TryParseDirectiveFence(TextSlice text, out int run, out string name, out string title)
        {
            context?.Scan(text.Length);
            run = 0;
            name = string.Empty;
            title = string.Empty;
            var indent = CountIndent(text, 0, context);
            if (indent.Columns >= 4)
            {
                return false;
            }

            while (indent.Chars + run < text.Length && text[indent.Chars + run] == ':')
            {
                context?.Scan(8);
                run++;
            }

            if (run < 3)
            {
                return false;
            }

            var rest = text[(indent.Chars + run)..].ToString().Trim();
            if (rest.Length == 0)
            {
                return true;
            }

            var end = 0;
            while (end < rest.Length && (Characters.IsAsciiLetterOrDigit(rest[end]) || rest[end] is '-' or '_'))
            {
                context?.Scan(8);
                end++;
            }

            if (end == 0)
            {
                return false;
            }

            name = rest[..end];
            title = rest[end..].Trim();
            return true;
        }

        private bool TryParseDirective(int index, int to, int depth, out MarkdownBlock? block, out int next)
        {
            block = null;
            next = index;
            if (!TryParseDirectiveFence(Lines[index].Text, out var openRun, out var name, out var title))
            {
                return false;
            }

            using var content = new LineBuffer();
            var cursor = index + 1;
            while (cursor < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                ref readonly var line = ref Lines[cursor];
                context?.Scan(line.Text.Length);
                if (!IsBlank(line.Text, context)
                    && TryParseDirectiveFence(line.Text, out var closeRun, out var closeName, out var closeTitle)
                    && closeName.Length == 0 && closeTitle.Length == 0 && closeRun >= openRun)
                {
                    cursor++;
                    break;
                }

                content.Add(line);
                cursor++;
            }

            next = cursor;
            var start = Lines[index].Offset;
            var endLine = cursor - 1;
            while (endLine > index && IsBlank(Lines[endLine].Text, context))
            {
                context?.Scan(8);
                endLine--;
            }

            var end = RawEnd(Lines[endLine]);
            while (content.Count > 0 && IsBlank(content[^1].Text, context))
            {
                context?.Scan(8);
                content.RemoveLast();
            }

            var children = new Parser(content, cancellationToken, resolveInlines: Resolve, references: References, context: context).ParseRange(0, content.Count, depth + 1);
            var span = ContainerSpan(start, end, children);
            if (name.Length != 0 && Directives.IsAdmonitionName(name))
            {
                block = new MarkdownAdmonitionNode(
                    name,
                    title.Length == 0 ? Directives.DefaultTitle(name) : title,
                    children.AsReadOnly(),
                    span);
            }
            else
            {
                block = new MarkdownDirectiveNode(name, children.AsReadOnly(), span);
            }

            return true;
        }

        private bool TryParseMath(int index, int to, out MarkdownMathNode? math, out int next)
        {
            math = null;
            next = index;
            if (!IsMathFence(Lines[index].Text))
            {
                return false;
            }

            var content = new List<string>();
            var cursor = index + 1;
            while (cursor < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsBlank(Lines[cursor].Text, context) && IsMathFence(Lines[cursor].Text))
                {
                    var start = Lines[index].Offset;
                    var end = RawEnd(Lines[cursor]);
                    next = cursor + 1;
                    while (content.Count > 0 && content[^1].Length == 0)
                    {
                        context?.Scan(8);
                        content.RemoveAt(content.Count - 1);
                    }

                    math = new MarkdownMathNode(
                        string.Join("\n", content),
                        new SourceSpan(start, end - start));
                    return true;
                }

                content.Add(IsBlank(Lines[cursor].Text, context) ? string.Empty : Lines[cursor].Text.ToString());
                cursor++;
            }

            return false;
        }

        private bool IsMathBlockStart(int index, int to)
        {
            if (!IsMathFence(Lines[index].Text))
            {
                return false;
            }

            for (var cursor = index + 1; cursor < to; cursor++)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsBlank(Lines[cursor].Text, context) && IsMathFence(Lines[cursor].Text))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsDirectiveStart(TextSlice text) =>
            TryParseDirectiveFence(text, out _, out _, out _);

        private bool IsMathFence(TextSlice text)
        {
            context?.Scan(text.Length);
            var indent = CountIndent(text, 0, context);
            if (indent.Columns >= 4)
            {
                return false;
            }

            var rest = text[indent.Chars..];
            if (!rest.StartsWith("$$", StringComparison.Ordinal))
            {
                return false;
            }

            return string.IsNullOrWhiteSpace(rest[2..].ToString());
        }

        private bool TryParseAtx(in Line line, out MarkdownHeadingNode? heading)
        {
            heading = null;
            var text = line.Text;
            var indent = CountIndent(text, 0, context);
            if (indent.Columns >= 4)
            {
                return false;
            }

            var level = 0;
            while (indent.Chars + level < text.Length && text[indent.Chars + level] == '#' && level < 6)
            {
                context?.Scan(8);
                level++;
            }

            if (level == 0 || level > 6)
            {
                return false;
            }

            var rest = indent.Chars + level;
            if (rest < text.Length && text[rest] is not (' ' or '\t'))
            {
                return false;
            }

            var contentStart = rest;
            while (contentStart < text.Length && (text[contentStart] is ' ' or '\t'))
            {
                context?.Scan(8);
                contentStart++;
            }

            var content = contentStart < text.Length ? text[contentStart..].TrimEnd(' ', '\t') : string.Empty;
            content = StripClosingRun(content);
            heading = new MarkdownHeadingNode(level, [], SpanOf(line));
            if (!Resolve || !NeedsAllInlines && !context!.Wants(MarkdownAnalysisParts.Headings) && !NeedsInline(content))
                return true;
            var offset = line.RawOffset(contentStart);
            if (!context!.CaptureUnsupportedSyntax && content.Length > 0 && !InlineParser.HasMarkup(content))
            {
                context.Scan(8L * content.Length);
                var range = new SourceSpan(offset, content.Length);
                var projection = new MarkdownTextProjection(content, range, MarkdownSegmentKind.Linear);
                heading.LiteralSpan = range;
                if (context.Wants(MarkdownAnalysisParts.Headings))
                    heading.Projected = projection;
                if (NeedsAllInlines)
                    heading.Inlines = [new MarkdownTextNode(projection, range)];
            }
            else
                heading.RawContent = new RawText(content, LineMap.Contiguous(offset, content.Length));
            return true;
        }

        private TextSlice StripClosingRun(TextSlice content)
        {
            context?.Scan(content.Length);
            var end = content.Length;
            if (end == 0 || content[end - 1] != '#')
                return content;
            var run = 0;
            while (end - run - 1 >= 0 && content[end - run - 1] == '#')
            {
                context?.Scan(8);
                run++;
            }

            if (run > 0 && run == end)
                return string.Empty;
            if (run > 0 && end - run - 1 >= 0 && (content[end - run - 1] is ' ' or '\t'))
            {
                while (end - run - 1 >= 0 && (content[end - run - 1] is ' ' or '\t'))
                {
                    context?.Scan(8);
                    run++;
                }

                return content[..(end - run)];
            }

            return content[..end];
        }

        private bool TryParseThematic(in Line line) => IsThematic(line.Text);

        private bool IsThematic(TextSlice text)
        {
            context?.Scan(text.Length);
            var indent = CountIndent(text, 0, context);
            if (indent.Columns >= 4)
            {
                return false;
            }

            char? kind = null;
            var count = 0;
            for (var i = indent.Chars; i < text.Length; i++)
            {
                context?.Scan(8);
                var ch = text[i];
                if (ch is ' ' or '\t')
                {
                    continue;
                }

                if (ch is not ('*' or '-' or '_') || (kind is not null && kind != ch))
                {
                    return false;
                }

                kind = ch;
                count++;
            }

            return kind is not null && count >= 3;
        }

        private bool IsSetextUnderline(TextSlice text)
        {
            context?.Scan(text.Length);
            var indent = CountIndent(text, 0, context);
            if (indent.Columns >= 4)
            {
                return false;
            }

            var start = indent.Chars;
            var end = text.Length;
            while (end > start && (text[end - 1] is ' ' or '\t'))
            {
                context?.Scan(8);
                end--;
            }

            if (end == start)
            {
                return false;
            }

            var marker = text[start];
            if (marker != '=' && marker != '-')
            {
                return false;
            }

            for (var i = start + 1; i < end; i++)
            {
                context?.Scan(8);
                if (text[i] != marker)
                {
                    return false;
                }
            }

            return true;
        }

        private int TryParseQuoteStart(in Line line)
        {
            if (line.Lazy)
                return -1;
            var indent = CountIndent(line.Text, 0, context);
            if (indent.Columns >= 4)
            {
                return -1;
            }

            return line.Text.Length > indent.Chars && line.Text[indent.Chars] == '>' ? indent.Chars : -1;
        }

        private bool TryParseQuote(int index, int to, int depth, out MarkdownBlock? block, out int next)
        {
            block = null;
            next = index;
            if (TryParseQuoteStart(Lines[index]) < 0)
            {
                return false;
            }

            using var content = new LineBuffer();
            var cursor = index;
            IReadOnlyList<MarkdownBlock>? tailCache = null;
            while (cursor < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                ref readonly var line = ref Lines[cursor];
                context?.Scan(line.Text.Length);
                if (IsBlank(line.Text, context))
                {
                    break;
                }

                var marker = TryParseQuoteStart(line);
                if (marker >= 0)
                {
                    var stripped = line.Text[(marker + 1)..];
                    var padding = 0;
                    var removed = marker + 1;
                    var contentColumn = line.Column + marker + 1;
                    if (stripped.Length > 0 && stripped[0] == '\t')
                    {
                        padding = 4 - (contentColumn % 4) - 1;
                        stripped = new string(' ', padding) + stripped[1..];
                        removed++;
                        contentColumn++;
                    }
                    else if (stripped.Length > 0 && stripped[0] is ' ' or '\t')
                    {
                        stripped = stripped[1..];
                        removed++;
                        contentColumn++;
                    }

                    var quoteLine = new Line(stripped, line.RawOffset(removed), line.Break)
                    {
                        Padding = padding,
                        ExpandedPrefix = padding > 0 ? new SourceSpan(line.RawOffset(removed) - 1, 1) : null
                    };
                    content.Add(ExpandIndentLine(quoteLine, contentColumn));
                    tailCache = null;
                    cursor++;
                    continue;
                }

                tailCache ??= ParseStructure(content, depth + 1, cancellationToken, context);
                if ((content.Count > 0 && !IsBlank(content[^1].Text, context) && HasParagraphTail(tailCache))
                    && !TryParseFenced(cursor, to, out _, out _)
                    && !TryParseAtx(line, out _)
                    && (context?.Options.Has(MarkdownFeatures.Directives) != true || !IsDirectiveStart(line.Text))
                    && !IsThematic(line.Text)
                    && !(TryParseListStart(line, out var lazy) && CanInterruptParagraph(lazy))
                    && (context?.Options.Has(MarkdownFeatures.Math) != true || !IsMathBlockStart(cursor, to))
                    && (HtmlStartKind(line) is 0 or 7))
                {
                    content.Add(line with { Lazy = true });
                    cursor++;
                    continue;
                }

                break;
            }

            next = cursor;
            var start = Lines[index].Offset;
            var endLine = cursor - 1;
            while (endLine > index && IsBlank(Lines[endLine].Text, context))
            {
                context?.Scan(8);
                endLine--;
            }

            var end = RawEnd(Lines[endLine]);
            if (context?.Options.Has(MarkdownFeatures.GitHubAlerts) == true && content.Count > 0 &&
                TryParseAlertTag(content[0].Text, out var kind, out var title))
            {
                var children = new Parser(content, cancellationToken, resolveInlines: Resolve, references: References, context: context)
                    .ParseRange(1, content.Count, depth + 1);
                block = new MarkdownAdmonitionNode(kind, title, children.AsReadOnly(), ContainerSpan(start, end, children));
                return true;
            }

            var inner = new Parser(content, cancellationToken, resolveInlines: Resolve, references: References, context: context).ParseRange(0, content.Count, depth + 1);
            if (!Resolve || NeedsAllInlines || inner.Count > 0)
                block = new MarkdownQuoteNode(inner.AsReadOnly(), ContainerSpan(start, end, inner));
            return true;
        }

        private bool TryParseAlertTag(TextSlice text, out string kind, out string title)
        {
            context?.Scan(text.Length);
            kind = title = string.Empty;
            if (!text.Contains('!'))
                return false;
            var header = text.ToString().TrimStart();
            if (!header.StartsWith("[!", StringComparison.Ordinal))
                return false;
            var close = header.IndexOf(']');
            if (close < 3 || !Directives.TryParseAlertName(header[2..close], out kind))
                return false;

            var start = close + 1;
            if (start < header.Length && header[start] is '+' or '-')
                start++;
            if (start < header.Length && header[start] is not (' ' or '\t'))
                return false;

            var label = header[start..].Trim();
            title = label.Length == 0 ? Directives.DefaultTitle(kind) : InlineParser.DecodeEscapesAndEntities(label, context);
            return true;
        }

        internal readonly record struct ListMarker(bool Ordered, int Number, int IndentChars, int ContentChars, int ContentColumns)
        {
            internal char Delimiter { get; init; }
            internal bool HasContent { get; init; }
            internal int Padding { get; init; }
        }

        private static readonly ListMarker NoListMarker = new(false, 1, 0, 0, 0);

        private bool TryParseList(int index, int to, int depth, out MarkdownListNode? list, out int next)
        {
            list = null;
            next = index;
            if (!TryParseListStart(Lines[index], out var first))
            {
                return false;
            }
            var items = new List<MarkdownItemNode>(4);
            var ordered = first.Ordered;
            var startNumber = first.Number;
            var cursor = index;
            var loose = false;
            using var itemLines = new LineBuffer();
            while (cursor < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                var marker = first;
                if (cursor != index && (!TryParseListStart(Lines[cursor], out marker)
                    || marker.Ordered != ordered || marker.Delimiter != first.Delimiter || IsThematic(Lines[cursor].Text)))
                {
                    break;
                }

                itemLines.Clear();
                ref readonly var markerLine = ref Lines[cursor];
                var (taskState, afterMarker) = SplitTask(markerLine.Text, marker.ContentChars);
                var contentOffset = markerLine.RawOffset(markerLine.Text.Length - afterMarker.Length);
                if (marker.Padding != 0)
                    afterMarker = new string(' ', marker.Padding) + afterMarker;
                var initial = new Line(afterMarker, contentOffset, markerLine.Break)
                {
                    Padding = marker.Padding,
                    ExpandedPrefix = marker.Padding > 0 ? new SourceSpan(markerLine.RawOffset(marker.ContentChars) - 1, 1) : null
                };
                itemLines.Add(ExpandIndentLine(initial, markerLine.Column + marker.ContentColumns));
                cursor++;
                var pendingBlanks = 0;
                IReadOnlyList<MarkdownBlock>? itemTailCache = null;
                while (cursor < to)
                {
                    context?.Scan(8);
                    cancellationToken.ThrowIfCancellationRequested();
                    ref readonly var line = ref Lines[cursor];
                    context?.Scan(line.Text.Length);
                    if (IsBlank(line.Text, context))
                    {
                        itemTailCache = null;
                        pendingBlanks++;
                        cursor++;
                        continue;
                    }

                    if (pendingBlanks > 0 && itemLines.Count == 1 && IsBlank(itemLines[0].Text, context))
                        break;

                    var indent = CountIndent(line.Text, 0, context);
                    if (indent.Columns >= marker.ContentColumns)
                    {
                        if (pendingBlanks > 0)
                        {
                            for (var blank = cursor - pendingBlanks; blank < cursor; blank++)
                            {
                                context?.Scan(8);
                                itemLines.Add(new Line(string.Empty, Lines[blank].Offset, Lines[blank].Break));
                            }
                            pendingBlanks = 0;
                        }

                        itemLines.Add(StripLine(line, marker.ContentColumns));
                        itemTailCache = null;
                        cursor++;
                        continue;
                    }

                    if (TryParseListStart(line, out _))
                        break;

                    if (IsThematic(line.Text) || IsSetextUnderline(line.Text))
                    {
                        break;
                    }

                    if (pendingBlanks == 0
                        && !TryParseFenced(cursor, to, out _, out _)
                        && !TryParseAtx(line, out _)
                        && (context?.Options.Has(MarkdownFeatures.Directives) != true || !IsDirectiveStart(line.Text))
                        && TryParseQuoteStart(line) < 0
                        && (context?.Options.Has(MarkdownFeatures.Math) != true || !IsMathBlockStart(cursor, to))
                        && (HtmlStartKind(line) is 0 or 7)
                        && (HasParagraphTail(itemTailCache ??= ParseStructure(itemLines, depth + 1, cancellationToken, context))))
                    {
                        itemLines.Add(line with { Lazy = true });
                        cursor++;
                        continue;
                    }

                    break;
                }

                while (itemLines.Count > 0 && itemLines[^1].Text.Length == 0)
                {
                    context?.Scan(8);
                    itemLines.RemoveLast();
                }

                var children = new Parser(itemLines, cancellationToken, resolveInlines: Resolve, references: References, context: context).ParseRange(0, itemLines.Count, depth + 1);
                {
                    for (var lineIndex = 1; lineIndex < itemLines.Count; lineIndex++)
                    {
                        var source = itemLines[lineIndex];
                        context?.Scan(8);
                        if (!IsBlank(source.Text, context))
                            continue;
                        var contained = false;
                        foreach (var child in children)
                        {
                            context?.Scan(8);
                            if (source.Offset >= child.Span.Start && source.Offset < child.Span.End)
                            {
                                contained = true;
                                break;
                            }
                        }
                        if (!contained)
                        {
                            loose = true;
                            break;
                        }
                    }
                    if (pendingBlanks > 0 && cursor < to && TryParseListStart(Lines[cursor], out var sibling)
                        && sibling.Ordered == ordered && sibling.Delimiter == first.Delimiter && !IsThematic(Lines[cursor].Text))
                        loose = true;
                }

                var itemOffset = RawStart(markerLine);
                var itemEnd = itemLines.Count == 0
                    ? RawEnd(markerLine)
                    : RawEnd(itemLines[^1]);
                if (!Resolve || NeedsAllInlines || children.Count > 0)
                    items.Add(new MarkdownItemNode(children.AsReadOnly(), taskState, ContainerSpan(itemOffset, itemEnd, children)));
            }

            next = cursor;
            if (items.Count == 0)
                return cursor > index;

            var start = items[0].Span.Start;
            var last = items[^1];
            list = new MarkdownListNode(ordered, startNumber, items.AsReadOnly(), !loose, new SourceSpan(start, last.Span.End - start));
            return true;
        }

        private (bool? Checked, TextSlice Remainder) SplitTask(TextSlice text, int contentChars)
        {
            context?.Scan(text.Length);
            var rest = contentChars < text.Length ? text[contentChars..] : string.Empty;
            if (context?.Options.Has(MarkdownFeatures.TaskLists) != true)
                return (null, rest);
            if (rest.Length >= 3 && rest[0] == '[' && rest[2] == ']'
                && (rest.Length == 3 || rest[3] is ' ' or '\t'))
            {
                if (rest[1] == ' ')
                {
                    return (false, rest.Length == 3 ? string.Empty : rest[4..]);
                }

                if (rest[1] is 'x' or 'X')
                {
                    return (true, rest.Length == 3 ? string.Empty : rest[4..]);
                }
            }

            return (null, rest);
        }

        private bool TryParseListStart(in Line line, out ListMarker marker) =>
            TryParseListStart(line.Text, out marker, line.Column);

        private bool TryParseListStart(TextSlice text, out ListMarker marker) => TryParseListStart(text, out marker, 0);

        private bool TryParseListStart(TextSlice text, out ListMarker marker, int initialColumn)
        {
            context?.Scan(text.Length);
            marker = NoListMarker;
            var indent = CountIndent(text, 0, context);
            if (indent.Columns >= 4 || indent.Chars >= text.Length)
            {
                return false;
            }

            var pos = indent.Chars;
            var ch = text[pos];
            if (ch is '-' or '+' or '*')
            {
                var after = pos + 1;
                if (after < text.Length && text[after] is not (' ' or '\t'))
                {
                    return false;
                }

                var (chars, cols) = ContentAfterMarker(text, indent.Chars, indent.Columns, after, initialColumn);
                marker = new ListMarker(false, 1, indent.Chars, chars, cols)
                { Delimiter = ch, HasContent = !IsBlank(text[chars..], context), Padding = MarkerPadding(text, indent.Columns, after, cols, initialColumn) };
                return true;
            }

            if (ch is < '0' or > '9')
            {
                return false;
            }

            var digits = 0;
            var number = 0;
            while (pos + digits < text.Length && text[pos + digits] is >= '0' and <= '9' && digits < 9)
            {
                context?.Scan(8);
                number = (number * 10) + (text[pos + digits] - '0');
                digits++;
            }

            if (digits == 0 || digits > 9 || pos + digits >= text.Length)
            {
                return false;
            }

            var delimiter = text[pos + digits];
            if (delimiter is not ('.' or ')'))
            {
                return false;
            }

            var afterMarker = pos + digits + 1;
            if (afterMarker < text.Length && text[afterMarker] is not (' ' or '\t'))
            {
                return false;
            }

            var (contentChars, contentCols) = ContentAfterMarker(text, indent.Chars, indent.Columns, afterMarker, initialColumn);
            marker = new ListMarker(true, number, indent.Chars, contentChars, contentCols)
            { Delimiter = delimiter, HasContent = !IsBlank(text[contentChars..], context), Padding = MarkerPadding(text, indent.Columns, afterMarker, contentCols, initialColumn) };
            return true;
        }

        private (int Chars, int Cols) ContentAfterMarker(TextSlice text, int indentChars, int indentColumns, int after, int initialColumn = 0)
        {
            context?.Scan(text.Length);
            var markerColumns = indentColumns + (after - indentChars);
            {
                var cursor = after;
                var columns = initialColumn + markerColumns;
                while (cursor < text.Length && text[cursor] is ' ' or '\t')
                {
                    context?.Scan(8);
                    columns += text[cursor++] == '\t' ? 4 - columns % 4 : 1;
                }
                if (cursor == text.Length || columns - initialColumn - markerColumns > 4)
                    return (Math.Min(after + 1, text.Length), markerColumns + 1);
                return (cursor, columns - initialColumn);
            }
        }

        private int MarkerPadding(TextSlice text, int indentColumns, int after, int contentColumns, int initialColumn = 0)
        {
            if (after >= text.Length || text[after] != '\t')
                return 0;
            var markerColumns = initialColumn + indentColumns + after - CountIndent(text, 0, context).Chars;
            return Math.Max(0, markerColumns + 4 - markerColumns % 4 - initialColumn - contentColumns);
        }

        private bool CanInterruptParagraph(ListMarker marker) =>
            (marker.HasContent) && (!marker.Ordered || marker.Number == 1);

        private static bool HasParagraphTail(IReadOnlyList<MarkdownBlock> blocks)
        {
            while (blocks.Count != 0)
            {
                var last = blocks[^1];
                if (last is MarkdownParagraphNode)
                    return true;
                if (last is MarkdownQuoteNode quote)
                    blocks = quote.Children;
                else if (last is MarkdownListNode list && list.Items.Count != 0)
                    blocks = list.Items[^1].Children;
                else
                    return false;
            }
            return false;
        }

        private bool TryParseIndentedCode(int index, int to, out MarkdownCodeNode? code, out int next)
        {
            code = null;
            next = index;
            if (CountIndent(Lines[index].Text, 0, context).Columns < 4)
            {
                return false;
            }

            var content = new List<string>();
            var cursor = index;
            var lastNonBlank = -1;
            while (cursor < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                ref readonly var line = ref Lines[cursor];
                context?.Scan(line.Text.Length);
                if (IsBlank(line.Text, context))
                {
                    content.Add(CodeLineText(StripLine(line, Math.Min(4, CountIndent(line.Text, 0, context).Columns))));
                    cursor++;
                    continue;
                }

                if (CountIndent(line.Text, 0, context).Columns < 4)
                {
                    break;
                }

                content.Add(CodeLineText(StripLine(line, 4)));
                lastNonBlank = content.Count - 1;
                cursor++;
            }

            while (content.Count > lastNonBlank + 1)
            {
                context?.Scan(8);
                content.RemoveAt(content.Count - 1);
                cursor--;
            }

            if (content.Count == 0)
            {
                return false;
            }

            next = cursor;
            var start = RawStart(Lines[index]);
            var endLine = cursor - 1;
            var end = RawEnd(Lines[endLine]);
            code = new MarkdownCodeNode(string.Join("\n", content) + "\n", null, Fenced: false, new SourceSpan(start, end - start));
            return true;
        }

        private bool TryParseReference(int index, int to, out int next) =>
            TryParseCommonMarkReference(index, to, store: Resolve, out next);

        private Line ExpandIndentLine(Line line, int initialColumn)
        {
            var chars = 0;
            var columns = initialColumn;
            var hasTab = false;
            while (chars < line.Text.Length && line.Text[chars] is ' ' or '\t')
            {
                context?.Scan(8);
                if (line.Text[chars++] == '\t')
                {
                    hasTab = true;
                    columns += 4 - columns % 4;
                }
                else
                {
                    columns++;
                }
            }
            if (chars == 0)
                return line with { Column = initialColumn };
            var after = line.RawOffset(chars);
            var prefixStart = line.ExpandedPrefix?.Start ?? line.Offset;
            var padding = columns - initialColumn;
            var indentText = (line.IndentText ?? new string(' ', line.Padding)) + line.Text.Substring(line.Padding, chars - line.Padding);
            var expanded = hasTab ? new string(' ', padding) + line.Text[chars..] : line.Text;
            return new Line(expanded, after, line.Break)
            {
                Padding = padding,
                ExpandedPrefix = new SourceSpan(prefixStart, Math.Max(0, after - prefixStart)),
                Lazy = line.Lazy,
                Column = initialColumn,
                IndentText = indentText
            };
        }

        private Line StripLine(Line line, int columns)
        {
            var expanded = ExpandIndentLine(line, line.Column);
            var removed = Math.Min(columns, expanded.Padding);
            return expanded with
            {
                Text = expanded.Text[removed..],
                Padding = expanded.Padding - removed,
                Column = expanded.Column + removed,
                IndentText = StripIndentText(expanded.IndentText ?? string.Empty, expanded.Column, removed)
            };
        }

        private string StripIndentText(TextSlice text, int column, int removed)
        {
            var cursor = 0;
            while (cursor < text.Length && removed > 0)
            {
                context?.Scan(8);
                var width = text[cursor] == '\t' ? 4 - column % 4 : 1;
                cursor++;
                if (width > removed)
                    return new string(' ', width - removed) + text[cursor..];
                column += width;
                removed -= width;
            }
            return text[cursor..].ToString();
        }

        private static string CodeLineText(Line line) => line.IndentText is { } prefix
            ? prefix + line.Text[line.Padding..].ToString() : line.Text.ToString();

        private bool IsTableDelimiter(TextSlice text, LineBuffer acc)
        {
            context?.Scan(text.Length);
            if (acc.Count == 0 || !acc[^1].Text.Contains('|'))
            {
                return false;
            }

            var cells = SplitRow(text);
            if (cells is null || cells.Count == 0)
            {
                return false;
            }

            foreach (var cell in cells)
            {
                context?.Scan(8);
                var trimmed = cell.Text.Trim();
                if (trimmed.Length == 0)
                {
                    return false;
                }

                var core = trimmed.Trim(':');
                if (core.Length == 0 || core.Any(static ch => ch != '-'))
                {
                    return false;
                }
            }

            return SplitRow(acc[^1].Text)?.Count == cells.Count;
        }

        private readonly record struct TableCell(string Text, int RawStart, int[] EscapedPipes)
        {
            internal bool Synthetic { get; init; }
        }

        private List<TableCell>? SplitRow(TextSlice text)
        {
            context?.Scan(text.Length);
            var indent = CountIndent(text, 0, context);
            if (indent.Columns >= 4)
            {
                return null;
            }

            var content = text[indent.Chars..];
            if (!content.Contains('|'))
            {
                return null;
            }

            var cells = new List<TableCell>();
            System.Text.StringBuilder? escapedText = null;
            List<int>? escapedPipes = null;
            var index = 0;
            var cellStart = 0;
            var fragmentStart = 0;
            while (index < content.Length)
            {
                context?.Scan(8);
                var ch = content[index];
                if (ch == '\\' && index + 1 < content.Length && content[index + 1] == '|')
                {
                    escapedText ??= new();
                    escapedPipes ??= new();
                    escapedText.Append(content.Substring(fragmentStart, index - fragmentStart));
                    escapedPipes.Add(escapedText.Length);
                    escapedText.Append('|');
                    index += 2;
                    fragmentStart = index;
                }
                else if (ch == '|')
                {
                    AddCell();
                    index++;
                    cellStart = fragmentStart = index;
                }
                else
                {
                    index++;
                }
            }

            AddCell();

            void AddCell()
            {
                var rawStart = indent.Chars + cellStart;
                if (escapedPipes is not { Count: > 0 })
                {
                    cells.Add(new TableCell(content[cellStart..index].ToString(), rawStart, []));
                    return;
                }

                escapedText!.Append(content.Substring(fragmentStart, index - fragmentStart));
                cells.Add(new TableCell(escapedText.ToString(), rawStart, escapedPipes.ToArray()));
                escapedText.Clear();
                escapedPipes.Clear();
            }

            if (cells.Count > 0 && cells[0].Text.Trim().Length == 0)
            {
                cells.RemoveAt(0);
            }

            if (cells.Count > 0 && cells[^1].Text.Trim().Length == 0)
            {
                cells.RemoveAt(cells.Count - 1);
            }

            return cells;
        }

        private bool TryParseTable(Line header, int delimiterIndex, int to, out MarkdownTableNode? table, out int next)
        {
            table = null;
            next = delimiterIndex;
            if (Resolve && !NeedsAllInlines && !NeedsInline(header.Text))
            {
                var endRow = delimiterIndex + 1;
                while (endRow < to)
                {
                    var candidate = Lines[endRow].Text;
                    context!.Scan(candidate.Length);
                    if (!candidate.Contains('|') || CountIndent(candidate, 0, context).Columns >= 4)
                        break;
                    if (NeedsInline(candidate))
                        break;
                    endRow++;
                }
                if (endRow == to || !Lines[endRow].Text.Contains('|'))
                {
                    next = endRow;
                    return true;
                }
            }
            var delimiterCells = SplitRow(Lines[delimiterIndex].Text);
            if (delimiterCells is null)
            {
                return false;
            }

            var headerCells = SplitRow(header.Text);
            if (headerCells is null || headerCells.Count != delimiterCells.Count)
            {
                return false;
            }

            var align = delimiterCells.Select(static cell =>
            {
                var trimmed = cell.Text.Trim();
                var left = trimmed.StartsWith(':');
                var right = trimmed.EndsWith(':');
                return (left, right) switch
                {
                    (true, true) => "center",
                    (true, false) => "left",
                    (false, true) => "right",
                    _ => string.Empty,
                };
            }).ToArray();

            var rows = new List<IReadOnlyList<IReadOnlyList<MarkdownInline>>>
            {
                ParseRowCells(headerCells, header.Offset),
            };
            var cellSpans = new List<IReadOnlyList<SourceSpan?>>
            {
                RowCellSpans(headerCells, header.Offset),
            };
            var cursor = delimiterIndex + 1;
            while (cursor < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                ref readonly var line = ref Lines[cursor];
                context?.Scan(line.Text.Length);
                if (IsBlank(line.Text, context))
                {
                    break;
                }

                var cells = SplitRow(line.Text);
                if (cells is null || !line.Text.Contains('|'))
                {
                    break;
                }

                while (cells.Count < headerCells.Count)
                {
                    context?.Scan(8);
                    cells.Add(new TableCell(string.Empty, line.Text.Length, []) { Synthetic = true });
                }

                if (cells.Count > headerCells.Count)
                {
                    cells.RemoveRange(headerCells.Count, cells.Count - headerCells.Count);
                }

                rows.Add(ParseRowCells(cells, line.RawOffset(0)));
                cellSpans.Add(RowCellSpans(cells, line.RawOffset(0)));
                cursor++;
            }

            next = cursor;
            var start = header.Offset;
            var end = RawEnd(Lines[cursor - 1]);
            table = new MarkdownTableNode(Freeze.Owned(align), rows, new SourceSpan(start, end - start)) { CellSpans = cellSpans };
            return true;
        }

        private IReadOnlyList<SourceSpan?> RowCellSpans(List<TableCell> cells, int lineOffset)
        {
            var result = new SourceSpan?[cells.Count];
            for (var index = 0; index < cells.Count; index++)
            {
                context?.Scan();
                var cell = cells[index];
                if (cell.Synthetic)
                    continue;
                var start = 0;
                var end = cell.Text.Length;
                while (start < end && char.IsWhiteSpace(cell.Text[start]))
                {
                    context?.Scan();
                    start++;
                }
                while (end > start && char.IsWhiteSpace(cell.Text[end - 1]))
                {
                    context?.Scan();
                    end--;
                }
                var escaped = 0;
                foreach (var pipe in cell.EscapedPipes)
                {
                    context?.Scan();
                    if (pipe >= start && pipe < end)
                        escaped++;
                }
                result[index] = new SourceSpan(lineOffset + cell.RawStart + start, end - start + escaped);
            }
            return result;
        }

        private List<IReadOnlyList<MarkdownInline>> ParseRowCells(List<TableCell> cells, int lineOffset)
        {
            var result = new List<IReadOnlyList<MarkdownInline>>(cells.Count);
            foreach (var cell in cells)
            {
                context?.Scan(8);
                var trimmed = cell.Text.Trim();
                var trimStart = 0;
                while (trimStart < cell.Text.Length && char.IsWhiteSpace(cell.Text[trimStart]))
                {
                    context?.Scan(8);
                    trimStart++;
                }
                var offset = lineOffset + cell.RawStart + trimStart;
                if (cell.EscapedPipes.Length == 0)
                {
                    result.Add(Resolve ? [new RawText(trimmed, LineMap.Contiguous(offset, trimmed.Length))] : []);
                    continue;
                }
                var localStarts = new List<int> { 0 };
                var bodyStarts = new List<int> { offset };
                var escapedPipes = cell.EscapedPipes.Select(local => local - trimStart).ToArray();
                for (var escaped = 0; escaped < escapedPipes.Length; escaped++)
                {
                    context?.Scan(8);
                    var after = escapedPipes[escaped] + 1;
                    if (after < trimmed.Length)
                    {
                        localStarts.Add(after);
                        bodyStarts.Add(offset + after + escaped + 1);
                    }
                }
                var map = new LineMap(localStarts.ToArray(), bodyStarts.ToArray(), trimmed.Length,
                    offset + trimmed.Length + escapedPipes.Length)
                { EscapedPipes = escapedPipes };
                result.Add(Resolve ? [new RawText(trimmed, map)] : []);
            }

            return result;
        }
    }

    private readonly record struct Indent(int Chars, int Columns);

    private static Indent CountIndent(TextSlice text, int from, ParseContext? context = null)
    {
        var columns = 0;
        var index = from;
        while (index < text.Length && (text[index] is ' ' or '\t'))
        {
            context?.Scan(8);
            columns = text[index] == '\t' ? columns + (4 - (columns % 4)) : columns + 1;
            index++;
        }

        return new Indent(index - from, columns);
    }

    private static bool IsBlank(TextSlice text, ParseContext? context = null)
    {
        for (int i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            context?.Scan(8);
            if (ch is not (' ' or '\t'))
            {
                return false;
            }
        }

        return true;
    }

    private static SourceSpan ContainerSpan(int start, int end, List<MarkdownBlock> children)
    {
        if (children.Count != 0)
            end = Math.Max(end, children[^1].Span.End);
        return new SourceSpan(start, end - start);
    }

    private static int RawStart(in Line line) => line.ExpandedPrefix?.Start ?? line.Offset;
    private static int RawEnd(in Line line) => line.RawOffset(line.Text.Length);
    private static SourceSpan SpanOf(in Line line) => new(RawStart(line), RawEnd(line) - RawStart(line));
}
