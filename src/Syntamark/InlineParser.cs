using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using System.Text;

namespace Syntamark;

internal static class InlineParser
{
    private const string Markers = "\n\r\\`&<![]*_~$wh";
#if NETSTANDARD2_0
    private static int NextMarker(TextSlice value, int start) => value.IndexOfAny(Markers, start);
#else
    private static readonly System.Buffers.SearchValues<char> Triggers = System.Buffers.SearchValues.Create(Markers);
    private static int NextMarker(TextSlice value, int start)
    {
        if (!value.IsContiguous)
            return value.IndexOfAny(Markers, start);
        var relative = value.Span.Slice(start).IndexOfAny(Triggers);
        return relative < 0 ? -1 : relative + start;
    }
#endif
    internal static bool HasMarkup(TextSlice value) => NextMarker(value, 0) >= 0;

    private sealed class DelimiterFrame
    {
        public char Marker;
        public int Length;
        public bool CanOpen;
        public bool CanClose;
        public List<MarkdownInline> Children = [];
        public SourceSpan Span;
    }

    private sealed class BracketFrame
    {
        public bool Image;
        public bool Active = true;
        public List<MarkdownInline> Children = [];
        public SourceSpan Span;
    }

    internal static string DecodeEscapesAndEntities(string value, ParseContext? context)
    {
        context?.Scan(value.Length);
        StringBuilder? result = null;
        var start = 0;
        for (var i = 0; i < value.Length - 1; i++)
        {
#if !NETSTANDARD2_0
            var next = value.AsSpan(i).IndexOfAny('&', '\\');
            if (next < 0 || (i += next) == value.Length - 1)
                break;
#endif
            if (value[i] == '\\' && Characters.IsAsciiPunctuation(value[i + 1]))
            {
                (result ??= new(value.Length)).Append(value, start, i - start).Append(value[++i]);
            }
            else if (value[i] == '&')
            {
                var end = value.IndexOf(';', i + 1, Math.Min(33, value.Length - i - 1));
                if (end < 0 || CommonMarkEntities.TryDecode(value, i, end - i + 1) is not { } decoded)
                    continue;
                (result ??= new(value.Length)).Append(value, start, i - start).Append(decoded);
                i = end;
            }
            else
                continue;
            start = i + 1;
        }
        return result is null ? value : result.Append(value, start, value.Length - start).ToString();
    }

    public static List<MarkdownInline> Parse(
        TextSlice text,
        LineMap map,
        IReadOnlyDictionary<string, Reference> references,
        CancellationToken cancellationToken = default, ParseContext? context = null)
    {
        if (map is null)
            throw new ArgumentNullException(nameof(map));
        if (references is null)
            throw new ArgumentNullException(nameof(references));
        return new Scanner(text, map, references, cancellationToken, context).Scan();
    }

