using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;

namespace Syntamark;

/// <summary>Selects visible prose. Code, images, autolinks, HTML tokens and math are always excluded.</summary>
public sealed record ProseExtractionOptions
{
    public bool IncludeHeadings { get; init; } = true;
    public bool IncludeParagraphs { get; init; } = true;
    public bool IncludeTableCells { get; init; } = true;
    public bool IncludeLinkLabels { get; init; } = true;
}

/// <summary>One contiguous piece of decoded prose, with its original source projection.</summary>
public sealed class ProseSegment
{
    internal ProseSegment(string kind, MarkdownTextProjection projection, SourceSpan decodedSpan, string text)
    {
        Kind = kind;
        Projection = projection;
        DecodedSpan = decodedSpan;
        Text = text;
    }

    public string Kind { get; }
    public MarkdownTextProjection Projection { get; }
    public SourceSpan DecodedSpan { get; }
    public string Text { get; }

    /// <summary>Maps a segment-local UTF-16 range to original UTF-16 fragments, preserving token precision.</summary>
    public MarkdownMappingResult Map(SourceSpan localDecodedSpan)
    {
        if (localDecodedSpan.End > DecodedSpan.Length)
            throw new ArgumentOutOfRangeException(nameof(localDecodedSpan));
        return Projection.Map(localDecodedSpan.Shift(DecodedSpan.Start));
    }
}

/// <summary>A protected part of the original document or an unavailable projection.</summary>
public readonly record struct ProseExclusion(string Reason, SourceSpan? RawSpan);

/// <summary>Prose in reading order and the ranges omitted from the same snapshot.</summary>
public sealed class ProseSelection : ReadOnlyCollection<ProseSegment>
{
    internal ProseSelection(MarkdownDocument facts, bool hasSyntax, List<ProseSegment> segments, List<ProseExclusion> exclusions)
        : base(segments)
    {
        Facts = facts;
        HasSyntax = hasSyntax;
        Exclusions = exclusions.AsReadOnly();
    }

    public MarkdownDocument Facts { get; }
    public bool HasSyntax { get; }
    public IReadOnlyList<ProseSegment> Segments => this;
    public IReadOnlyList<ProseExclusion> Exclusions { get; }
}

public sealed partial class MarkdownDocument
{
    private static readonly ProseExtractionOptions DefaultProseOptions = new();

    /// <summary>Extracts visible text without joining across protected syntax. Inspect HasSyntax, Status and Coverage before interpreting an empty result.</summary>
    public ProseSelection ExtractProseSegments(ProseExtractionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (SyntaxRoot is not { } root)
            return new(this, false, [], [new("syntax-unavailable", null)]);

        options ??= DefaultProseOptions;
        var exclusions = new List<ProseExclusion>();
        if (FrontMatter.OpeningSpan is { } opening && FrontMatter.ClosingSpan is { } closing)
            exclusions.Add(new("frontmatter", new SourceSpan(opening.Start, closing.End - opening.Start)));
        foreach (var link in Links)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (link.Kind == MarkdownLinkKind.ReferenceDefinition)
                exclusions.Add(new("reference-definition", link.RawSpan));
        }

