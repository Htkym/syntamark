using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Syntamark;

public readonly record struct MarkdownLinePosition(int Line, int Column);

internal static class Freeze
{
    internal static IReadOnlyList<T> Copy<T>(IEnumerable<T> values)
    {
        if (values is Snapshot<T> snapshot)
            return snapshot;
        if (values is ICollection<T> { Count: 0 })
            return Empty<T>();
        var copy = values.ToArray();
        return Owned(copy);
    }

    internal static IReadOnlyList<T> Owned<T>(IReadOnlyList<T> values) => values switch
    {
        { Count: 0 } => Empty<T>(),
        List<T> list => list.AsReadOnly(),
        T[] array => Owned(array),
        _ => values,
    };

    internal static IReadOnlyList<T> Empty<T>() => EmptyCache<T>.Value;

    internal static IReadOnlyList<T> Owned<T>(T[] values) => values.Length == 0 ? Empty<T>() : new Snapshot<T>(values);

    private sealed class Snapshot<T>(T[] values) : ReadOnlyCollection<T>(values)
    {
    }

    private static class EmptyCache<T>
    {
        internal static readonly IReadOnlyList<T> Value = new Snapshot<T>(Array.Empty<T>());
    }
}

public enum MarkdownParseStatus { Complete, Partial, Failed }
public enum MarkdownCoverageState { Complete, Partial, Unknown }
public enum MarkdownFeatureState { Supported, Unsupported, Partial }
public enum MarkdownSegmentKind { Linear, Atomic, Unknown }
public enum MarkdownMappingPrecision { Exact, CoveringTokens, Partial, Unknown }
public enum MarkdownFrontMatterState { Absent, Parsed, Empty, Invalid, Unterminated, Unknown }
public enum MarkdownYamlKind { Mapping, Sequence, Scalar }
public enum MarkdownLinkKind { Inline, Autolink, ReferenceUse, ReferenceDefinition }
public enum MarkdownLinkResolution { Inline, ResolvedReference, UnresolvedReference }
public enum MarkdownDiagnosticSeverity { Information, Warning, Error }

public readonly record struct MarkdownSourceSegment(SourceSpan DecodedSpan, SourceSpan? RawSpan, MarkdownSegmentKind Kind);

public sealed class MarkdownMappingResult
{
    internal MarkdownMappingResult(IReadOnlyList<SourceSpan> rawFragments, MarkdownMappingPrecision precision)
    {
        RawFragments = Freeze.Owned(rawFragments);
        Precision = precision;
    }
    internal static MarkdownMappingResult CreateOwned(SourceSpan[] rawFragments, MarkdownMappingPrecision precision) =>
        new(Freeze.Owned(rawFragments), precision);
    public IReadOnlyList<SourceSpan> RawFragments { get; }
    public MarkdownMappingPrecision Precision { get; }
}

public sealed class MarkdownTextProjection
{
    private readonly IReadOnlyList<MarkdownSourceSegment>? segments;
    private readonly MarkdownSourceSegment single;

    public MarkdownMappingResult Map(SourceSpan decodedSpan) => MarkdownSourceMapping.Map(this, decodedSpan);

    internal TextSlice Value { get; }
    internal MarkdownTextProjection(string? text, IReadOnlyList<MarkdownSourceSegment> sourceSegments)
    {
        Value = text is null ? default : (TextSlice)text;
        if (sourceSegments.Count == 1)
            single = sourceSegments[0];
        else
            segments = Freeze.Owned(sourceSegments);
    }

    internal MarkdownTextProjection(TextSlice text, SourceSpan span, MarkdownSegmentKind kind)
    {
        Value = text;
        single = new MarkdownSourceSegment(new SourceSpan(0, text.Length), span, kind);
    }

    internal static MarkdownTextProjection CreateOwned(string? text, MarkdownSourceSegment[] sourceSegments) =>
        new(text, Freeze.Owned(sourceSegments));

