using System;
using System.Collections.Generic;
using System.Threading;

namespace Syntamark;

public sealed class SourceSnapshot
{
    public SourceSnapshot(string sourceId, string version, string text)
    {
        if (string.IsNullOrEmpty(sourceId) || version is null || text is null)
            throw new ArgumentException("A source identifier, version and text are required.");
        if (ContentHash.InvalidUnicode(sourceId, CancellationToken.None) >= 0
            || ContentHash.InvalidUnicode(version, CancellationToken.None) >= 0
            || ContentHash.InvalidUnicode(text, CancellationToken.None) >= 0)
            throw new ArgumentException("Source snapshots require well-formed Unicode.");
        SourceId = sourceId;
        Version = version;
        Text = text;
        TextHash = ContentHash.Compute(text);
    }

    public string SourceId { get; }
    public string Version { get; }
    public string Text { get; }
    public string TextHash { get; }
    public bool Matches(SourceSnapshot other) => other is not null && SourceId == other.SourceId
        && Version == other.Version && TextHash == other.TextHash;
    internal bool IsBoundary(int offset) => offset == 0 || offset == Text.Length
        || !char.IsHighSurrogate(Text[offset - 1]) || !char.IsLowSurrogate(Text[offset]);
    internal void Validate(SourceSpan span)
    {
        if (span.End > Text.Length)
            throw new ArgumentOutOfRangeException(nameof(span));
    }
}

public sealed class SourceRange
{
    public SourceRange(SourceSnapshot source, SourceSpan span)
    {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        source.Validate(span);
        Span = span;
    }
    public SourceSnapshot Source { get; }
    public SourceSpan Span { get; }
}

public sealed class SourceMapSegment
{
    public SourceMapSegment(SourceSpan outputSpan, SourceRange? origin, MarkdownSegmentKind kind)
    {
        if (kind is not (MarkdownSegmentKind.Linear or MarkdownSegmentKind.Atomic or MarkdownSegmentKind.Unknown))
            throw new ArgumentOutOfRangeException(nameof(kind));
        if (kind == MarkdownSegmentKind.Unknown ? origin is not null : origin is null)
            throw new ArgumentException("Known segments require an origin; generated segments have none.");
        if (kind == MarkdownSegmentKind.Linear && outputSpan.Length != origin!.Span.Length)
            throw new ArgumentException("Linear segment lengths must agree.");
        OutputSpan = outputSpan;
        Origin = origin;
        Kind = kind;
    }
    public SourceSpan OutputSpan { get; }
    public SourceRange? Origin { get; }
    public MarkdownSegmentKind Kind { get; }
}

public sealed class SourceMapResult(IReadOnlyList<SourceRange> origins, MarkdownMappingPrecision precision)
{
    public IReadOnlyList<SourceRange> Origins { get; } = Freeze.Copy(origins);
    public MarkdownMappingPrecision Precision { get; } = precision;
    public bool CanEdit => Precision == MarkdownMappingPrecision.Exact && Origins.Count == 1
        && Origins[0].Source.IsBoundary(Origins[0].Span.Start) && Origins[0].Source.IsBoundary(Origins[0].Span.End);
}

public sealed class SourceMap
{
    private readonly IReadOnlyList<SourceMap> upstream;
    private Dictionary<(string Id, string Version, string Hash), SourceMap>? index;

    public SourceMap(SourceSnapshot output, IReadOnlyList<SourceMapSegment> segments)
        : this(output, segments, Array.Empty<SourceMap>()) { }

    private SourceMap(SourceSnapshot output, IReadOnlyList<SourceMapSegment> segments,
        IReadOnlyList<SourceMap> upstream)
    {
        Output = output ?? throw new ArgumentNullException(nameof(output));
        if (segments is null)
            throw new ArgumentNullException(nameof(segments));
        var end = 0;
        foreach (var segment in segments)
        {
            if (segment is null || segment.OutputSpan.Start < end || segment.OutputSpan.Length == 0)
                throw new ArgumentException("Segments must be nonempty and ordered without overlap.", nameof(segments));
            output.Validate(segment.OutputSpan);
            end = segment.OutputSpan.End;
            if (segment.Kind == MarkdownSegmentKind.Linear && string.CompareOrdinal(output.Text, segment.OutputSpan.Start,
                segment.Origin!.Source.Text, segment.Origin.Span.Start, segment.OutputSpan.Length) != 0)
                throw new ArgumentException("Linear segments must contain identical UTF-16 text.", nameof(segments));
        }
        Segments = Freeze.Copy(segments);
        this.upstream = Freeze.Copy(upstream);
    }

