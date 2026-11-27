using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Syntamark.Compilation;

using System.Text.RegularExpressions;

/// <summary>Link reference definition collected during block parsing.</summary>
/// <param name="Url">Resolved destination.</param>
/// <param name="Title">Title, or null when absent.</param>
internal sealed record LithoReference(string Url, string? Title);

/// <summary>
/// Block parser for the Litho Markdown subset (CommonMark 0.31.2 core blocks +
/// GFM 0.29 tables and task lists). Legacy raw HTML flows into paragraphs;
/// the opt-in CommonMark profile recognizes the seven HTML block kinds.
/// Tabs count toward indentation in 4-column stops; content tabs are preserved.
/// </summary>
internal static partial class LithoBlockParser
{
    /// <summary>A source line with its body-relative offset and line break.</summary>
    internal readonly record struct Line(string Text, int Offset, string Break)
    {
        internal bool Lazy { get; init; }
        internal int ParagraphIndentColumns { get; init; }
        // Spaces left by consuming only part of an indentation tab. Offset points
        // after that raw tab; stripped paragraph prefixes must not advance it twice.
        internal int Padding { get; init; }
        internal SourceSpan? ExpandedPrefix { get; init; }
        // Visual column of Text[0] in the original line, including removed container prefixes.
        internal int Column { get; init; }
        // Unconsumed indentation with whole raw tabs preserved; partially consumed tabs become spaces.
        internal string? IndentText { get; init; }
    }

    /// <summary>Splits text into lines, tracking body-relative offsets.</summary>
    public static List<Line> SplitLines(string text, MdParseContext? context = null)
    {
        if (text is null)
            throw new ArgumentNullException(nameof(text));
        var lines = new List<Line>();
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            context?.Scan(8);
            if (text[index] == '\r')
            {
                if (index + 1 < text.Length && text[index + 1] == '\n')
                {
                    lines.Add(new Line(text[start..index], start, "\r\n"));
                    index++;
                }
                else
                {
                    lines.Add(new Line(text[start..index], start, "\r"));
                }

                start = index + 1;
            }
            else if (text[index] == '\n')
            {
                lines.Add(new Line(text[start..index], start, "\n"));
                start = index + 1;
            }
        }