    public string? Text => Value.Missing ? null : field ??= Value.ToString();
    public IReadOnlyList<MarkdownSourceSegment> SourceSegments => segments ?? (field ??= Freeze.Owned(new[] { single }));
    internal MarkdownTextProjection Verify(TextSlice raw)
    {
        MarkdownSourceSegment[]? corrected = null;
        for (var i = 0; i < Count; i++)
        {
            var segment = Segment(i);
            if (segment.Kind == MarkdownSegmentKind.Linear && segment.RawSpan is { } span &&
                !raw.Matches(span, Value, segment.DecodedSpan))
            {
                corrected ??= SourceSegments.ToArray();
                corrected[i] = segment with { Kind = MarkdownSegmentKind.Atomic };
            }
        }
        return corrected is null ? this : CreateOwned(Text, corrected);
    }

    internal int Count => segments?.Count ?? 1;
    internal MarkdownSourceSegment Segment(int index) => segments is null ? single : segments[index];
}

public sealed class MarkdownFrontMatter
{
    internal MarkdownFrontMatter(MarkdownFrontMatterState state, SourceSpan? openingSpan, SourceSpan? yamlSpan, SourceSpan? closingSpan, YamlNode? root)
        : this(state, openingSpan, yamlSpan, closingSpan, root, null, null)
    {
    }

    internal MarkdownFrontMatter(MarkdownFrontMatterState state, SourceSpan? openingSpan, SourceSpan? yamlSpan, SourceSpan? closingSpan,
        YamlNode? root, SourceSpan? failureSpan, int? failureLine)
    {
        State = state;
        OpeningSpan = openingSpan;
        YamlSpan = yamlSpan;
        ClosingSpan = closingSpan;
        Root = root;
        FailureSpan = failureSpan;
        FailureLine = failureLine;
    }
    public MarkdownFrontMatterState State { get; }
    public SourceSpan? OpeningSpan { get; }
    public SourceSpan? YamlSpan { get; }
    public SourceSpan? ClosingSpan { get; }
    public YamlNode? Root { get; }
    public YamlDocument? YamlSyntax { get; init; }
    public SourceSpan? FailureSpan { get; }
    public int? FailureLine { get; }
}

public sealed class MarkdownHeading
{
    public string SectionLocalKey { get; internal set; } = "preamble";
    internal MarkdownHeading(string localKey, int rawLevel, MarkdownTextProjection text, SourceSpan rawSpan, SourceSpan? textRawSpan, string anchor)
    {
        LocalKey = localKey;
        RawLevel = rawLevel;
        Text = text;
        RawSpan = rawSpan;
        TextRawSpan = textRawSpan;
        Slug = anchor;
    }
    public string LocalKey { get; }
    public int RawLevel { get; }
    public MarkdownTextProjection Text { get; }
    public SourceSpan RawSpan { get; }
    public SourceSpan? TextRawSpan { get; }
    public string Slug { get; }
}

public sealed class MarkdownSection
{
    internal MarkdownSection(string localKey, string? parentLocalKey, string? headingLocalKey, SourceSpan? directBodySpan, SourceSpan? subtreeSpan)
    {
        LocalKey = localKey;
        ParentLocalKey = parentLocalKey;
        HeadingLocalKey = headingLocalKey;
        DirectBodySpan = directBodySpan;
        SubtreeSpan = subtreeSpan;
    }
    public string LocalKey { get; }
    public string? ParentLocalKey { get; }
    public string? HeadingLocalKey { get; }
    public SourceSpan? DirectBodySpan { get; }
    public SourceSpan? SubtreeSpan { get; }
}

