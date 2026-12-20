using System;
using System.Collections.Generic;
using System.Text;

namespace Syntamark;

public sealed record MarkdownDirectiveAttribute(string Name, SourceSpan RawSpan, SourceSpan NameRawSpan,
    SourceSpan? ValueRawSpan, SourceSpan? OpeningQuoteRawSpan, SourceSpan? ClosingQuoteRawSpan,
    MarkdownTextProjection? Value);

public sealed class MarkdownDirectiveSyntax
{
    private MarkdownDirectiveSyntax(string name, SourceSpan nameRawSpan, SourceSpan openingMarkerRawSpan,
        SourceSpan headerRawSpan, SourceSpan contentRawSpan, SourceSpan? closingMarkerRawSpan,
        IReadOnlyList<MarkdownDirectiveAttribute> attributes, IReadOnlyList<MarkdownDiagnostic> diagnostics)
    {
        Name = name;
        NameRawSpan = nameRawSpan;
        OpeningMarkerRawSpan = openingMarkerRawSpan;
        HeaderRawSpan = headerRawSpan;
        ContentRawSpan = contentRawSpan;
        ClosingMarkerRawSpan = closingMarkerRawSpan;
        Attributes = Freeze.Owned(attributes);
        Diagnostics = Freeze.Owned(diagnostics);
    }

    public string SectionLocalKey { get; internal set; } = "preamble";
    public string Name { get; }
    public SourceSpan NameRawSpan { get; }
    public SourceSpan OpeningMarkerRawSpan { get; }
    public SourceSpan HeaderRawSpan { get; }
    public SourceSpan ContentRawSpan { get; }
    public SourceSpan? ClosingMarkerRawSpan { get; }
    public IReadOnlyList<MarkdownDirectiveAttribute> Attributes { get; }
    public IReadOnlyList<MarkdownDiagnostic> Diagnostics { get; }
    public bool IsComplete => ClosingMarkerRawSpan.HasValue && Diagnostics.Count == 0;

