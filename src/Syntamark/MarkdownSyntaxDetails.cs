using System;
using System.Collections.Generic;
using System.Threading;

namespace Syntamark;

public sealed record MarkdownTableCellSyntax(int Row, int Column, SourceSpan? Position, MarkdownTextProjection Content,
    IReadOnlyList<MarkdownInline> Inlines) : MarkdownSyntaxNode(Position ?? SourceSpan.Empty)
{
    public new MarkdownTextProjection Content { get; } = Content;
}

internal static class MarkdownSyntaxDetails
{
    internal static SourceSpan? RawContent(RawText? source)
    {
        if (source is null)
            return null;
        var from = source.Map.Global(0);
        var end = source.Map.GlobalEnd(source.Value.Length);
        return end - from == source.Value.Length ? new SourceSpan(from, end - from) : null;
    }

    internal static SourceSpan? LinkLabel(TextSlice source, SourceSpan? envelope, bool reference,
        ParseContext? context)
    {
        if (envelope is not { } span || span.End > source.Length)
            return null;
        var cursor = span.Start;
        if (cursor < span.End && source[cursor] == '!')
            cursor++;
        if (cursor >= span.End || source[cursor] != '[')
            return null;
        var first = Bracket(cursor);
        if (first is null)
            return null;
        if (!reference)
            return first;
        cursor = first.Value.End + 1;
        while (cursor < span.End && source[cursor] is ' ' or '\t')
            cursor++;
        if (cursor < span.End && source[cursor] == '[')
        {
            var second = Bracket(cursor);
            return second is { Length: > 0 } ? second : first;
        }
        return first;

        SourceSpan? Bracket(int opening)
        {
            var depth = 1;
            for (var at = opening + 1; at < span.End; at++)
            {
                context?.Scan();
                var ch = source[at];
                if (ch is '\r' or '\n')
                    return null;
                if (ch == '\\' && at + 1 < span.End)
                {
                    at++;
                    continue;
                }
                if (ch == '`')
                {
                    var openingRun = at;
                    while (at + 1 < span.End && source[at + 1] == '`')
                    {
                        context?.Scan();
                        at++;
                    }
                    var width = at - openingRun + 1;
                    for (var close = at + 1; close < span.End; close++)
                    {
                        context?.Scan();
                        if (source[close] != '`')
                            continue;
                        var end = close;
                        while (end < span.End && source[end] == '`')
                        {
                            context?.Scan();
                            end++;
                        }
                        if (end - close == width)
                        {
                            at = end - 1;
                            break;
                        }
                        close = end - 1;
                    }
                    continue;
                }
                if (ch == '[')
                    depth++;
                else if (ch == ']' && --depth == 0)
                    return new SourceSpan(opening + 1, at - opening - 1);
            }
            return null;
        }
    }
}