public sealed class MarkdownLink
{
    public string SectionLocalKey { get; internal set; } = "preamble";
    internal MarkdownLink(MarkdownLinkKind kind, MarkdownLinkResolution resolution, bool image, SourceSpan rawSpan, MarkdownTextProjection label, string? target, string? title, SourceSpan? targetRawSpan, string? referenceLabel)
    {
        Kind = kind;
        Resolution = resolution;
        Image = image;
        RawSpan = rawSpan;
        Label = label;
        Target = target;
        Title = title;
        TargetRawSpan = targetRawSpan;
        ReferenceLabel = referenceLabel;
    }
    public MarkdownLinkKind Kind { get; }
    public MarkdownLinkResolution Resolution { get; }
    public bool Image { get; }
    public SourceSpan RawSpan { get; }
    public MarkdownTextProjection Label { get; internal set; }
    public string? Target { get; }
    public string? Title { get; }
    public SourceSpan? TargetRawSpan { get; }
    public string? ReferenceLabel { get; }
}

public sealed class MarkdownFence
{
    public string SectionLocalKey { get; internal set; } = "preamble";
    internal MarkdownFence(SourceSpan rawSpan, SourceSpan openingMarkerSpan, SourceSpan? infoSpan, SourceSpan contentSpan, SourceSpan? closingMarkerSpan, bool closed, string? info, MarkdownTextProjection content)
    {
        RawSpan = rawSpan;
        OpeningMarkerSpan = openingMarkerSpan;
        InfoSpan = infoSpan;
        ContentSpan = contentSpan;
        ClosingMarkerSpan = closingMarkerSpan;
        Closed = closed;
        Info = info;
        Content = content;
    }
    public SourceSpan RawSpan { get; }
    public SourceSpan OpeningMarkerSpan { get; }
    public SourceSpan? InfoSpan { get; }
    public SourceSpan ContentSpan { get; }
    public SourceSpan? ClosingMarkerSpan { get; }
    public bool Closed { get; }
    public string? Info { get; }
    public MarkdownTextProjection Content { get; }
    public MarkdownMappingResult MapContentSpan(SourceSpan contentSpan) => Content.Map(contentSpan);
}

public sealed class MarkdownTextRegion
{
    public string SectionLocalKey { get; internal set; } = "preamble";
    internal MarkdownTextRegion(string kind, SourceSpan? rawSpan, MarkdownTextProjection content)
    {
        Kind = kind;
        RawSpan = rawSpan;
        Content = content;
    }
    public string Kind { get; }
    public SourceSpan? RawSpan { get; }
    public MarkdownTextProjection Content { get; }
}

public sealed class MarkdownDiagnostic
{
    internal MarkdownDiagnostic(string id, MarkdownDiagnosticSeverity severity, string message, SourceSpan? rawSpan, string origin, string reason)
    {
        Id = id;
        Severity = severity;
        Message = message;
        RawSpan = rawSpan;
        Origin = origin;
        Reason = reason;
    }
    public string Id { get; }
    public MarkdownDiagnosticSeverity Severity { get; }
    public string Message { get; }
    public SourceSpan? RawSpan { get; }
    public string Origin { get; }
    public string Reason { get; }
}

public sealed class MarkdownCapability
{
    internal MarkdownCapability(string feature, MarkdownFeatureState state)
    {
        Feature = feature;
        State = state;
    }
    public string Feature { get; }
    public MarkdownFeatureState State { get; }
}

public sealed class MarkdownCoverage
{
    internal MarkdownCoverage(MarkdownCoverageState rawPositions, MarkdownCoverageState decodedMapping, IReadOnlyList<MarkdownTextRegion> unprojectedRegions, IReadOnlyList<string> reasons)
    {
        RawPositions = rawPositions;
        DecodedMapping = decodedMapping;
        UnprojectedRegions = Freeze.Owned(unprojectedRegions);
        Reasons = Freeze.Owned(reasons);
    }
    public MarkdownCoverageState RawPositions { get; }
    public MarkdownCoverageState DecodedMapping { get; }
    public IReadOnlyList<MarkdownTextRegion> UnprojectedRegions { get; }
    public IReadOnlyList<string> Reasons { get; }
}