    public SourceSnapshot Output { get; }
    public IReadOnlyList<SourceMapSegment> Segments { get; }

    public SourceMap Compose(IReadOnlyList<SourceMap> previous)
    {
        if (previous is null)
            throw new ArgumentNullException(nameof(previous));
        var merged = new List<SourceMap>(upstream);
        foreach (var map in previous)
        {
            if (map is null || map.Output.Matches(Output))
                throw new ArgumentException("An upstream map must describe a distinct snapshot.", nameof(previous));
            foreach (var existing in merged)
                if (existing.Output.Matches(map.Output))
                    throw new ArgumentException("An intermediate snapshot has more than one map.", nameof(previous));
            merged.Add(map);
        }
        return new SourceMap(Output, Segments, merged);
    }

    private Dictionary<(string Id, string Version, string Hash), SourceMap> GetIndex(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref index) is { } cached)
            return cached;
        var maps = new Dictionary<(string Id, string Version, string Hash), SourceMap>();
        var collect = new Stack<SourceMap>();
        collect.Push(this);
        while (collect.Count != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var map = collect.Pop();
            var key = (map.Output.SourceId, map.Output.Version, map.Output.TextHash);
            if (maps.TryGetValue(key, out var existing))
            {
                if (!ReferenceEquals(map, existing))
                    throw new InvalidOperationException("An intermediate snapshot has conflicting maps.");
                continue;
            }
            maps.Add(key, map);
            foreach (var previous in map.upstream)
                collect.Push(previous);
        }
        return Interlocked.CompareExchange(ref index, maps, null) ?? maps;
    }

    public SourceMapResult Map(SourceSpan span, CancellationToken cancellationToken = default)
    {
        Output.Validate(span);
        cancellationToken.ThrowIfCancellationRequested();
        var maps = GetIndex(cancellationToken);
        var pending = new Stack<(SourceMap? Map, SourceRange? Origin, SourceSpan Span, bool Atomic, IReadOnlyList<SourceSnapshot> Path)>();
        pending.Push((this, null, span, false, new[] { Output }));
        var origins = new List<SourceRange>();
        var unknown = false;
        var atomic = false;
        while (pending.Count != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var work = pending.Pop();
            if (work.Map is null)
            {
                atomic |= work.Atomic;
                Append(work.Origin!);
                continue;
            }
            var local = new List<(SourceRange Origin, bool Atomic)>();
            var covered = 0;
            var segments = work.Map.Segments;
            var low = 0;
            var high = segments.Count;
            while (low < high)
            {
                var mid = low + (high - low) / 2;
                if (segments[mid].OutputSpan.End < work.Span.Start + (work.Span.Length == 0 ? 0 : 1))
                    low = mid + 1;
                else
                    high = mid;
            }
            for (var index = low; index < segments.Count; index++)
            {
                var segment = segments[index];
                if (segment.OutputSpan.Start > work.Span.End)
                    break;
                cancellationToken.ThrowIfCancellationRequested();
                var from = Math.Max(work.Span.Start, segment.OutputSpan.Start);
                var to = Math.Min(work.Span.End, segment.OutputSpan.End);
                var point = work.Span.Length == 0 && work.Span.Start >= segment.OutputSpan.Start
                    && work.Span.Start <= segment.OutputSpan.End;
                if (from >= to && !point)
                    continue;
                covered += to - from;
                if (segment.Origin is null)
                {
                    unknown = true;
                    continue;
                }
                var originSpan = segment.Origin.Span;
                var isAtomic = work.Atomic || segment.Kind == MarkdownSegmentKind.Atomic;
                if (segment.Kind == MarkdownSegmentKind.Linear)
                    originSpan = new SourceSpan(originSpan.Start + from - segment.OutputSpan.Start, to - from);
                else if (point)
                {
                    if (from != segment.OutputSpan.Start && from != segment.OutputSpan.End)
                    {
                        unknown = true;
                        continue;
                    }
                    originSpan = new SourceSpan(from == segment.OutputSpan.Start ? originSpan.Start : originSpan.End, 0);
                }
                if (!point && from == work.Span.Start && to == work.Span.End)
                    local.Capacity = 1;
                local.Add((originSpan == segment.Origin.Span ? segment.Origin : new SourceRange(segment.Origin.Source, originSpan), isAtomic));
                if (!point && to == work.Span.End)
                    break;
            }
            if (covered < work.Span.Length || local.Count == 0)
                unknown = true;
            if (work.Span.Length == 0 && local.Count > 1)
            {
                var first = local[0].Origin;
                for (var index = 1; index < local.Count; index++)
                    if (!first.Source.Matches(local[index].Origin.Source) || first.Span != local[index].Origin.Span)
                        unknown = true;
                local.RemoveRange(1, local.Count - 1);
            }
            for (var index = local.Count - 1; index >= 0; index--)
            {
                var item = local[index];
                var source = item.Origin.Source;
                if (maps.TryGetValue((source.SourceId, source.Version, source.TextHash), out var previous))
                {
                    var cyclic = false;
                    foreach (var ancestor in work.Path)
                        cyclic |= ancestor.Matches(source);
                    if (cyclic)
                    {
                        unknown = true;
                        continue;
                    }
                    var path = new List<SourceSnapshot>(work.Path.Count + 1);
                    path.AddRange(work.Path);
                    path.Add(source);
                    pending.Push((previous, null, item.Origin.Span, item.Atomic, path));
                }
                else
                    pending.Push((null, item.Origin, item.Origin.Span, item.Atomic, work.Path));
            }
        }
        return new SourceMapResult(origins, origins.Count == 0 ? MarkdownMappingPrecision.Unknown
            : unknown ? MarkdownMappingPrecision.Partial : atomic ? MarkdownMappingPrecision.CoveringTokens : MarkdownMappingPrecision.Exact);

        void Append(SourceRange range)
        {
            if (origins.Count != 0 && origins[origins.Count - 1] is var last && last.Source.Matches(range.Source)
                && last.Span.End == range.Span.Start)
                origins[origins.Count - 1] = new SourceRange(range.Source, new SourceSpan(last.Span.Start, range.Span.End - last.Span.Start));
            else
                origins.Add(range);
        }
    }
}