    private sealed class Scanner(
        TextSlice text,
        LineMap map,
        IReadOnlyDictionary<string, Reference> references,
        CancellationToken cancellationToken, ParseContext? context)
    {
        private readonly List<object> _stack = new(2) { new List<MarkdownInline>() };
        private int _position;
        private int _textStart = -1;
        private SourceSpan? _targetSpan;
        private int _referenceTailEnd;
        private MarkdownTextNode TextNode(TextSlice value, int local, int length, bool atomic = false) =>
            new(MarkdownSourceMapping.Local(value, map, local, length, atomic), Glob(new SourceSpan(local, length)));

        private MarkdownTextProjection? Project(string value, int local, int length, bool atomic = false) =>
            context is null ? null : MarkdownSourceMapping.Local(value, map, local, length, atomic);

        private SourceSpan Glob(SourceSpan local)
        {
            if (local.IsEmpty)
            {
                return new SourceSpan(map.Global(local.Start), 0);
            }

            var start = map.Global(local.Start);
            var end = map.GlobalEnd(local.End);
            return end <= start ? new SourceSpan(start, 0) : new SourceSpan(start, end - start);
        }

        private void CheckDepth(IReadOnlyList<MarkdownInline> nodes, int depth)
        {
            context?.Depth(depth);
            context?.Scan(8L * nodes.Count);
            for (var i = 0; i < nodes.Count; i++)
                if (nodes[i].NestedInlines is { } children)
                    CheckDepth(children, depth + 1);
        }

        private List<MarkdownInline> Current => ParentOf(_stack.Count);

        public List<MarkdownInline> Scan()
        {
            while (_position < text.Length)
            {
                context?.Scan(8);
                if ((_position & 127) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var ch = text[_position];
                switch (ch)
                {
                    case '\n':
                        ScanLineBreak();
                        break;
                    case '\r':
                        ScanLineBreak();
                        break;
                    case '\\':
                        ScanEscape();
                        break;
                    case '`':
                        ScanCodeSpan();
                        break;
                    case '&':
                        ScanEntity();
                        break;
                    case '<':
                        if (!ScanAutolink())
                        {
                            if (CommonMarkHtml.TryReadInline(text, _position, out var htmlLength, context))
                            {
                                FlushText();
                                Current.Add(new MarkdownHtmlInlineNode(text.Substring(_position, htmlLength), SpanAt(_position, htmlLength)));
                                _position += htmlLength;
                                break;
                            }
                            AppendTextChar();
                        }

                        break;
                    case '!':
                        if (Peek(1) == '[')
                        {
                            FlushText();
                            context?.Depth(_stack.Count);
                            _stack.Add(new BracketFrame { Image = true, Span = SpanLocal(_position, 2) });
                            _position += 2;
                        }
                        else
                        {
                            AppendTextChar();
                        }

                        break;
                    case '[':
                        if (ScanFootnote())
                            break;
                        FlushText();
                        context?.Depth(_stack.Count);
                        _stack.Add(new BracketFrame { Image = false, Span = SpanLocal(_position, 1) });
                        _position++;
                        break;
                    case ']':
                        ScanCloseBracket();
                        break;
                    case '*' or '_':
                        ScanDelimiterRun();
                        break;
                    case '~' when context?.Options.Has(MarkdownFeatures.Strikethrough) == true:
                        ScanDelimiterRun();
                        break;
                    case '$' when context?.Options.Has(MarkdownFeatures.Math) == true:
                        ScanMath();
                        break;
                    case 'w' when context?.Options.Has(MarkdownFeatures.Autolinks) == true && MatchAt("www.")
                        && IsExtendedAutolinkStart(_position):
                        ScanExtendedAutolink();
                        break;
                    case 'h' when context?.Options.Has(MarkdownFeatures.Autolinks) == true && (MatchAt("http://") || MatchAt("https://"))
                        && IsExtendedAutolinkStart(_position):
                        ScanExtendedAutolink();
                        break;
                    default:
                        AppendTextChar();
                        var next = NextMarker(text, _position);
                        if (next < 0)
                            next = text.Length;
                        context?.Scan(8L * (next - _position));
                        _position = next;
                        break;
                }
            }

            FlushText();
            {
                for (var i = _stack.Count - 1; i > 0; i--)
                {
                    context?.Scan(8);
                    if (_stack[i] is BracketFrame)
                    {
                        DissolveCommonMarkBracket(i, null);
                        i = _stack.Count;
                    }
                }
            }
            UnwindTo(0);
            CheckDepth((List<MarkdownInline>)_stack[0], 0);
            return (List<MarkdownInline>)_stack[0];
        }

        private void ScanLineBreak()
        {
            var breakLength = text[_position] == '\r' && Peek(1) == '\n' ? 2 : 1;
            var pendingStart = _textStart < 0 ? _position : _textStart;
            var spaces = 0;
            while (spaces < _position - pendingStart && text[_position - spaces - 1] == ' ')
            {
                context?.Scan(8);
                spaces++;
            }

            if (_textStart >= 0)
            {
                var contentEnd = _position - spaces;
                if (contentEnd > _textStart)
                {
                    Current.Add(TextNode(text[_textStart..contentEnd], _textStart, contentEnd - _textStart));
                }

                _textStart = -1;
            }

            if (spaces == _position - pendingStart && Current.Count == 0 && (_stack.Count == 1))
            {
                _position += breakLength;
                return;
            }

            var breakStart = spaces >= 2 ? _position - spaces : _position;
            var rawLength = _position + breakLength - breakStart;
            Current.Add(new MarkdownLineBreakNode(spaces >= 2, SpanAt(breakStart, rawLength))
            { Projection = Project("\n", breakStart, rawLength, atomic: rawLength != 1) });
            _position += breakLength;
        }

        private void AppendTextChar()
        {
            if (_textStart < 0)
            {
                _textStart = _position;
            }

            _position++;
        }

        private void FlushText()
        {
            if (_textStart < 0)
            {
                return;
            }

            Current.Add(TextNode(text[_textStart.._position], _textStart, _position - _textStart));
            _textStart = -1;
        }

        private char Peek(int ahead)
        {
            context?.Scan();
            var index = _position + ahead;
            return index < text.Length ? text[index] : '\0';
        }

        private bool MatchAt(string value) =>
            (context is null || ChargeMatch(value.Length)) &&
            _position + value.Length <= text.Length
            && text.Slice(_position, value.Length).StartsWith(value, StringComparison.Ordinal);

        private bool ChargeMatch(int length)
        {
            context!.Scan(length);
            return true;
        }

        private SourceSpan SpanAt(int local, int length) =>
            Glob(new SourceSpan(local, length));

        private bool ScanFootnote()
        {
            if (context?.Options.HasFootnotes != true || !MarkdownFootnotes.TryMarker(text, _position, context, out var label, out var end))
                return false;
            FlushText();
            var labelSpan = SpanAt(_position + 2, end - _position - 3);
            var span = SpanAt(_position, end - _position);
            var normalized = BlockParser.NormalizeLabel(DecodeEscapesAndEntities(label, context), context);
            context.Emit();
            var reference = context.Footnotes.Reference(label, normalized, labelSpan, span, context);
            Current.Add(reference);
            _position = end;
            return true;
        }

        private static SourceSpan SpanLocal(int local, int length) =>
            new(local, length);

        private void ScanEscape()
        {
            var next = Peek(1);
            if (next == '\n')
            {
                FlushText();
                Current.Add(new MarkdownLineBreakNode(true, SpanAt(_position, 2))
                { Projection = Project("\n", _position, 2, atomic: true) });
                _position += 2;
            }
            else if (next == '\r')
            {
                FlushText();
                var length = Peek(2) == '\n' ? 3 : 2;
                Current.Add(new MarkdownLineBreakNode(true, SpanAt(_position, length))
                { Projection = Project("\n", _position, length, atomic: true) });
                _position += length;
            }
            else if (next != '\0' && IsAsciiPunctuation(next))
            {
                FlushText();
                Current.Add(TextNode(next.ToString(), _position, 2, atomic: true));
                _position += 2;
            }
            else
            {
                AppendTextChar();
            }
        }

        private void ScanCodeSpan()
        {
            var run = CountRun('`');
            var closer = FindCodeCloser(_position + run, run);
            if (closer < 0)
            {
                for (var i = 0; i < run; i++)
                {
                    context?.Scan(8);
                    AppendTextChar();
                }

                return;
            }

            FlushText();
            var contentStart = _position + run;
            var contentLength = closer - contentStart;
            context?.Scan((long)contentLength * 3);
            string content;
            if (text.IndexOf('\r', contentStart, contentLength) < 0
                && text.IndexOf('\n', contentStart, contentLength) < 0)
            {
                var start = contentStart;
                var length = contentLength;
                if (length >= 2 && text[start] == ' ' && text[start + length - 1] == ' ')
                {
                    var firstContent = start;
                    while (firstContent < closer && char.IsWhiteSpace(text[firstContent]))
                        firstContent++;
                    if (firstContent < closer)
                    {
                        start++;
                        length -= 2;
                    }
                }
                content = text.Substring(start, length);
            }
            else
            {
                content = text.Substring(contentStart, contentLength)
                    .Replace("\r\n", "\n").Replace('\r', '\n').Replace('\n', ' ');
                if (content.Length >= 2 && content[0] == ' ' && content[^1] == ' ' && content.Trim().Length != 0)
                    content = content[1..^1];
            }

            Current.Add(new MarkdownCodeSpanNode(content, SpanAt(_position, (closer + run) - _position))
            { Projection = Project(content, contentStart, contentLength, atomic: true) });
            _position = closer + run;
        }

        private int CountRun(char ch)
        {
            var run = 0;
            while (_position + run < text.Length && text[_position + run] == ch)
            {
                context?.Scan(8);
                run++;
            }

            return run;
        }

        private int FindCodeCloser(int from, int run)
        {
            var cursor = from;
            while (cursor < text.Length)
            {
                context?.Scan(8);
                if (text[cursor] == '`')
                {
                    var length = 0;
                    while (cursor + length < text.Length && text[cursor + length] == '`')
                    {
                        context?.Scan(8);
                        length++;
                    }

                    if (length == run)
                    {
                        return cursor;
                    }

                    cursor += length;
                }
                else
                {
                    cursor++;
                }
            }

            return -1;
        }

        private void ScanEntity()
        {
            var end = _position + 1;
            if (end < text.Length && text[end] == '#')
            {
                end++;
                var hex = end < text.Length && (text[end] == 'x' || text[end] == 'X');
                if (hex)
                {
                    end++;
                }

                var digits = 0;
                while (end < text.Length && (hex ? IsHexDigit(text[end]) : text[end] is >= '0' and <= '9')
                    && digits < ((hex ? 6 : 7)))
                {
                    context?.Scan(8);
                    end++;
                    digits++;
                }

                if (digits == 0 || end >= text.Length || text[end] != ';')
                {
                    AppendTextChar();
                    return;
                }

                EmitDecodedEntity(end + 1);
                return;
            }

            var nameEnd = end;
            while (nameEnd < text.Length && (Characters.IsAsciiLetterOrDigit(text[nameEnd])) && nameEnd - _position < 33)
            {
                context?.Scan(8);
                nameEnd++;
            }

            if (nameEnd >= text.Length || text[nameEnd] != ';' || nameEnd == _position + 1)
            {
                AppendTextChar();
                return;
            }

            EmitDecodedEntity(nameEnd + 1);
        }

        private void EmitDecodedEntity(int end)
        {
            var length = end - _position;
            var decoded = CommonMarkEntities.TryDecode(text, _position, length);
            FlushText();
            context?.Scan(length);
            Current.Add(TextNode(decoded ?? text[_position..end], _position, length,
                atomic: decoded is not null));
            _position = end;
        }

        private static bool IsHexDigit(char ch) =>
            (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F');

        private bool ScanAutolink()
        {
            context?.Scan((long)(text.Length - _position - 1) * 6);
            var close = text.IndexOf('>', _position + 1);
            if (close < 0)
            {
                return false;
            }

            var inner = text[(_position + 1)..close].ToString();
            if (inner.Length == 0 || inner.Contains('<') || inner.Contains(' ') || inner.Contains('\n') || inner.Contains('\r'))
            {
                return false;
            }

            if (inner.Any(ch => ch <= ' ' || ch == '\u007F'))
                return false;

            string? href = null;
            if (IsSchemeLink(inner))
            {
                href = inner;
            }
            else if (IsCommonMarkEmail(inner))
            {
                href = "mailto:" + inner;
            }

            if (href is null)
            {
                return false;
            }

            FlushText();
            Current.Add(new MarkdownAutolinkNode(href, inner, SpanAt(_position, (close + 1) - _position))
            { Projection = Project(inner, _position + 1, inner.Length) });
            DeactivateBrackets();
            _position = close + 1;
            return true;
        }

        private bool IsSchemeLink(string inner)
        {
            var colon = inner.IndexOf(':');
            if (colon < 2 || colon > 32)
            {
                return false;
            }

            if (!Characters.IsAsciiLetter(inner[0]))
            {
                return false;
            }

            for (var i = 1; i < colon; i++)
            {
                context?.Scan(8);
                if (!(Characters.IsAsciiLetterOrDigit(inner[i]) || inner[i] is '+' or '.' or '-'))
                {
                    return false;
                }
            }

            return true;
        }

        private bool IsCommonMarkEmail(string inner)
        {
            var at = inner.IndexOf('@');
            if (at <= 0 || at == inner.Length - 1)
                return false;
            for (var i = 0; i < at; i++)
            {
                context?.Scan(8);
                if (!Characters.IsAsciiLetterOrDigit(inner[i]) && !".!#$%&'*+/=?^_`{|}~-".Contains(inner[i]))
                    return false;
            }
            var partStart = at + 1;
            for (var i = partStart; i <= inner.Length; i++)
            {
                context?.Scan(8);
                if (i < inner.Length && inner[i] != '.')
                {
                    if (!Characters.IsAsciiLetterOrDigit(inner[i]) && inner[i] != '-')
                        return false;
                    continue;
                }
                var length = i - partStart;
                if (length is < 1 or > 63 || !Characters.IsAsciiLetterOrDigit(inner[partStart])
                    || !Characters.IsAsciiLetterOrDigit(inner[i - 1]))
                    return false;
                partStart = i + 1;
            }
            return true;
        }

        private bool IsExtendedAutolinkStart(int local)
        {
            if (local == 0)
            {
                return true;
            }

            var prev = text[local - 1];
            return prev is ' ' or '\t' or '\n' or '(';
        }

        private void ScanExtendedAutolink()
        {
            var end = _position;
            while (end < text.Length && text[end] is not (' ' or '\t' or '\n' or '\r' or '<'))
            {
                context?.Scan(8);
                end++;
            }

            var candidate = text[_position..end].ToString();
            candidate = TrimAutolinkEnd(candidate);
            if (candidate.Length == 0)
            {
                AppendTextChar();
                return;
            }

            FlushText();
            var href = candidate.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                ? "http://" + candidate
                : candidate;
            Current.Add(new MarkdownAutolinkNode(href, candidate, SpanAt(_position, candidate.Length))
            { Projection = Project(candidate, _position, candidate.Length) });
            _position += candidate.Length;
        }

        private string TrimAutolinkEnd(string candidate)
        {
            context?.Scan(candidate.Length);
            var end = candidate.Length;
            while (end > 0 && candidate[end - 1] is '?' or '!' or '.' or ',' or ':' or ';' or '*' or '_' or '~')
            {
                context?.Scan(8);
                end--;
            }

            var open = 0;
            for (var index = 0; index < end; index++)
            {
                context?.Scan(8);
                var ch = candidate[index];
                if (ch == '(')
                {
                    open++;
                }
                else if (ch == ')')
                {
                    open--;
                }
            }

            while (end > 0 && candidate[end - 1] == ')' && open < 0)
            {
                context?.Scan(8);
                end--;
                open++;
            }

            return candidate[..end];
        }

        private void ScanCloseBracket()
        {
            var opener = -1;
            for (var i = _stack.Count - 1; i >= 1; i--)
            {
                context?.Scan(8);
                if (_stack[i] is BracketFrame)
                {
                    opener = i;
                    break;
                }
            }
            if (opener < 0)
            {
                AppendTextChar();
                return;
            }

            FlushText();
            var frame = (BracketFrame)_stack[opener];
            if (!frame.Active)
            {
                DissolveCommonMarkBracket(opener, null);
                Current.Add(TextNode("]", _position, 1));
                _position++;
                return;
            }

            if (TryParseInlineTarget(out var url, out var title, out var end))
            {
                FlattenAbove(opener);
                var parent = ParentOf(opener);
                _stack.RemoveAt(opener);
                parent.Add(new MarkdownLinkNode(frame.Children.AsReadOnly(), url!, title, frame.Image, SpanAt(frame.Span.Start, end - frame.Span.Start))
                { LinkSyntax = new MarkdownLinkSyntax(MarkdownLinkKind.Inline, null, _targetSpan) });
                if (!frame.Image)
                    DeactivateBrackets();
                _position = end;
                return;
            }

            var label = text.Substring(frame.Span.End, _position - frame.Span.End);
            string? reference = label;
            var referenceValidated = false;
            var after = _position + 1;
            if (after < text.Length && text[after] == '[')
            {
                var labelEnd = FindLabelEnd(after);
                if (labelEnd >= 0)
                {
                    var name = text.Substring(after + 1, labelEnd - after - 1);
                    if (name.Length == 0 || IsReferenceLabel(name))
                    {
                        reference = name.Length == 0 ? label : name;
                        referenceValidated = name.Length != 0;
                        after = labelEnd + 1;
                    }
                }
            }
            if (!referenceValidated && !IsReferenceLabel(reference))
                reference = null;

            if (reference is not null
                && references.TryGetValue(BlockParser.NormalizeLabel(reference, context), out var definition))
            {
                FlattenAbove(opener);
                var parent = ParentOf(opener);
                _stack.RemoveAt(opener);
                parent.Add(new MarkdownLinkNode(frame.Children.AsReadOnly(), definition.Url, definition.Title, frame.Image,
                    SpanAt(frame.Span.Start, after - frame.Span.Start))
                { LinkSyntax = new MarkdownLinkSyntax(MarkdownLinkKind.ReferenceUse, reference, null) });
                if (!frame.Image)
                    DeactivateBrackets();
                _position = after;
                return;
            }

            MarkdownLink? unresolved = null;
            if (reference is not null && frame.Span.Start >= _referenceTailEnd)
            {
                var labelNodes = new List<MarkdownInline>(frame.Children);
                for (var i = opener + 1; i < _stack.Count; i++)
                {
                    context?.Scan(8);
                    var delimiter = (DelimiterFrame)_stack[i];
                    labelNodes.Add(TextNode(new string(delimiter.Marker, delimiter.Length), delimiter.Span.Start,
                        delimiter.Length));
                    labelNodes.AddRange(delimiter.Children);
                }
                var projection = MarkdownInlineFacts.Text(labelNodes, cancellationToken);
                if (after > _position + 1)
                    _referenceTailEnd = after;
                context!.Emit(1 + projection.SourceSegments.Count);
                var span = SpanAt(frame.Span.Start, after - frame.Span.Start);
                unresolved = new MarkdownLink(MarkdownLinkKind.ReferenceUse, MarkdownLinkResolution.UnresolvedReference, frame.Image,
                    new SourceSpan(span.Start, span.Length), projection, null, null, null, reference);
            }
            DissolveCommonMarkBracket(opener, unresolved);
            Current.Add(TextNode("]", _position, 1));
            _position++;
        }

        private void DissolveCommonMarkBracket(int opener, MarkdownLink? unresolved)
        {
            var bracket = (BracketFrame)_stack[opener];
            var pending = _stack.GetRange(opener + 1, _stack.Count - opener - 1);
            _stack.RemoveRange(opener, _stack.Count - opener);
            Current.Add(TextNode(bracket.Image ? "![" : "[", bracket.Span.Start, bracket.Image ? 2 : 1) with
            { UnresolvedReference = unresolved });
            Current.AddRange(bracket.Children);
            foreach (DelimiterFrame delimiter in pending)
            {
                context?.Scan(8);
                var length = delimiter.CanClose
                    ? MatchCloser(delimiter.Marker, delimiter.Length, delimiter.CanOpen, delimiter.Span.Start)
                    : delimiter.Length;
                if (length > 0 && (delimiter.CanOpen || delimiter.CanClose && CanDeferCloser(delimiter.Marker)))
                {
                    context?.Depth(_stack.Count);
                    _stack.Add(new DelimiterFrame
                    {
                        Marker = delimiter.Marker,
                        Length = length,
                        CanOpen = delimiter.CanOpen,
                        CanClose = delimiter.CanClose,
                        Span = SpanLocal(delimiter.Span.Start + delimiter.Length - length, length),
                    });
                }
                else if (length > 0)
                {
                    var start = delimiter.Span.Start + delimiter.Length - length;
                    Current.Add(TextNode(new string(delimiter.Marker, length), start, length));
                }
                Current.AddRange(delimiter.Children);
            }
        }

        private bool CanDeferCloser(char marker)
        {
            var bracket = false;
            for (var i = _stack.Count - 1; i > 0; i--)
            {
                context?.Scan(8);
                if (_stack[i] is BracketFrame)
                    bracket = true;
                else if (bracket && _stack[i] is DelimiterFrame delimiter && delimiter.CanOpen && delimiter.Marker == marker)
                    return true;
            }
            return false;
        }

        private void DeactivateBrackets()
        {
            foreach (var entry in _stack)
            {
                context?.Scan(8);
                if (entry is BracketFrame { Image: false } bracket)
                {
                    bracket.Active = false;
                }
            }
        }

        private void FlattenAbove(int index)
        {
            while (_stack.Count - 1 > index)
            {
                context?.Scan(8);
                var top = _stack[^1];
                _stack.RemoveAt(_stack.Count - 1);
                var parent = Current;
                if (top is DelimiterFrame delimiter)
                {
                    parent.Add(TextNode(new string(delimiter.Marker, delimiter.Length), delimiter.Span.Start, delimiter.Length));
                    parent.AddRange(delimiter.Children);
                }
                else if (top is BracketFrame bracket)
                {
                    bracket.Active = false;
                    parent.Add(TextNode(bracket.Image ? "![" : "[", bracket.Span.Start, bracket.Image ? 2 : 1));
                    parent.AddRange(bracket.Children);
                }
            }
        }

        private void UnwindTo(int index)
        {
            while (_stack.Count - 1 > index)
            {
                context?.Scan(8);
                var top = _stack[^1];
                _stack.RemoveAt(_stack.Count - 1);
                var parent = Current;
                if (top is DelimiterFrame delimiter)
                {
                    parent.Add(TextNode(new string(delimiter.Marker, delimiter.Length), delimiter.Span.Start, delimiter.Length));
                    parent.AddRange(delimiter.Children);
                }
                else if (top is BracketFrame bracket)
                {
                    parent.Add(TextNode(bracket.Image ? "![" : "[", bracket.Span.Start, bracket.Image ? 2 : 1));
                    parent.AddRange(bracket.Children);
                }
            }
        }

        private int FindLabelEnd(int open)
        {
            var depth = 0;
            for (var i = open; i < text.Length; i++)
            {
                context?.Scan(8);
                if (text[i] == '\\')
                {
                    i++;
                }
                else if (text[i] == '[')
                {
                    if (i != open)
                        return -1;
                    depth++;
                }
                else if (text[i] == ']')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        private bool IsReferenceLabel(string label) => Characters.IsCommonMarkReferenceLabel(label, context);

        private bool TryParseInlineTarget(out string? url, out string? title, out int end)
        {
            url = null;
            title = null;
            _targetSpan = null;
            end = _position + 1;
            if (end >= text.Length || text[end] != '(')
            {
                return false;
            }

            var cursor = end + 1;
            while (cursor < text.Length && text[cursor] is ' ' or '\t' or '\n' or '\r')
            {
                context?.Scan(8);
                cursor++;
            }

            if (cursor < text.Length && text[cursor] == ')')
            {
                url = string.Empty;
                _targetSpan = SpanAt(cursor, 0);
                end = cursor + 1;
                return true;
            }

            string parsed;
            if (cursor < text.Length && text[cursor] == '<')
            {
                var close = cursor + 1;
                while (close < text.Length && text[close] != '>')
                {
                    context?.Scan(8);
                    if (text[close] is '\n' or '\r' || text[close] == '<')
                    {
                        return false;
                    }

                    if (text[close] == '\\' && close + 1 < text.Length && IsAsciiPunctuation(text[close + 1]))
                        close++;

                    close++;
                }

                if (close >= text.Length)
                {
                    return false;
                }

                parsed = text[(cursor + 1)..close].ToString();
                _targetSpan = SpanAt(cursor + 1, close - cursor - 1);
                cursor = close + 1;
            }
            else
            {
                var start = cursor;
                var depth = 0;
                while (cursor < text.Length && text[cursor] is not (' ' or '\t' or '\n' or '\r')
                    && (text[cursor] > '\u0020' && text[cursor] != '\u007F'))
                {
                    context?.Scan(8);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (text[cursor] == '(')
                    {
                        depth++;
                    }
                    else if (text[cursor] == ')')
                    {
                        if (depth == 0)
                            break;
                        depth--;
                    }
                    else if (text[cursor] == '\\' && cursor + 1 < text.Length
                        && (IsAsciiPunctuation(text[cursor + 1])))
                    {
                        cursor++;
                    }

                    cursor++;
                }

                parsed = text[start..cursor].ToString();
                _targetSpan = SpanAt(start, cursor - start);
                if (parsed.Length == 0 || depth != 0)
                {
                    return false;
                }
            }

            url = DecodeEscapesAndEntities(parsed, context);
            var afterSpaces = cursor;
            while (afterSpaces < text.Length && text[afterSpaces] is ' ' or '\t' or '\n' or '\r')
            {
                context?.Scan(8);
                afterSpaces++;
            }

            if (afterSpaces < text.Length && text[afterSpaces] == ')')
            {
                end = afterSpaces + 1;
                return true;
            }

            if (afterSpaces == cursor || !TryParseInlineTitle(text, afterSpaces, out title, out var titleEnd))
            {
                return false;
            }

            cursor = titleEnd;
            while (cursor < text.Length && text[cursor] is ' ' or '\t' or '\n' or '\r')
            {
                context?.Scan(8);
                cursor++;
            }

            if (cursor >= text.Length || text[cursor] != ')')
            {
                return false;
            }

            end = cursor + 1;
            return true;
        }

        private bool TryParseInlineTitle(TextSlice full, int pos, out string? title, out int end)
        {
            context?.Scan(full.Length);
            title = null;
            end = pos;
            if (pos >= full.Length)
            {
                return false;
            }

            var closer = full[pos] switch
            {
                '"' => '"',
                '\'' => '\'',
                '(' => ')',
                _ => '\0',
            };
            if (closer == '\0')
            {
                return false;
            }

            var cursor = pos + 1;
            while (cursor < full.Length && full[cursor] != closer)
            {
                context?.Scan(8);
                if (full[cursor] == '\\' && cursor + 1 < full.Length)
                {
                    cursor++;
                }
                else if (closer == ')' && full[cursor] == '(')
                    return false;

                cursor++;
            }

            if (cursor >= full.Length)
            {
                return false;
            }

            title = DecodeEscapesAndEntities(full[(pos + 1)..cursor].ToString(), context);
            end = cursor + 1;
            return true;
        }

        private void ScanMath()
        {
            var run = 0;
            while (_position + run < text.Length && text[_position + run] == '$')
            {
                context?.Scan(8);
                run++;
            }

            var length = run >= 2 ? 2 : 1;
            if (IsAsciiLetterOrDigit(Before(_position)) || IsBlankChar(After(_position + length)) || IsAsciiDigit(After(_position + length)))
            {
                AppendTextChar();
                return;
            }

            var contentStart = _position + length;
            var cursor = contentStart;
            while (cursor < text.Length)
            {
                context?.Scan(8);
                if ((cursor & 127) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                if (text[cursor] != '$')
                {
                    cursor++;
                    continue;
                }

                var closeRun = 0;
                while (cursor + closeRun < text.Length && text[cursor + closeRun] == '$')
                {
                    context?.Scan(8);
                    closeRun++;
                }

                if (closeRun >= length
                    && !IsBlankChar(text[cursor - 1])
                    && !IsDollarBlockedAfter(cursor + length, length)
                    && (length == 1 || !ContainsDollarRun(text, contentStart, cursor)))
                {
                    FlushText();
                    Current.Add(new MarkdownMathInlineNode(
                        text[contentStart..cursor].ToString(),
                        SpanAt(_position, (cursor + length) - _position))
                    { Projection = Project(text[contentStart..cursor].ToString(), contentStart, cursor - contentStart) });
                    _position = cursor + length;
                    return;
                }

                cursor += Math.Max(1, closeRun);
            }

            AppendTextChar();
        }

        private bool IsDollarBlockedAfter(int after, int length)
        {
            if (after >= text.Length)
            {
                return false;
            }

            var ch = text[after];
            return ch == '$'
                || (ch >= '0' && ch <= '9')
                || (length == 2 && IsAsciiLetterOrDigit(ch));
        }

        private bool ContainsDollarRun(TextSlice source, int from, int to)
        {
            for (var i = from; i + 1 < to; i++)
            {
                context?.Scan(8);
                if (source[i] == '$' && source[i + 1] == '$')
                {
                    return true;
                }
            }

            return false;
        }

        private char Before(int position) => position == 0 ? '\n' : text[position - 1];

        private char After(int position) => position >= text.Length ? '\n' : text[position];

        private static bool IsAsciiLetterOrDigit(char ch) =>
            (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9');

        private static bool IsAsciiDigit(char ch) => ch >= '0' && ch <= '9';

        private void ScanDelimiterRun()
        {
            var marker = text[_position];
            if (marker == '~')
            {
                var tildeRun = 0;
                while (_position + tildeRun < text.Length && text[_position + tildeRun] == '~')
                {
                    context?.Scan(8);
                    tildeRun++;
                }

                if (tildeRun < 2)
                {
                    AppendTextChar();
                    return;
                }
            }

            var length = 0;
            while (_position + length < text.Length && text[_position + length] == marker)
            {
                context?.Scan(8);
                length++;
            }

            var before = _position == 0 ? '\n' : text[_position - 1];
            var after = _position + length >= text.Length ? '\n' : text[_position + length];
            var (canOpen, canClose) = CommonMarkFlanking(marker, _position, _position + length);
            var runStart = _position;
            if (_textStart >= 0)
            {
                if (runStart > _textStart)
                {
                    Current.Add(TextNode(text[_textStart..runStart], _textStart, runStart - _textStart));
                }

                _textStart = -1;
            }

            _position += length;

            if (canClose)
            {
                length = MatchCloser(marker, length, canOpen, runStart);
            }

            if (length > 0 && (canOpen || canClose && CanDeferCloser(marker)))
            {
                FlushText();
                context?.Depth(_stack.Count);
                _stack.Add(new DelimiterFrame
                {
                    Marker = marker,
                    Length = length,
                    CanOpen = canOpen,
                    CanClose = canClose,
                    Span = SpanLocal(_position - length, length),
                });
            }
            else if (length > 0)
            {
                FlushText();
                var remainingStart = _position - length;
                Current.Add(TextNode(new string(marker, length), remainingStart, length));
            }
        }

        private int MatchCloser(char marker, int length, bool canOpen, int runStart)
        {
            var closerLength = length;
            while (length > 0)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                var opener = -1;
                for (var i = _stack.Count - 1; i >= 1; i--)
                {
                    context?.Scan(8);
                    if (_stack[i] is BracketFrame)
                    {
                        break;
                    }

                    if (_stack[i] is DelimiterFrame candidate
                        && candidate.Marker == marker
                        && (candidate.CanOpen)
                        && candidate.Length > 0)
                    {
                        if (marker != '~' && (canOpen || candidate.CanClose)
                            && (candidate.Length + length) % 3 == 0
                            && (candidate.Length % 3 != 0 || length % 3 != 0))
                        {
                            continue;
                        }

                        opener = i;
                        break;
                    }
                }

                if (opener < 0)
                {
                    break;
                }

                var frame = (DelimiterFrame)_stack[opener];
                int use;
                if (marker == '~')
                {
                    if (frame.Length < 2 || length < 2)
                    {
                        break;
                    }

                    use = 2;
                }
                else
                {
                    use = frame.Length >= 2 && length >= 2 ? 2 : 1;
                }

                FlattenAbove(opener);
                FlushText();
                var match = (DelimiterFrame)_stack[opener];
                var parent = ParentOf(opener);
                var children = match.Children;
                _stack.RemoveAt(opener);
                var nodeStart = match.Span.Start + match.Length - use;
                var nodeEnd = runStart + closerLength - length + use;
                MarkdownInline node = marker == '~'
                    ? new MarkdownStrikeNode(children.AsReadOnly(), SpanAt(nodeStart, nodeEnd - nodeStart))
                    : new MarkdownEmphasisNode(use, children.AsReadOnly(), SpanAt(nodeStart, nodeEnd - nodeStart));
                parent.Add(node);
                frame.Length -= use;
                length -= use;
                if (frame.Length > 0)
                {
                    parent.RemoveAt(parent.Count - 1);
                    frame.Children = [node];
                    _stack.Insert(opener, frame);
                }
            }

            return length;
        }

        private List<MarkdownInline> ParentOf(int index)
        {
            var entry = _stack[index - 1];
            if (entry is List<MarkdownInline> list)
            {
                return list;
            }

            if (entry is DelimiterFrame delimiter)
            {
                return delimiter.Children;
            }

            return ((BracketFrame)entry).Children;
        }

        private (bool CanOpen, bool CanClose) CommonMarkFlanking(char marker, int start, int end)
        {
            var beforeWs = start == 0 || Characters.IsCommonMarkWhitespace(text[start - 1]);
            var afterWs = end == text.Length || Characters.IsCommonMarkWhitespace(text[end]);
            var beforePunct = start != 0 && Characters.IsCommonMarkPunctuation(text,
                start > 1 && char.IsLowSurrogate(text[start - 1]) && char.IsHighSurrogate(text[start - 2]) ? start - 2 : start - 1);
            var afterPunct = end != text.Length && Characters.IsCommonMarkPunctuation(text, end);
            var leftFlanking = !afterWs && (!afterPunct || beforeWs || beforePunct);
            var rightFlanking = !beforeWs && (!beforePunct || afterWs || afterPunct);
            return marker == '_'
                ? (leftFlanking && (!rightFlanking || beforePunct), rightFlanking && (!leftFlanking || afterPunct))
                : (leftFlanking, rightFlanking);
        }

        private static bool IsBlankChar(char ch) => ch is ' ' or '\t' or '\n' or '\r' or '\0';

        private static bool IsAsciiPunctuation(char ch) =>
            (ch >= '!' && ch <= '/') || (ch >= ':' && ch <= '@')
            || (ch >= '[' && ch <= '`') || (ch >= '{' && ch <= '~');

    }
}