        lines.Add(new Line(text[start..], start, string.Empty));
        return lines;
    }

    /// <summary>Parses blocks and collects reference definitions.</summary>
    public static (IReadOnlyList<LithoBlock> Blocks, IReadOnlyDictionary<string, LithoReference> References) ParseBlocks(
        string body,
        CancellationToken cancellationToken = default)
    {
        if (body is null)
            throw new ArgumentNullException(nameof(body));
        // NUL bytes become the replacement character, per CommonMark.
        var normalized = body.Replace('\0', '\uFFFD');
        var parser = new Parser(SplitLines(normalized), cancellationToken);
        var raw = parser.ParseRange(0, parser.Lines.Count, 0);
        return (ResolveInlines(raw, parser.References, cancellationToken), parser.References);
    }

    internal static (IReadOnlyList<LithoBlock> Blocks, IReadOnlyDictionary<string, LithoReference> References) ParseFactsBlocks(
        string body, MdParseContext context)
    {
        context.Scan(body.Length); // NUL replacement checks every input unit.
        var parser = new Parser(SplitLines(body.Replace('\0', '\uFFFD'), context), context.CancellationToken, context: context);
        var raw = parser.ParseRange(0, parser.Lines.Count, 0);
        return (ResolveInlines(raw, parser.References, context.CancellationToken, context), parser.References);
    }

    /// <summary>Parses block structure without inline content (for tail checks).</summary>
    internal static IReadOnlyList<LithoBlock> ParseStructure(
        List<Line> lines,
        int depth,
        CancellationToken cancellationToken, MdParseContext? context = null)
    {
        var parser = new Parser(lines, cancellationToken, resolveInlines: false, context: context);
        return parser.ParseRange(0, lines.Count, depth);
    }

    private static List<LithoBlock> ResolveInlines(
        List<LithoBlock> blocks,
        Dictionary<string, LithoReference> references,
        CancellationToken cancellationToken, MdParseContext? context = null)
    {
        var resolved = new List<LithoBlock>(blocks.Count);
        foreach (var block in blocks)
        {
            var scanBefore = context?.ScanUnits ?? 0;
            var outputBefore = context?.OutputItems ?? 0;
            if (context?.ParagraphReuse?.TryResolve(block, context, out var reused) == true)
            {
                resolved.Add(reused!);
                continue;
            }
            context?.Scan(8);
            cancellationToken.ThrowIfCancellationRequested();
            var result = ResolveBlock(block, references, cancellationToken, context);
            resolved.Add(result);
            context?.ParagraphReuse?.CaptureResolved(block, result, context, scanBefore, outputBefore);
        }

        return resolved;
    }

    private static LithoBlock ResolveBlock(
        LithoBlock block,
        Dictionary<string, LithoReference> references,
        CancellationToken cancellationToken, MdParseContext? context = null) => block switch
        {
            LithoParagraph paragraph => paragraph with
            {
                Inlines = ResolveRaw(paragraph.Inlines, references, cancellationToken, context),
                RawContent = context is null ? null : paragraph.Inlines.OfType<LithoRawText>().FirstOrDefault(),
            },
            LithoHeading heading => heading with
            {
                Inlines = ResolveRaw(heading.Inlines, references, cancellationToken, context),
                RawContent = context is null ? null : heading.Inlines.OfType<LithoRawText>().FirstOrDefault(),
            },
            LithoQuote quote => quote with
            {
                Children = ResolveInlines([.. quote.Children], references, cancellationToken, context),
            },
            LithoAdmonition admonition => admonition with
            {
                Children = ResolveInlines([.. admonition.Children], references, cancellationToken, context),
            },
            LithoDirective directive => directive with
            {
                Children = ResolveInlines([.. directive.Children], references, cancellationToken, context),
            },
            LithoFootnoteDefinition footnote => footnote with
            {
                Children = ResolveInlines([.. footnote.Children], references, cancellationToken, context),
            },
            LithoList list => list with
            {
                Items = list.Items.Select(item => item with
                {
                    Children = ResolveInlines([.. item.Children], references, cancellationToken, context),
                }).ToArray(),
            },
            LithoTable table => table with
            {
                Rows = table.Rows.Select(row => (IReadOnlyList<IReadOnlyList<LithoInline>>)row
                    .Select(cell => (IReadOnlyList<LithoInline>)ResolveRaw(cell, references, cancellationToken, context))
                    .ToArray()).ToArray(),
            },
            _ => block,
        };

    private static List<LithoInline> ResolveRaw(
        IReadOnlyList<LithoInline> inlines,
        Dictionary<string, LithoReference> references,
        CancellationToken cancellationToken, MdParseContext? context = null)
    {
        var resolved = new List<LithoInline>(inlines.Count);
        foreach (var inline in inlines)
        {
            context?.Scan(8);
            if (inline is LithoRawText raw)
            {
                resolved.AddRange(LithoInlineParser.Parse(
                    raw.Text, raw.Map, references, cancellationToken, context));
            }
            else
            {
                resolved.Add(inline);
            }
        }

        return resolved;
    }

    /// <summary>Normalizes a reference label (trim, collapse whitespace, case-fold).</summary>
    internal static string NormalizeLabel(string label, MdParseContext? context = null)
    {
        if (context?.Options.IsCommonMark == true)
            return LithoCharacters.NormalizeReferenceLabel(label, context);
        context?.Scan(label.Length);
        var collapsed = WhitespaceRun().Replace(label.Trim(), " ");
        return collapsed.ToUpperInvariant();
    }

    private sealed partial class Parser(List<LithoBlockParser.Line> lines, CancellationToken cancellationToken,
        bool resolveInlines = true, Dictionary<string, LithoReference>? references = null, MdParseContext? context = null)
    {
        public List<Line> Lines { get; } = lines;

        private bool Resolve => resolveInlines;

        private bool CommonMark => context?.Options.IsCommonMark == true;

        public Dictionary<string, LithoReference> References { get; } =
            references ?? new(StringComparer.OrdinalIgnoreCase);

        public List<LithoBlock> ParseRange(int from, int to, int depth)
        {
            context?.Depth(depth);
            var blocks = new List<LithoBlock>();
            var index = from;
            while (index < to)
            {
                var scanBefore = context?.ScanUnits ?? 0;
                var outputBefore = context?.OutputItems ?? 0;
                var lineBefore = index;
                var blockBefore = blocks.Count;
                if (depth == 0 && context?.ParagraphReuse?.TryParse(Lines[index].Offset, context,
                    out var reused, out var lineCount) == true)
                {
                    blocks.Add(reused!);
                    index += lineCount;
                    continue;
                }
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                var line = Lines[index];
                context?.Scan(line.Text.Length);
                if (IsBlank(line.Text, context))
                {
                    index++;
                    continue;
                }

                if (depth > LithoParserLimits.MaxNestingDepth)
                {
                    if (context is not null)
                        throw new MdResourceLimit("depth");
                    blocks.AddRange(ParseParagraph(index, to, out index));
                    continue;
                }

                if (CommonMark && line.Lazy)
                {
                    blocks.AddRange(ParseParagraph(index, to, out index));
                }
                else if (TryParseFenced(index, to, out var fenced, out var next))
                {
                    blocks.Add(fenced!);
                    index = next;
                }
                else if (!CommonMark && TryParseDirective(index, to, depth, out var directive, out next))
                {
                    blocks.Add(directive!);
                    index = next;
                }
                else if (!CommonMark && TryParseMath(index, to, out var math, out next))
                {
                    blocks.Add(math!);
                    index = next;
                }
                else if (TryParseAtx(line, out var heading))
                {
                    blocks.Add(heading!);
                    index++;
                }
                else if (TryParseThematic(line))
                {
                    blocks.Add(new LithoBreak(SpanOf(line)));
                    index++;
                }
                else if (CommonMark && TryParseHtml(index, to, out var html, out next))
                {
                    blocks.Add(html!);
                    index = next;
                }
                else if (TryParseQuote(index, to, depth, out var quote, out next))
                {
                    blocks.Add(quote!);
                    index = next;
                }
                else if (TryParseList(index, to, depth, out var list, out next))
                {
                    blocks.Add(list!);
                    index = next;
                }
                else if (TryParseIndentedCode(index, to, out var code, out next))
                {
                    blocks.Add(code!);
                    index = next;
                }
                else if (TryParseFootnote(index, to, depth, out var footnote, out next))
                {
                    blocks.Add(footnote!);
                    index = next;
                }
                else if (TryParseReference(index, to, out next))
                {
                    index = next;
                }
                else
                {
                    blocks.AddRange(ParseParagraph(index, to, out index));
                }
                if (depth == 0 && blocks.Count == blockBefore + 1)
                    context?.ParagraphReuse?.CaptureRaw(blocks[blockBefore], index - lineBefore, context,
                        scanBefore, outputBefore);
            }

            return blocks;
        }

        private List<LithoBlock> ParseParagraph(int from, int to, out int next)
        {
            // Paragraph lines lose leading whitespace (CommonMark); trailing
            // whitespace is handled by the inline parser except on the final
            // line, where no hard break is possible and it is stripped here.
            var acc = new List<Line> { StripLeading(Lines[from]) };
            var index = from + 1;
            var closingKind = 0; // 0 none, 1 setext-h1, 2 setext-h2, 3 table
            while (index < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                var line = Lines[index];
                context?.Scan(line.Text.Length);
                if (IsBlank(line.Text, context))
                {
                    break;
                }

                if ((!CommonMark || !line.Lazy) && IsSetextUnderline(line.Text))
                {
                    closingKind = line.Text.Trim().StartsWith('=') ? 1 : 2;
                    index++;
                    break;
                }

                if (!CommonMark && IsTableDelimiter(line.Text, acc))
                {
                    closingKind = 3;
                    break;
                }

                if ((!CommonMark || !line.Lazy) && (TryParseFenced(index, to, out _, out _)
                    || TryParseAtx(line, out _)
                    || TryParseQuoteStart(line) >= 0
                    || (!CommonMark && IsDirectiveStart(line.Text))
                    || IsThematicInterrupting(line.Text)
                    || (TryParseListStart(line, out var marker) && CanInterruptParagraph(marker))
                    || (!CommonMark && IsReferenceStart(index, to))
                    || (context?.Options.HasFootnotes == true && IsFootnoteStart(line))
                    || (!CommonMark && IsMathBlockStart(index, to))
                    || (CommonMark && HtmlStartKind(line) is > 0 and < 7)))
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
                var end = Lines[index - 1].Offset + Lines[index - 1].Text.Length;
                return
                [
                    new LithoHeading(
                        closingKind,
                        InlineContent(acc),
                        new SourceSpan(start, end - start)),
                ];
            }

            if (closingKind == 3)
            {
                var result = new List<LithoBlock>();
                var header = acc[^1];
                if (acc.Count > 1)
                {
                    var init = acc.GetRange(0, acc.Count - 1);
                    var endInit = init[^1].Offset + init[^1].Text.Length;
                    result.Add(new LithoParagraph(
                        InlineContent(init),
                        new SourceSpan(init[0].Offset, endInit - init[0].Offset)));
                }

                if (TryParseTable([header], index, to, out var table, out var afterTable))
                {
                    result.Add(table!);
                    next = afterTable;
                    return result;
                }

                // Delimiter vanished (whitespace-only header edge): fall through as paragraph.
            }

            var paraStart = acc[0].Offset;
            var paraEnd = acc[^1].Offset + acc[^1].Text.Length;
            return
            [
                new LithoParagraph(
                    InlineContent(acc),
                    new SourceSpan(paraStart, paraEnd - paraStart)),
            ];
        }

        private List<LithoInline> InlineContent(List<Line> acc)
        {
            if (!Resolve)
            {
                return [];
            }

            var joined = JoinLines(acc);
            return [new LithoRawText(joined.Text, joined.Map)];
        }

        private Line StripLeading(Line line)
        {
            var stripped = line.Text.TrimStart(' ', '\t');
            return stripped.Length == line.Text.Length
                ? line
                : new Line(stripped, line.Offset + (line.Text.Length - stripped.Length) - line.Padding, line.Break)
                {
                    Lazy = line.Lazy,
                    ParagraphIndentColumns = context?.CaptureUnsupportedSyntax == true ? CountIndent(line.Text, 0, context).Columns : 0,
                };
        }

        private (string Text, LithoLineMap Map) JoinLines(List<Line> acc)
        {
            // The final line cannot end in a hard break (no following line),
            // so trailing spaces/tabs are stripped per CommonMark.
            var last = acc[^1];
            if (acc.Count == 1)
            {
                var lastText = last.Text.TrimEnd(' ', '\t');
                return (lastText, new LithoLineMap([0], [last.Offset], lastText.Length, last.Offset + lastText.Length)
                {
                    ParagraphIndentColumns = context?.CaptureUnsupportedSyntax == true ? [last.ParagraphIndentColumns] : null,
                });
            }
            var lastLength = last.Text.Length;
            while (lastLength > 0 && last.Text[lastLength - 1] is ' ' or '\t')
                lastLength--;

            var builder = new System.Text.StringBuilder();
            var localStarts = new List<int>(acc.Count);
            var bodyStarts = new List<int>(acc.Count);
            for (var i = 0; i < acc.Count; i++)
            {
                context?.Scan(8);
                localStarts.Add(builder.Length);
                bodyStarts.Add(acc[i].Offset);
                var source = acc[i].Text;
                builder.Append(source, 0, i + 1 < acc.Count ? source.Length : lastLength);
                if (i + 1 < acc.Count)
                {
                    builder.Append(acc[i].Break);
                }
            }

            var text = builder.ToString();
            return (text, new LithoLineMap([.. localStarts], [.. bodyStarts], text.Length, last.Offset + lastLength)
            {
                ParagraphIndentColumns = context?.CaptureUnsupportedSyntax == true ? acc.Select(line => line.ParagraphIndentColumns).ToArray() : null,
            });
        }

        private bool TryParseFenced(int index, int to, out LithoCode? code, out int next)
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

            var info = CommonMark ? line[(indent.Chars + run)..].Trim(' ', '\t') : line[(indent.Chars + run)..].Trim();
            if (fenceChar == '`' && info.Contains('`'))
            {
                return false;
            }

            var infoWord = info.Length == 0 ? null : info.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)[0];
            if (CommonMark && infoWord is not null)
                infoWord = LithoInlineParser.DecodeEscapesAndEntities(infoWord, context);
            var meta = CommonMark ? null : ParseCodeMeta(info);
            var content = new List<string>();
            var contentLines = new List<Line>();
            SourceSpan? closing = null;
            var cursor = index + 1;
            while (cursor < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                var candidate = Lines[cursor].Text;
                context?.Scan(candidate.Length);
                if (CommonMark && cursor + 1 == to && candidate.Length == 0 && Lines[cursor].Break.Length == 0)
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
                    closing = new SourceSpan(Lines[cursor].Offset + closeIndent.Chars - Lines[cursor].Padding, closeRun);
                    cursor++;
                    break;
                }

                var stripped = StripColumns(candidate, Math.Min(indent.Columns, CountIndent(candidate, 0, context).Columns), context);
                var contentLine = CommonMark ? StripLine(Lines[cursor], Math.Min(indent.Columns, CountIndent(candidate, 0, context).Columns))
                    : new Line(stripped.Text, Lines[cursor].Offset + stripped.Chars, Lines[cursor].Break);
                content.Add(CommonMark ? CodeLineText(contentLine) : contentLine.Text);
                contentLines.Add(contentLine);
                cursor++;
            }

            next = cursor;
            var start = RawStart(Lines[index]);
            var lastLine = cursor - 1;
            var end = RawEnd(Lines[lastLine]);
            var text = content.Count == 0 ? string.Empty : string.Join("\n", content) + "\n";
            code = new LithoCode(text, infoWord, Fenced: true, new SourceSpan(start, end - start), meta);
            if (context is not null)
            {
                var markerEnd = indent.Chars + run;
                var infoStart = markerEnd;
                while (infoStart < line.Length && (CommonMark ? line[infoStart] is ' ' or '\t' : char.IsWhiteSpace(line[infoStart])))
                {
                    context?.Scan(8);
                    infoStart++;
                }
                var openingOffset = Lines[index].Offset - Lines[index].Padding;
                var contentStart = RawEnd(Lines[index]) + Lines[index].Break.Length;
                var contentEnd = closing.HasValue ? RawStart(Lines[cursor - 1]) : end;
                var pieces = new List<MdTextProjection>();
                foreach (var source in contentLines)
                {
                    context?.Scan(8);
                    if (source.Padding > 0 && source.ExpandedPrefix is { } expandedPrefix)
                    {
                        var prefix = source.IndentText ?? source.Text[..source.Padding];
                        pieces.Add(new MdTextProjection(prefix, new[] { new MdSourceSegment(
                            new MdRawRange(0, prefix.Length), new MdRawRange(expandedPrefix.Start, expandedPrefix.Length), MdSegmentKind.Atomic) }));
                    }
                    var remaining = source.Text[source.Padding..];
                    if (remaining.Length != 0)
                        pieces.Add(MdSourceMapping.Local(remaining, remaining,
                        LithoLineMap.Contiguous(source.Offset, remaining.Length), 0, remaining.Length));
                    if (source.Break.Length != 0)
                        pieces.Add(new MdTextProjection("\n", new[] { new MdSourceSegment(new MdRawRange(0, 1),
                            new MdRawRange(RawEnd(source), source.Break.Length),
                            source.Break == "\n" ? MdSegmentKind.Linear : MdSegmentKind.Atomic) }));
                }
                code = code with
                {
                    FenceSyntax = new MdFenceSyntax(new SourceSpan(openingOffset + indent.Chars, run),
                    info.Length == 0 ? null : new SourceSpan(openingOffset + infoStart, info.Length),
                    new SourceSpan(contentStart, Math.Max(0, contentEnd - contentStart)), closing,
                    info.Length == 0 ? null : CommonMark ? LithoInlineParser.DecodeEscapesAndEntities(info, context) : info, MdSourceMapping.Join(pieces))
                };
            }
            return true;
        }

        private int HtmlStartKind(Line line)
        {
            var indent = CountIndent(line.Text, 0, context);
            return indent.Columns < 4 ? CommonMarkHtml.BlockKind(line.Text, indent.Chars, context) : 0;
        }

        private bool TryParseHtml(int index, int to, out LithoHtmlBlock? html, out int next)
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
                var line = Lines[cursor];
                if (kind >= 6 && IsBlank(line.Text, context))
                    break;
                text.Append(CodeLineText(line));
                if (line.Break.Length != 0)
                    text.Append('\n');
                end = RawEnd(line) + line.Break.Length;
                cursor++;
                if (kind <= 5 && CommonMarkHtml.EndsBlock(line.Text, kind, context))
                    break;
            }
            next = cursor;
            html = new LithoHtmlBlock(text.ToString(), new SourceSpan(RawStart(Lines[index]), end - RawStart(Lines[index])));
            return true;
        }

        /// <summary>
        /// Parses fence metadata with the MDX worker's expressions (title, highlight
        /// lines, line numbers, start). Returns null when only a language is present.
        /// </summary>
        private LithoCodeMeta? ParseCodeMeta(string info)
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
                : new LithoCodeMeta(title, highlight, numbered, start);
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

        private bool IsClosingFence(string text, char fenceChar, int minRun)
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

            return CommonMark ? IsBlank(text[(indent.Chars + run)..], context) : string.IsNullOrWhiteSpace(text[(indent.Chars + run)..]);
        }

        private bool TryParseDirectiveFence(string text, out int run, out string name, out string title)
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

            var rest = text[(indent.Chars + run)..].Trim();
            if (rest.Length == 0)
            {
                return true;
            }

            var end = 0;
            while (end < rest.Length && (LithoCharacters.IsAsciiLetterOrDigit(rest[end]) || rest[end] is '-' or '_'))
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

        private bool TryParseDirective(int index, int to, int depth, out LithoBlock? block, out int next)
        {
            block = null;
            next = index;
            if (!TryParseDirectiveFence(Lines[index].Text, out var openRun, out var name, out var title))
            {
                return false;
            }

            var content = new List<Line>();
            var cursor = index + 1;
            while (cursor < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                var line = Lines[cursor];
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

            // Unclosed directives auto-close at the parent end (Markdig parity).
            next = cursor;
            var start = Lines[index].Offset;
            var endLine = cursor - 1;
            while (endLine > index && IsBlank(Lines[endLine].Text, context))
            {
                context?.Scan(8);
                endLine--;
            }

            var end = Lines[endLine].Offset + Lines[endLine].Text.Length;
            var span = new SourceSpan(start, end - start);
            while (content.Count > 0 && IsBlank(content[^1].Text, context))
            {
                context?.Scan(8);
                content.RemoveAt(content.Count - 1);
            }

            var children = new Parser(content, cancellationToken, resolveInlines: Resolve, references: References, context: context).ParseRange(0, content.Count, depth + 1);
            if (name.Length != 0 && LithoDirectives.IsAdmonitionName(name))
            {
                block = new LithoAdmonition(
                    name,
                    title.Length == 0 ? LithoDirectives.DefaultTitle(name) : title,
                    children,
                    span);
            }
            else
            {
                block = new LithoDirective(name, children, span);
            }

            return true;
        }

        private bool TryParseMath(int index, int to, out LithoMath? math, out int next)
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
                    var end = Lines[cursor].Offset + Lines[cursor].Text.Length;
                    next = cursor + 1;
                    while (content.Count > 0 && content[^1].Length == 0)
                    {
                        context?.Scan(8);
                        content.RemoveAt(content.Count - 1);
                    }

                    math = new LithoMath(
                        string.Join("\n", content),
                        new SourceSpan(start, end - start));
                    return true;
                }

                content.Add(IsBlank(Lines[cursor].Text, context) ? string.Empty : Lines[cursor].Text);
                cursor++;
            }

            // Unclosed fences stay literal paragraphs (Markdig parity).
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

        private bool IsDirectiveStart(string text) =>
            TryParseDirectiveFence(text, out _, out _, out _);

        private bool IsMathFence(string text)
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

            return string.IsNullOrWhiteSpace(rest[2..]);
        }

        private bool TryParseAtx(Line line, out LithoHeading? heading)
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

            var content = contentStart < text.Length ? CommonMark ? text[contentStart..].Trim(' ', '\t') : text[contentStart..].Trim() : string.Empty;
            content = StripClosingRun(content);
            heading = new LithoHeading(
                level,
                Resolve ? [new LithoRawText(content, LithoLineMap.Contiguous(line.Offset + contentStart - line.Padding, content.Length))] : [],
                SpanOf(line));
            return true;
        }

        private string StripClosingRun(string content)
        {
            context?.Scan(content.Length);
            var end = content.Length;
            while (end > 0 && (content[end - 1] is ' ' or '\t'))
            {
                context?.Scan(8);
                end--;
            }

            var run = 0;
            while (end - run - 1 >= 0 && content[end - run - 1] == '#')
            {
                context?.Scan(8);
                run++;
            }

            if (CommonMark && run > 0 && run == end)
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

        private bool TryParseThematic(Line line) => IsThematic(line.Text);

        private bool IsThematic(string text)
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

        private bool IsThematicInterrupting(string text)
        {
            context?.Scan(text.Length);
            // "---" after a paragraph line is a Setext underline; only *** and ___ interrupt.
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

            return (CommonMark ? kind is '*' or '_' or '-' : kind is '*' or '_') && count >= 3;
        }

        private bool IsSetextUnderline(string text)
        {
            context?.Scan(text.Length);
            var indent = CountIndent(text, 0, context);
            if (indent.Columns >= 4)
            {
                return false;
            }

            // Span-based (no substring allocation on this hot path).
            var start = indent.Chars;
            var end = text.Length;
            while (end > start && (CommonMark ? text[end - 1] is ' ' or '\t' : char.IsWhiteSpace(text[end - 1])))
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

        private int TryParseQuoteStart(Line line)
        {
            if (CommonMark && line.Lazy)
                return -1;
            var indent = CountIndent(line.Text, 0, context);
            if (indent.Columns >= 4)
            {
                return -1;
            }

            return line.Text.Length > indent.Chars && line.Text[indent.Chars] == '>' ? indent.Chars : -1;
        }

        private bool TryParseQuote(int index, int to, int depth, out LithoBlock? block, out int next)
        {
            block = null;
            next = index;
            if (TryParseQuoteStart(Lines[index]) < 0)
            {
                return false;
            }

            var content = new List<Line>();
            var cursor = index;
            // Tail probe cache: content only grows here, so a cached tail that
            // ends with a paragraph stays valid across appended plain lines.
            // Any quote-marker or blank append invalidates it. This turns the
            // per-lazy-line full re-parse from O(n^2) into one parse per group.
            IReadOnlyList<LithoBlock>? tailCache = null;
            while (cursor < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                var line = Lines[cursor];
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
                    if (CommonMark && stripped.Length > 0 && stripped[0] == '\t')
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

                    var quoteLine = new Line(stripped, line.Offset + removed - line.Padding, line.Break)
                    {
                        Padding = padding,
                        ExpandedPrefix = padding > 0 ? new SourceSpan(line.Offset + removed - line.Padding - 1, 1) : null
                    };
                    content.Add(CommonMark ? ExpandIndentLine(quoteLine, contentColumn) : quoteLine);
                    tailCache = null;
                    cursor++;
                    continue;
                }

                // Lazy continuation: only when the open tail is a paragraph and the
                // line cannot start a new block. The tail check parses structure
                // only (no inline content); the cache keeps it cheap on long quotes.
                tailCache ??= ParseStructure(content, depth + 1, cancellationToken, context);
                if ((CommonMark ? content.Count > 0 && !IsBlank(content[^1].Text, context) && HasParagraphTail(tailCache)
                        : tailCache.Count > 0 && tailCache[^1] is LithoParagraph)
                    && !TryParseFenced(cursor, to, out _, out _)
                    && !TryParseAtx(line, out _)
                    && (CommonMark || !IsDirectiveStart(line.Text))
                    && !IsThematic(line.Text)
                    && (CommonMark || !IsSetextUnderline(line.Text))
                    && !(TryParseListStart(line, out var lazy) && CanInterruptParagraph(lazy))
                    && (CommonMark || !IsMathBlockStart(cursor, to))
                    && (!CommonMark || HtmlStartKind(line) is 0 or 7))
                {
                    content.Add(CommonMark ? line with { Lazy = true }
                        : new Line(line.Text.TrimStart(), line.Offset + (line.Text.Length - line.Text.TrimStart().Length), line.Break));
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
            var span = new SourceSpan(start, end - start);
            // GitHub alert: a quote whose first content line is exactly [!NAME].
            // The alert body ends at the first bare blank line (a `>`-blank keeps
            // it open); parsing resumes after the blank (reference parity).
            if (!CommonMark && content.Count > 0 && TryParseAlertTag(content[0].Text, out var kind))
            {
                var rest = content.GetRange(1, content.Count - 1);
                while (rest.Count > 0 && rest[0].Text.Length == 0)
                {
                    context?.Scan(8);
                    rest.RemoveAt(0);
                }

                var children = new Parser(rest, cancellationToken, resolveInlines: Resolve, references: References, context: context).ParseRange(0, rest.Count, depth + 1);
                block = new LithoAdmonition(kind, LithoDirectives.DefaultTitle(kind), children, span);
                return true;
            }

            var inner = new Parser(content, cancellationToken, resolveInlines: Resolve, references: References, context: context).ParseRange(0, content.Count, depth + 1);
            if (CommonMark && inner.Count != 0 && inner[^1].Span.End > span.End)
                span = new SourceSpan(span.Start, inner[^1].Span.End - span.Start);
            block = new LithoQuote(inner, span);
            return true;
        }

        private bool TryParseAlertTag(string text, out string kind)
        {
            context?.Scan(text.Length);
            kind = string.Empty;
            var trimmed = text.Trim();
            if (trimmed.Length < 4 || !trimmed.StartsWith("[!", StringComparison.Ordinal) || !trimmed.EndsWith(']'))
            {
                return false;
            }

            return LithoDirectives.TryParseAlertName(trimmed[2..^1], out kind);
        }

        internal sealed record ListMarker(bool Ordered, int Number, int IndentChars, int ContentChars, int ContentColumns)
        {
            internal char Delimiter { get; init; }
            internal bool HasContent { get; init; }
            internal int Padding { get; init; }
        }

        private static readonly ListMarker NoListMarker = new(false, 1, 0, 0, 0);

        private bool TryParseList(int index, int to, int depth, out LithoList? list, out int next)
        {
            list = null;
            next = index;
            if (!TryParseListStart(Lines[index], out var first))
            {
                return false;
            }
            if (CommonMark && IsThematic(Lines[index].Text))
                return false;

            var items = new List<LithoItem>();
            var ordered = first.Ordered;
            var startNumber = first.Number;
            var cursor = index;
            var loose = false;
            while (cursor < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryParseListStart(Lines[cursor], out var marker)
                    || marker.Ordered != ordered
                    || (CommonMark ? marker.Delimiter != first.Delimiter || IsThematic(Lines[cursor].Text)
                        : marker.IndentChars != first.IndentChars))
                {
                    break;
                }

                var itemLines = new List<Line>();
                var markerLine = Lines[cursor];
                var (taskState, afterMarker) = SplitTask(markerLine.Text, marker.ContentChars);
                if (CommonMark && marker.Padding != 0)
                    afterMarker = new string(' ', marker.Padding) + afterMarker;
                var initial = new Line(afterMarker, markerLine.Offset + (CommonMark ? marker.ContentChars - markerLine.Padding
                    : markerLine.Text.Length - afterMarker.Length), markerLine.Break)
                {
                    Padding = marker.Padding,
                    ExpandedPrefix = marker.Padding > 0 ? new SourceSpan(markerLine.Offset + marker.ContentChars - markerLine.Padding - 1, 1) : null
                };
                itemLines.Add(CommonMark ? ExpandIndentLine(initial, markerLine.Column + marker.ContentColumns) : initial);
                cursor++;
                var blankInside = false;
                var pendingBlanks = 0;
                IReadOnlyList<LithoBlock>? itemTailCache = null;
                while (cursor < to)
                {
                    context?.Scan(8);
                    cancellationToken.ThrowIfCancellationRequested();
                    var line = Lines[cursor];
                    context?.Scan(line.Text.Length);
                    if (IsBlank(line.Text, context))
                    {
                        itemTailCache = null;
                        pendingBlanks++;
                        cursor++;
                        continue;
                    }

                    if (CommonMark && pendingBlanks > 0 && itemLines.Count == 1 && IsBlank(itemLines[0].Text, context))
                        break;

                    var indent = CountIndent(line.Text, 0, context);
                    if (indent.Columns >= marker.ContentColumns)
                    {
                        if (pendingBlanks > 0)
                        {
                            blankInside = true;
                            for (var blank = cursor - pendingBlanks; blank < cursor; blank++)
                            {
                                context?.Scan(8);
                                itemLines.Add(new Line(string.Empty, Lines[blank].Offset, Lines[blank].Break));
                            }
                            pendingBlanks = 0;
                        }

                        var stripped = StripColumns(line.Text, marker.ContentColumns, context);
                        itemLines.Add(CommonMark ? StripLine(line, marker.ContentColumns)
                            : new Line(stripped.Text, line.Offset + stripped.Chars, line.Break));
                        itemTailCache = null;
                        cursor++;
                        continue;
                    }

                    if (TryParseListStart(line, out var following))
                    {
                        if (pendingBlanks > 0
                            && following.Ordered == ordered
                            && (CommonMark ? following.Delimiter == first.Delimiter : following.IndentChars == first.IndentChars))
                        {
                            // A blank line between sibling items makes the list loose.
                            blankInside = true;
                        }

                        break;
                    }

                    if (IsThematic(line.Text) || IsSetextUnderline(line.Text))
                    {
                        break;
                    }

                    // Lazy paragraph continuation inside the item. Lines that open
                    // a fenced code block, ATX heading, directive, math block, or
                    // blockquote cannot be lazy (mirrors the quote parser).
                    if (pendingBlanks == 0
                        && !TryParseFenced(cursor, to, out _, out _)
                        && !TryParseAtx(line, out _)
                        && (CommonMark || !IsDirectiveStart(line.Text))
                        && TryParseQuoteStart(line) < 0
                        && (CommonMark || !IsMathBlockStart(cursor, to))
                        && (!CommonMark || HtmlStartKind(line) is 0 or 7)
                        && (!CommonMark || HasParagraphTail(itemTailCache ??= ParseStructure(itemLines, depth + 1, cancellationToken, context))))
                    {
                        // A lazy continuation preserves the open paragraph tail;
                        // only marked/indented content or a blank invalidates it.
                        itemLines.Add(CommonMark ? line with { Lazy = true }
                            : new Line(line.Text.TrimStart(), line.Offset + (line.Text.Length - line.Text.TrimStart().Length), line.Break));
                        cursor++;
                        continue;
                    }

                    break;
                }

                while (itemLines.Count > 0 && itemLines[^1].Text.Length == 0)
                {
                    context?.Scan(8);
                    itemLines.RemoveAt(itemLines.Count - 1);
                }

                var children = new Parser(itemLines, cancellationToken, resolveInlines: Resolve, references: References, context: context).ParseRange(0, itemLines.Count, depth + 1);
                if (CommonMark)
                {
                    // Only blank lines between direct child blocks loosen this
                    // list; blanks inside a nested list or fenced code do not.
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
                else if (blankInside)
                {
                    loose = true;
                }

                var itemOffset = RawStart(markerLine);
                var itemEnd = itemLines.Count == 0
                    ? RawEnd(markerLine)
                    : RawEnd(itemLines[^1]);
                if (CommonMark && children.Count != 0)
                    itemEnd = Math.Max(itemEnd, children[^1].Span.End);
                items.Add(new LithoItem(children, taskState, new SourceSpan(itemOffset, itemEnd - itemOffset)));
            }

            if (items.Count == 0)
            {
                return false;
            }

            next = cursor;
            var start = CommonMark ? items[0].Span.Start : Lines[index].Offset;
            var last = items[^1];
            list = new LithoList(ordered, startNumber, items, !loose, new SourceSpan(start, last.Span.End - start));
            return true;
        }

        private (bool? Checked, string Remainder) SplitTask(string text, int contentChars)
        {
            context?.Scan(text.Length);
            var rest = contentChars < text.Length ? text[contentChars..] : string.Empty;
            if (CommonMark)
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

        private bool TryParseListStart(Line line, out ListMarker marker) =>
            TryParseListStart(line.Text, out marker, CommonMark ? line.Column : 0);

        private bool TryParseListStart(string text, out ListMarker marker) => TryParseListStart(text, out marker, 0);

        private bool TryParseListStart(string text, out ListMarker marker, int initialColumn)
        {
            context?.Scan(text.Length);
            // Failure must not allocate: this probe runs on every
            // paragraph-continuation line. A shared default stands in
            // (all call sites use the marker only on success).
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
                { Delimiter = ch, HasContent = CommonMark && !IsBlank(text[chars..], context), Padding = MarkerPadding(text, indent.Columns, after, cols, initialColumn) };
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
            { Delimiter = delimiter, HasContent = CommonMark && !IsBlank(text[contentChars..], context), Padding = MarkerPadding(text, indent.Columns, afterMarker, contentCols, initialColumn) };
            return true;
        }

        private (int Chars, int Cols) ContentAfterMarker(string text, int indentChars, int indentColumns, int after, int initialColumn = 0)
        {
            context?.Scan(text.Length);
            var markerColumns = indentColumns + (after - indentChars);
            if (CommonMark)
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
            if (after >= text.Length)
            {
                return (after, markerColumns + 1);
            }

            if (text[after] == '\t')
            {
                return (after + 1, markerColumns + (4 - (markerColumns % 4)));
            }

            var spaces = 0;
            while (after + spaces < text.Length && text[after + spaces] == ' ' && spaces < 5)
            {
                context?.Scan(8);
                spaces++;
            }

            if (spaces >= 5)
            {
                return (after + 1, markerColumns + 1);
            }

            return (after + spaces, markerColumns + spaces);
        }

        private int MarkerPadding(string text, int indentColumns, int after, int contentColumns, int initialColumn = 0)
        {
            if (!CommonMark || after >= text.Length || text[after] != '\t')
                return 0;
            var markerColumns = initialColumn + indentColumns + after - CountIndent(text, 0, context).Chars;
            return Math.Max(0, markerColumns + 4 - markerColumns % 4 - initialColumn - contentColumns);
        }

        private bool CanInterruptParagraph(ListMarker marker) =>
            (!CommonMark || marker.HasContent) && (!marker.Ordered || marker.Number == 1);

        private static bool HasParagraphTail(IReadOnlyList<LithoBlock> blocks)
        {
            while (blocks.Count != 0)
            {
                var last = blocks[^1];
                if (last is LithoParagraph)
                    return true;
                if (last is LithoQuote quote)
                    blocks = quote.Children;
                else if (last is LithoList list && list.Items.Count != 0)
                    blocks = list.Items[^1].Children;
                else
                    return false;
            }
            return false;
        }

        private bool TryParseIndentedCode(int index, int to, out LithoCode? code, out int next)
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
                var line = Lines[cursor];
                context?.Scan(line.Text.Length);
                if (IsBlank(line.Text, context))
                {
                    content.Add(CommonMark ? CodeLineText(StripLine(line, Math.Min(4, CountIndent(line.Text, 0, context).Columns))) : string.Empty);
                    cursor++;
                    continue;
                }

                if (CountIndent(line.Text, 0, context).Columns < 4)
                {
                    break;
                }

                var stripped = StripColumns(line.Text, 4, context);
                content.Add(CommonMark ? CodeLineText(StripLine(line, 4)) : line.Text[stripped.Chars..]);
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
            code = new LithoCode(string.Join("\n", content) + "\n", null, Fenced: false, new SourceSpan(start, end - start));
            return true;
        }

        private bool TryParseReference(int index, int to, out int next) =>
            TryParseReference(index, to, store: Resolve, out next);

        private bool IsReferenceStart(int index, int to) =>
            TryParseReference(index, to, store: false, out _);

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
            var after = line.Offset + chars - line.Padding;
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

        private string StripIndentText(string text, int column, int removed)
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
            return text[cursor..];
        }

        private static string CodeLineText(Line line) => line.IndentText is { } prefix
            ? prefix + line.Text[line.Padding..] : line.Text;

        private bool TryParseReference(int index, int to, bool store, out int next)
        {
            if (CommonMark)
                return TryParseCommonMarkReference(index, to, store, out next);
            next = index;
            var line = Lines[index];
            context?.Scan(line.Text.Length);
            var indent = CountIndent(line.Text, 0, context);
            if (indent.Columns >= 4)
            {
                return false;
            }

            var text = line.Text;
            var pos = indent.Chars;
            if (pos >= text.Length || text[pos] != '[')
            {
                return false;
            }

            var labelEnd = FindLabelEnd(text, pos);
            if (labelEnd < 0)
            {
                return false;
            }

            var rawLabel = text[(pos + 1)..labelEnd];
            if (rawLabel.Length == 0 || rawLabel.Length > LithoParserLimits.MaxReferenceLabelLength)
            {
                return false;
            }

            if (rawLabel[0] == '^')
            {
                // Footnote syntax (U01) is not a reference definition.
                return false;
            }

            var after = labelEnd + 1;
            if (after >= text.Length || text[after] != ':')
            {
                return false;
            }

            after++;
            var (url, title, consumedLines, ok) = ParseLinkTarget(text[(after)..], index, to);
            if (!ok || url is null)
            {
                return false;
            }

            var key = NormalizeLabel(rawLabel, context);
            if (store && key.Length != 0 && !References.ContainsKey(key))
            {
                References.Add(key, new LithoReference(LithoInlineParser.DecodeEscapesAndEntities(url),
                    title is null ? null : LithoInlineParser.DecodeEscapesAndEntities(title)));
            }

            if (store && context is not null)
            {
                var activeContext = context;
                var targetStart = after;
                while (targetStart < text.Length && text[targetStart] is ' ' or '\t')
                {
                    activeContext.Scan(8);
                    targetStart++;
                }
                if (targetStart < text.Length && text[targetStart] == '<')
                    targetStart++;
                var last = Lines[index + consumedLines - 1];
                var definitionSpan = new MdRawRange(line.Offset, last.Offset + last.Text.Length - line.Offset);
                var label = MdSourceMapping.Local(rawLabel, text, LithoLineMap.Contiguous(line.Offset, text.Length), pos + 1, rawLabel.Length);
                activeContext.Emit(1 + label.SourceSegments.Count);
                activeContext.Definitions.Add(new MdLink(MdLinkKind.ReferenceDefinition, MdLinkResolution.Inline, false,
                    definitionSpan, label, LithoInlineParser.DecodeEscapesAndEntities(url),
                    title is null ? null : LithoInlineParser.DecodeEscapesAndEntities(title),
                    new MdRawRange(line.Offset + targetStart, url.Length), rawLabel));
            }
            next = index + consumedLines;
            return true;
        }

        private (string? Url, string? Title, int Lines, bool Ok) ParseLinkTarget(string rest, int index, int to)
        {
            context?.Scan(rest.Length);
            var pos = 0;
            while (pos < rest.Length && rest[pos] is ' ' or '\t')
            {
                context?.Scan(8);
                pos++;
            }

            string? url;
            if (pos < rest.Length && rest[pos] == '<')
            {
                var close = rest.IndexOf('>', pos + 1);
                if (close < 0)
                {
                    return (null, null, 1, false);
                }

                url = rest[(pos + 1)..close];
                if (url.Contains('\n') || url.Contains('\r'))
                {
                    return (null, null, 1, false);
                }

                pos = close + 1;
            }
            else
            {
                var end = pos;
                var depth = 0;
                while (end < rest.Length && rest[end] is not (' ' or '\t'))
                {
                    context?.Scan(8);
                    if (rest[end] == '(')
                    {
                        depth++;
                    }
                    else if (rest[end] == ')')
                    {
                        if (depth == 0)
                        {
                            break;
                        }

                        depth--;
                    }
                    else if (rest[end] == '\\' && end + 1 < rest.Length)
                    {
                        end++;
                    }

                    end++;
                }

                url = rest[pos..end];
                if (url.Length == 0)
                {
                    return (null, null, 1, false);
                }

                pos = end;
            }

            while (pos < rest.Length && rest[pos] is ' ' or '\t')
            {
                context?.Scan(8);
                pos++;
            }

            if (pos >= rest.Length)
            {
                // Title may follow on the next line.
                if (index + 1 < to && TryParseTitleOnly(Lines[index + 1].Text, out var nextTitle))
                {
                    return (url, nextTitle, 2, true);
                }

                return (url, null, 1, true);
            }

            if (!TryParseTitle(rest, pos, out var title, out var titleEnd))
            {
                return (null, null, 1, false);
            }

            pos = titleEnd;
            while (pos < rest.Length && rest[pos] is ' ' or '\t')
            {
                context?.Scan(8);
                pos++;
            }

            return pos >= rest.Length ? (url, title, 1, true) : (null, null, 1, false);
        }

        private bool TryParseTitle(string text, int pos, out string? title, out int end)
        {
            context?.Scan(text.Length);
            title = null;
            end = pos;
            if (pos >= text.Length)
            {
                return false;
            }

            var quote = text[pos];
            var closer = quote switch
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
            while (cursor < text.Length && text[cursor] != closer)
            {
                context?.Scan(8);
                if (text[cursor] == '\\' && cursor + 1 < text.Length)
                {
                    cursor++;
                }

                cursor++;
            }

            if (cursor >= text.Length)
            {
                return false;
            }

            if (closer == ')' && text[cursor] != ')')
            {
                return false;
            }

            title = text[(pos + 1)..cursor];
            end = cursor + 1;
            return true;
        }

        private bool TryParseTitleOnly(string text, out string? title)
        {
            context?.Scan(text.Length);
            title = null;
            var indent = CountIndent(text, 0, context);
            if (indent.Columns >= 4)
            {
                return false;
            }

            var trimmed = text.Trim();
            if (trimmed.Length < 2)
            {
                return false;
            }

            var ok = (trimmed[0] == '"' && trimmed[^1] == '"')
                || (trimmed[0] == '\'' && trimmed[^1] == '\'')
                || (trimmed[0] == '(' && trimmed[^1] == ')');
            if (!ok)
            {
                return false;
            }

            title = trimmed[1..^1];
            return true;
        }

        private int FindLabelEnd(string text, int open)
        {
            context?.Scan(text.Length);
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

        private bool IsTableDelimiter(string text, List<Line> acc)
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

        private sealed record TableCell(string Text, int RawStart, int[] EscapedPipes)
        {
            internal bool Synthetic { get; init; }
        }

        private List<TableCell>? SplitRow(string text)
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
                    escapedText.Append(content, fragmentStart, index - fragmentStart);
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
                    cells.Add(new TableCell(content[cellStart..index], rawStart, []));
                    return;
                }

                escapedText!.Append(content, fragmentStart, index - fragmentStart);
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

        private bool TryParseTable(List<Line> headerLines, int delimiterIndex, int to, out LithoTable? table, out int next)
        {
            table = null;
            next = delimiterIndex;
            var delimiterCells = SplitRow(Lines[delimiterIndex].Text);
            if (delimiterCells is null)
            {
                return false;
            }

            var headerCells = SplitRow(headerLines[^1].Text);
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

            var rows = new List<IReadOnlyList<IReadOnlyList<LithoInline>>>
            {
                ParseRowCells(headerCells, headerLines[^1].Offset),
            };
            var cellSpans = new List<IReadOnlyList<SourceSpan?>>
            {
                RowCellSpans(headerCells, headerLines[^1].Offset),
            };
            var cursor = delimiterIndex + 1;
            while (cursor < to)
            {
                context?.Scan(8);
                cancellationToken.ThrowIfCancellationRequested();
                var line = Lines[cursor];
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

                rows.Add(ParseRowCells(cells, line.Offset));
                cellSpans.Add(RowCellSpans(cells, line.Offset));
                cursor++;
            }

            next = cursor;
            var start = headerLines[^1].Offset;
            var end = Lines[cursor - 1].Offset + Lines[cursor - 1].Text.Length;
            table = new LithoTable(align, rows, new SourceSpan(start, end - start)) { CellSpans = cellSpans };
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

        private List<IReadOnlyList<LithoInline>> ParseRowCells(List<TableCell> cells, int lineOffset)
        {
            var result = new List<IReadOnlyList<LithoInline>>(cells.Count);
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
                var map = new LithoLineMap(localStarts.ToArray(), bodyStarts.ToArray(), trimmed.Length,
                    offset + trimmed.Length + escapedPipes.Length)
                { EscapedPipes = escapedPipes };
                result.Add(Resolve ? [new LithoRawText(trimmed, map)] : []);
            }

            return result;
        }
    }

    private readonly record struct Indent(int Chars, int Columns);

    private static Indent CountIndent(string text, int from, MdParseContext? context = null)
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

    private static bool IsBlank(string text, MdParseContext? context = null)
    {
        foreach (var ch in text)
        {
            context?.Scan(8);
            if (ch is not (' ' or '\t'))
            {
                return false;
            }
        }

        return true;
    }

    private static (string Text, int Chars) StripColumns(string text, int columns, MdParseContext? context = null)
    {
        if (context?.Options.IsCommonMark == true)
        {
            var indent = CountIndent(text, 0, context);
            return (new string(' ', Math.Max(0, indent.Columns - columns)) + text[indent.Chars..], indent.Chars);
        }
        var consumed = 0;
        var index = 0;
        while (index < text.Length && consumed < columns && (text[index] is ' ' or '\t'))
        {
            context?.Scan(8);
            consumed = text[index] == '\t' ? consumed + (4 - (consumed % 4)) : consumed + 1;
            index++;
        }

        return (text[index..], index);
    }

    private static int RawStart(Line line) => line.ExpandedPrefix?.Start ?? line.Offset;
    private static int RawEnd(Line line) => line.Offset + line.Text.Length - line.Padding;
    private static SourceSpan SpanOf(Line line) => new(RawStart(line), RawEnd(line) - RawStart(line));

#if NETSTANDARD2_0
    private static readonly Regex WhitespaceRunRegex = new(@"\s+");
    private static Regex WhitespaceRun() => WhitespaceRunRegex;
#else
    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRun();
#endif
}