public sealed class SourceEdit
{
    public SourceEdit(SourceRange target, string expectedText, string replacement)
    {
        Target = target ?? throw new ArgumentNullException(nameof(target));
        ExpectedText = expectedText ?? throw new ArgumentNullException(nameof(expectedText));
        Replacement = replacement ?? throw new ArgumentNullException(nameof(replacement));
        if (!target.Source.IsBoundary(target.Span.Start) || !target.Source.IsBoundary(target.Span.End)
            || ContentHash.InvalidUnicode(replacement, CancellationToken.None) >= 0)
            throw new ArgumentException("An edit must preserve Unicode scalar boundaries.", nameof(target));
        if (target.Span.Length != expectedText.Length || string.CompareOrdinal(target.Source.Text,
            target.Span.Start, expectedText, 0, expectedText.Length) != 0)
            throw new ArgumentException("Expected text differs from the target snapshot.", nameof(expectedText));
    }
    public SourceRange Target { get; }
    public string ExpectedText { get; }
    public string Replacement { get; }
    public bool IsApplicable(SourceSnapshot current) => Target.Source.Matches(current)
        && Target.Span.End <= current.Text.Length && string.CompareOrdinal(current.Text,
            Target.Span.Start, ExpectedText, 0, ExpectedText.Length) == 0;
}
