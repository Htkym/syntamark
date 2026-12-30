using System;
using System.Collections.Generic;
using System.Linq;

namespace Syntamark;

internal static class MarkdownSourceMapping
{
    internal static MarkdownMappingResult Map(MarkdownTextProjection projection, SourceSpan query)
    {
        var text = projection.Value;
        var low = 0;
        var high = projection.Count;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (projection.Segment(mid).DecodedSpan.End < query.Start + (query.Length == 0 ? 0 : 1))
                low = mid + 1;
            else
                high = mid;
        }
        if (text.Missing)
            return new MarkdownMappingResult(Freeze.Empty<SourceSpan>(), MarkdownMappingPrecision.Unknown);
        if (query.End > text.Length)
            throw new ArgumentOutOfRangeException(nameof(query));
        if (query.Length == 0)
        {
            var boundaries = new HashSet<int>();
            var unknown = false;
            for (var index = low; index < projection.Count && projection.Segment(index).DecodedSpan.Start <= query.End; index++)
            {
                var s = projection.Segment(index);
                if (query.Start < s.DecodedSpan.Start || query.Start > s.DecodedSpan.End)
                    continue;
                if (s.Kind == MarkdownSegmentKind.Unknown)
                {
                    unknown = true;
                    continue;
                }
                var raw = s.RawSpan!.Value;
                if (s.Kind == MarkdownSegmentKind.Linear)
                    boundaries.Add(raw.Start + query.Start - s.DecodedSpan.Start);
                else if (query.Start == s.DecodedSpan.Start)
                    boundaries.Add(raw.Start);
                else if (query.Start == s.DecodedSpan.End)
                    boundaries.Add(raw.End);
                else
                    unknown = true;
            }
            return !unknown && boundaries.Count == 1
                ? MarkdownMappingResult.CreateOwned(new[] { new SourceSpan(boundaries.Single(), 0) }, MarkdownMappingPrecision.Exact)
                : new MarkdownMappingResult(Freeze.Empty<SourceSpan>(), MarkdownMappingPrecision.Unknown);
        }
        if (low < projection.Count)
        {
            var segment = projection.Segment(low);
            if (segment.DecodedSpan.Start <= query.Start && segment.DecodedSpan.End >= query.End && segment.RawSpan is { } origin)
            {
                if (segment.Kind == MarkdownSegmentKind.Linear)
                    return MarkdownMappingResult.CreateOwned([new SourceSpan(origin.Start + query.Start - segment.DecodedSpan.Start, query.Length)], MarkdownMappingPrecision.Exact);
                if (segment.Kind == MarkdownSegmentKind.Atomic)
                    return MarkdownMappingResult.CreateOwned([origin], MarkdownMappingPrecision.CoveringTokens);
            }
        }
        var fragments = new List<SourceSpan>();
        var hasUnknown = false;
        var atomic = false;
        for (var index = low; index < projection.Count && projection.Segment(index).DecodedSpan.Start <= query.End; index++)
        {
            var s = projection.Segment(index);
            var from = Math.Max(s.DecodedSpan.Start, query.Start);
            var end = Math.Min(s.DecodedSpan.End, query.End);
            if (from >= end)
                continue;
            if (s.Kind == MarkdownSegmentKind.Unknown)
            {
                hasUnknown = true;
                continue;
            }
            var raw = s.RawSpan!.Value;
            if (s.Kind == MarkdownSegmentKind.Linear)
                raw = new SourceSpan(raw.Start + from - s.DecodedSpan.Start, end - from);
            else
                atomic = true;
            if (fragments.Count != 0 && fragments[fragments.Count - 1].End == raw.Start)
            {
                var previous = fragments[fragments.Count - 1];
                fragments[fragments.Count - 1] = new SourceSpan(previous.Start, raw.End - previous.Start);
            }
            else
                fragments.Add(raw);
        }
        var precision = fragments.Count == 0 ? MarkdownMappingPrecision.Unknown
            : hasUnknown ? MarkdownMappingPrecision.Partial : atomic ? MarkdownMappingPrecision.CoveringTokens : MarkdownMappingPrecision.Exact;
        return new MarkdownMappingResult(fragments, precision);
    }

    internal static MarkdownTextProjection Unknown(string? text) => MarkdownTextProjection.CreateOwned(text,
        text is null || text.Length == 0 ? Array.Empty<MarkdownSourceSegment>()
        : new[] { new MarkdownSourceSegment(new SourceSpan(0, text.Length), null, MarkdownSegmentKind.Unknown) });

    internal static MarkdownTextProjection Local(TextSlice decoded, LineMap map,
        int from, int length, bool atomic = false)
    {
        if (decoded.Length == 0)
            return new(decoded.ToString(), Freeze.Empty<MarkdownSourceSegment>());
        if (atomic)
        {
            if (length <= 0)
                return Unknown(decoded.ToString());
            var start = map.Global(from);
            var end = map.GlobalEnd(from + length);
            return end - start == map.RawLength(from, length)
                ? new MarkdownTextProjection(decoded, new SourceSpan(start, end - start), MarkdownSegmentKind.Atomic)
                : Unknown(decoded.ToString());
        }
        if (decoded.Length != length)
            return Unknown(decoded.ToString());
        if (map.LocalStarts.Length <= 1
            && map.EscapedPipes.Length == 0 && from >= 0 && from <= map.TextLength && length <= map.TextLength - from)
            return new MarkdownTextProjection(decoded, new SourceSpan(map.Global(from), length), MarkdownSegmentKind.Linear);
        var result = new List<MarkdownSourceSegment>();
        var decodedStart = 0;
        while (decodedStart < length)
        {
            var rawStart = map.Global(from + decodedStart);
            if (map.UnitLength(from + decodedStart) != 1)
            {
                result.Add(new MarkdownSourceSegment(new SourceSpan(decodedStart, 1),
                    new SourceSpan(rawStart, map.UnitLength(from + decodedStart)), MarkdownSegmentKind.Atomic));
                decodedStart++;
                continue;
            }
            var end = decodedStart + 1;
            while (end < length && map.UnitLength(from + end) == 1 && map.Global(from + end) == rawStart + end - decodedStart)
                end++;
            var run = end - decodedStart;
            result.Add(new MarkdownSourceSegment(new SourceSpan(decodedStart, run), new SourceSpan(rawStart, run), MarkdownSegmentKind.Linear));
            decodedStart = end;
        }
        return new(decoded.ToString(), result);
    }

    internal static MarkdownTextProjection Join(List<MarkdownTextProjection> parts)
    {
        if (parts.Count == 0)
            return new MarkdownTextProjection(string.Empty, Freeze.Empty<MarkdownSourceSegment>());
        if (parts.Count == 1)
            return parts[0];
        var count = 0;
        var length = 0;
        foreach (var part in parts)
        {
            count += part.Count;
            length += part.Value.Length;
        }
        var segments = new MarkdownSourceSegment[count];
        var index = 0;
        var offset = 0;
        foreach (var part in parts)
        {
            for (var i = 0; i < part.Count; i++)
            {
                var segment = part.Segment(i);
                segments[index++] = segment with { DecodedSpan = segment.DecodedSpan.Shift(offset) };
            }
            offset += part.Value.Length;
        }
#if NETSTANDARD2_0
        var builder = new System.Text.StringBuilder(length);
        foreach (var part in parts)
            builder.Append(part.Text);
        var text = builder.ToString();
#else
        var text = string.Create(length, parts, static (output, pieces) =>
        {
            foreach (var piece in pieces)
            {
                piece.Value.Span.CopyTo(output);
                output = output.Slice(piece.Value.Length);
            }
        });
#endif
        return MarkdownTextProjection.CreateOwned(text, segments);
    }
}

internal sealed record MarkdownFenceSyntax(SourceSpan Opening, SourceSpan? Info, SourceSpan Content,
    SourceSpan? Closing, string? InfoText, MarkdownTextProjection Text);
internal sealed record MarkdownLinkSyntax(MarkdownLinkKind Kind, string? ReferenceLabel, SourceSpan? Target);