/// <summary>Immutable facts. All raw positions include any BOM, front matter and original line endings.</summary>
public sealed partial class MarkdownDocument
{
    internal MarkdownDocument(TextSlice rawText, string scopeId, string sourceId, string? sourceVersion, string parserVersion, string optionsHash, MarkdownParseStatus status, SourceSpan? bodySpan, MarkdownFrontMatter frontMatter, IReadOnlyList<MarkdownHeading> headings, IReadOnlyList<MarkdownSection> sections, IReadOnlyList<MarkdownLink> links, IReadOnlyList<MarkdownFence> fences, IReadOnlyList<MarkdownTextRegion> textRegions, IReadOnlyList<MarkdownDiagnostic> diagnostics, IReadOnlyList<MarkdownCapability> capabilities, MarkdownCoverage coverage, string contractVersion, string profileId)
    {
        Source = rawText;
        ScopeId = scopeId;
        SourceId = sourceId;
        SourceVersion = sourceVersion;
        ParserVersion = parserVersion;
        OptionsHash = optionsHash;
        Status = status;
        BodySpan = bodySpan;
        FrontMatter = frontMatter;
        Headings = Freeze.Owned(headings);
        Sections = Freeze.Owned(sections);
        Links = Freeze.Owned(links);
        Fences = Freeze.Owned(fences);
        TextRegions = Freeze.Owned(textRegions);
        Diagnostics = Freeze.Owned(diagnostics);
        Capabilities = Freeze.Owned(capabilities);
        Coverage = coverage;
        ContractVersion = contractVersion;
        ProfileId = profileId;
    }
    internal TextSlice Source { get; }
    public string RawText => field ??= Source.ToString();
    public string ScopeId { get; }
    public string SourceId { get; }
    public string? SourceVersion { get; }
    public string ContractVersion { get; }
    public string ProfileId { get; }
    public string YamlProfileId => "native-yaml/1";
    public string ParserVersion { get; }
    public string OptionsHash { get; }
    internal bool HeaderOnly { get; init; }
    public string? TextHash => HeaderOnly || Status == MarkdownParseStatus.Failed ? null : field ??= ContentHash.Compute(RawText);
    public MarkdownFeatures Features { get; internal init; }
    internal MarkdownSyntaxNode? SyntaxRoot { get; init; }
    public IReadOnlyList<MarkdownCodeSpanFact> CodeSpans { get; init; } = [];
    public IReadOnlyList<MarkdownDirectiveSyntax> Directives { get; init; } = [];
    public MarkdownLinePosition GetLinePosition(int rawOffset) =>
        Coordinates.GetLinePosition(rawOffset > 0 && rawOffset < RawText.Length && RawText[rawOffset - 1] == '\r' && RawText[rawOffset] == '\n'
            ? rawOffset + 1 : rawOffset);
    public TextCoordinateIndex Coordinates => field ??= new TextCoordinateIndex(RawText);

    public MarkdownHeading? ResolveAnchor(string fragment)
    {
        if (fragment is null)
            throw new ArgumentNullException(nameof(fragment));
        if (!fragment.StartsWith("#", StringComparison.Ordinal))
            return null;
        var slug = Uri.UnescapeDataString(fragment.Substring(1));
        foreach (var heading in Headings)
            if (heading.Slug == slug)
                return heading;
        return null;
    }
    public MarkdownParseStatus Status { get; }
    public SourceSpan? BodySpan { get; }
    public MarkdownFrontMatter FrontMatter { get; }
    public IReadOnlyList<MarkdownHeading> Headings { get; }
    public IReadOnlyList<MarkdownSection> Sections { get; }
    public IReadOnlyList<MarkdownLink> Links { get; }
    public IReadOnlyList<MarkdownFence> Fences { get; }
    public IReadOnlyList<MarkdownTextRegion> TextRegions { get; }
    public IReadOnlyList<MarkdownDiagnostic> Diagnostics { get; }
    public IReadOnlyList<MarkdownCapability> Capabilities { get; }
    public MarkdownCoverage Coverage { get; }
}

/// <summary>Inline code with its delimiter-inclusive envelope, untrimmed content bounds and normalized value.</summary>
public sealed record MarkdownCodeSpanFact(SourceSpan RawSpan, SourceSpan ContentSpan, string Code, string SectionLocalKey);