    internal static MarkdownDirectiveSyntax? Parse(TextSlice source, SourceSpan? envelope, string expectedName,
        ParseContext? context)
    {
        if (envelope is not { } raw)
            return null;
        var cursor = raw.Start;
        while (cursor < raw.End && source[cursor] is ' ' or '\t')
            cursor++;
        var opening = cursor;
        while (cursor < raw.End && source[cursor] == ':')
            cursor++;
        var run = cursor - opening;
        if (run < 3)
            return null;
        while (cursor < raw.End && source[cursor] is ' ' or '\t')
            cursor++;
        var nameStart = cursor;
        while (cursor < raw.End && NameCharacter(source[cursor]))
            cursor++;
        if (cursor - nameStart != expectedName.Length
            || !source.Slice(nameStart, expectedName.Length).StartsWith(expectedName, StringComparison.Ordinal))
            return null;
        var nameSpan = new SourceSpan(nameStart, cursor - nameStart);
        var headerEnd = cursor;
        while (headerEnd < raw.End && source[headerEnd] is not ('\r' or '\n'))
        {
            context?.Scan();
            headerEnd++;
        }
        var contentStart = headerEnd;
        if (contentStart < raw.End && source[contentStart] == '\r')
            contentStart++;
        if (contentStart < raw.End && source[contentStart] == '\n')
            contentStart++;
        var lastLine = raw.End;
        while (lastLine > contentStart && source[lastLine - 1] is not ('\r' or '\n'))
        {
            context?.Scan();
            lastLine--;
        }
        var close = lastLine;
        while (close < raw.End && source[close] is ' ' or '\t' or '>')
            close++;
        var closeStart = close;
        while (close < raw.End && source[close] == ':')
            close++;
        var closeEnd = close;
        while (close < raw.End && source[close] is ' ' or '\t')
            close++;
        SourceSpan? closing = lastLine >= contentStart && closeEnd - closeStart >= run && close == raw.End
            ? new SourceSpan(closeStart, closeEnd - closeStart) : null;
        var contentEnd = closing.HasValue ? lastLine : raw.End;
        var attributes = new List<MarkdownDirectiveAttribute>();
        var diagnostics = new List<MarkdownDiagnostic>();
        if (context?.Options.Has(MarkdownFeatures.Directives) == true)
        {
            if (expectedName.Length == 0)
                Diagnostic("LMD020", "A directive name is required.", nameSpan, "missingName");
            if (!closing.HasValue)
                Diagnostic("LMD024", "The directive has no closing fence.", new SourceSpan(opening, run), "unterminated");
            Attributes();
        }
        context?.Emit();
        return new MarkdownDirectiveSyntax(expectedName, nameSpan, new SourceSpan(opening, run),
            new SourceSpan(raw.Start, headerEnd - raw.Start),
            new SourceSpan(contentStart, Math.Max(0, contentEnd - contentStart)), closing, attributes, diagnostics);

        void Diagnostic(string id, string message, SourceSpan span, string reason)
        {
            context?.Emit();
            diagnostics.Add(new MarkdownDiagnostic(id, MarkdownDiagnosticSeverity.Warning, message, span, "directive", reason));
        }

        void Attributes()
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            while (cursor < headerEnd)
            {
                context?.Scan();
                while (cursor < headerEnd && source[cursor] is ' ' or '\t')
                    cursor++;
                if (cursor == headerEnd)
                    break;
                var start = cursor;
                while (cursor < headerEnd && AttributeCharacter(source[cursor]))
                    cursor++;
                if (cursor == start)
                {
                    Diagnostic("LMD020", "Expected an attribute name.", new SourceSpan(cursor++, 1), "attributeName");
                    continue;
                }
                var name = source.Substring(start, cursor - start);
                var attributeName = new SourceSpan(start, cursor - start);
                if (!names.Add(name))
                    Diagnostic("LMD023", "A directive attribute is duplicated.", attributeName, "duplicateAttribute");
                while (cursor < headerEnd && source[cursor] is ' ' or '\t')
                    cursor++;
                SourceSpan? valueSpan = null;
                SourceSpan? openingQuote = null;
                SourceSpan? closingQuote = null;
                MarkdownTextProjection? value = null;
                if (cursor < headerEnd && source[cursor] == '=')
                {
                    cursor++;
                    while (cursor < headerEnd && source[cursor] is ' ' or '\t')
                        cursor++;
                    if (cursor == headerEnd)
                        Diagnostic("LMD021", "A directive attribute value is required after '='.",
                            new SourceSpan(cursor, 0), "missingValue");
                    else
                    {
                        var quote = source[cursor] is '\'' or '"' ? source[cursor] : '\0';
                        if (quote != '\0')
                            openingQuote = new SourceSpan(cursor++, 1);
                        var valueStart = cursor;
                        while (cursor < headerEnd)
                        {
                            context?.Scan();
                            if (quote == '\0' ? source[cursor] is ' ' or '\t' : source[cursor] == quote)
                                break;
                            if (source[cursor] == '\\' && quote != '\0' && cursor + 1 < headerEnd
                                && (source[cursor + 1] == quote || source[cursor + 1] == '\\'))
                                cursor++;
                            cursor++;
                        }
                        valueSpan = new SourceSpan(valueStart, cursor - valueStart);
                        value = Decode(valueSpan.Value, quote);
                        if (quote != '\0')
                        {
                            if (cursor < headerEnd)
                                closingQuote = new SourceSpan(cursor++, 1);
                            else
                                Diagnostic("LMD022", "A directive attribute quote is not closed.",
                                    openingQuote!.Value, "unclosedQuote");
                        }
                    }
                }
                else
                    Diagnostic("LMD021", "A directive attribute requires '=' and a value.", attributeName, "missingValue");
                context?.Emit();
                attributes.Add(new MarkdownDirectiveAttribute(name, new SourceSpan(start, cursor - start),
                    attributeName, valueSpan, openingQuote, closingQuote, value));
            }
        }

        MarkdownTextProjection Decode(SourceSpan span, char quote)
        {
            var text = new StringBuilder();
            var pieces = new List<MarkdownSourceSegment>();
            var at = span.Start;
            while (at < span.End)
            {
                context?.Scan();
                var start = at;
                if (source[at] == '\\' && quote != '\0' && at + 1 < span.End
                    && (source[at + 1] == quote || source[at + 1] == '\\'))
                {
                    context?.Emit();
                    pieces.Add(new MarkdownSourceSegment(new SourceSpan(text.Length, 1), new SourceSpan(at, 2), MarkdownSegmentKind.Atomic));
                    text.Append(source[at + 1]);
                    at += 2;
                }
                else
                {
                    do
                    {
                        context?.Scan();
                        at++;
                    }
                    while (at < span.End && !(source[at] == '\\' && quote != '\0' && at + 1 < span.End
                        && (source[at + 1] == quote || source[at + 1] == '\\')));
                    context?.Emit();
                    pieces.Add(new MarkdownSourceSegment(new SourceSpan(text.Length, at - start),
                        new SourceSpan(start, at - start), MarkdownSegmentKind.Linear));
                    text.Append(source.Substring(start, at - start));
                }
            }
            return new MarkdownTextProjection(text.ToString(), pieces);
        }
    }

    private static bool NameCharacter(char ch) => Characters.IsAsciiLetterOrDigit(ch) || ch is '-' or '_';
    private static bool AttributeCharacter(char ch) => NameCharacter(ch) || ch is ':' or '.';
}