        var pending = new Stack<MarkdownSyntaxNode>();
        pending.Push(root);
        while (pending.Count != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = pending.Pop();
            var reason = node.Kind switch
            {
                MarkdownSyntaxKind.Heading when !options.IncludeHeadings => "heading",
                MarkdownSyntaxKind.Paragraph when !options.IncludeParagraphs => "paragraph",
                MarkdownSyntaxKind.Table when !options.IncludeTableCells => "table",
                MarkdownSyntaxKind.Link when !options.IncludeLinkLabels => "link-label",
                MarkdownSyntaxKind.FencedCodeBlock or MarkdownSyntaxKind.IndentedCodeBlock => "code-block",
                MarkdownSyntaxKind.CodeSpan => "inline-code",
                MarkdownSyntaxKind.Image => "image-alt",
                MarkdownSyntaxKind.Autolink => "autolink",
                MarkdownSyntaxKind.HtmlBlock => "html-block",
                MarkdownSyntaxKind.HtmlInline => "html-token",
                MarkdownSyntaxKind.MathBlock or MarkdownSyntaxKind.MathInline => "math",
                MarkdownSyntaxKind.FootnoteReference => "footnote-marker",
                MarkdownSyntaxKind.Unknown => "unknown-syntax",
                _ => null,
            };
            if (reason is not null)
            {
                exclusions.Add(new(reason, node.RawSpan));
                if (node.RawSpan is null)
                    return new(this, true, [], exclusions);
                continue;
            }
            if (node.Directive is { } directive)
            {
                exclusions.Add(new("directive-header", directive.HeaderRawSpan));
                if (directive.ClosingMarkerRawSpan is { } marker)
                    exclusions.Add(new("directive-marker", marker));
            }
            if (node is MarkdownTableNode table)
            {
                for (var row = table.Rows.Count - 1; row >= 0; row--)
                    for (var cell = table.Rows[row].Count - 1; cell >= 0; cell--)
                    {
                        var inlines = table.Rows[row][cell];
                        for (var i = inlines.Count - 1; i >= 0; i--)
                            pending.Push(inlines[i]);
                    }
                continue;
            }
            var children = node.Children;
            for (var i = children.Count - 1; i >= 0; i--)
                pending.Push(children[i]);
        }
        exclusions.Sort(static (left, right) => left.RawSpan!.Value.Start.CompareTo(right.RawSpan!.Value.Start));

        var segments = new List<ProseSegment>();
        var maskCount = exclusions.Count;
        var mask = 0;
        var headingIndex = 0;
        foreach (var region in TextRegions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (region.Kind is not ("paragraph" or "tableCell") || region.RawSpan is not { } span)
                continue;
            while (headingIndex < Headings.Count && Headings[headingIndex].RawSpan.Start < span.Start)
                Select("heading", Headings[headingIndex++].Text);
            Select(region.Kind, region.Content);
        }
        while (headingIndex < Headings.Count)
            Select("heading", Headings[headingIndex++].Text);
        return new(this, true, segments, exclusions);

        void Select(string kind, MarkdownTextProjection projection)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (projection.Text is not { } text)
                return;
            var start = -1;
            var end = 0;
            foreach (var part in projection.SourceSegments)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (part.RawSpan is not { } raw || part.Kind == MarkdownSegmentKind.Unknown)
                {
                    Flush();
                    exclusions.Add(new("unknown-projection", part.RawSpan));
                    continue;
                }
                var cursor = part.DecodedSpan.Start;
                while (mask < maskCount && exclusions[mask].RawSpan!.Value.Start < raw.End)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var blocked = exclusions[mask].RawSpan!.Value;
                    if (blocked.End > raw.Start)
                    {
                        if (part.Kind == MarkdownSegmentKind.Atomic)
                            cursor = part.DecodedSpan.End;
                        else
                        {
                            var from = part.DecodedSpan.Start + Math.Max(0, blocked.Start - raw.Start);
                            Append(cursor, from);
                            cursor = Math.Max(cursor, part.DecodedSpan.Start + Math.Min(raw.Length, blocked.End - raw.Start));
                        }
                    }
                    Flush();
                    if (blocked.End > raw.End)
                        break;
                    mask++;
                }
                Append(cursor, part.DecodedSpan.End);
            }
            Flush();

            void Append(int from, int to)
            {
                if (from >= to)
                    return;
                if (from != end)
                    Flush();
                if (start < 0)
                    start = from;
                end = to;
            }

            void Flush()
            {
                if (start < 0)
                    return;
                var value = text.Substring(start, end - start);
                if (!string.IsNullOrWhiteSpace(value))
                    segments.Add(new(kind, projection, new(start, end - start), value));
                start = -1;
            }
        }
    }
}
