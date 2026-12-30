using System;
#if !NETSTANDARD2_0
using System.Buffers;
#endif
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Syntamark;

public enum MarkdownFrontMatterRecovery { None, TreatAsBody }
public enum MarkdownInputKind { Document, Body }

public static class SyntamarkInfo
{
    public const string ParserVersion = "4.1.0";
}

public static class MarkdownProfile
{
    public const string CommonMark = "commonmark/0.31.2";
    public const string Documentation = "syntamark/4";
}

[Flags]
public enum MarkdownFeatures
{
    None = 0,
    Tables = 1,
    TaskLists = 2,
    Strikethrough = 4,
    Autolinks = 8,
    GitHubAlerts = 16,
    Footnotes = 32,
    Directives = 64,
    Math = 128,
    FrontMatter = 256,
    All = Tables | TaskLists | Strikethrough | Autolinks | GitHubAlerts | Footnotes | Directives | Math | FrontMatter,
}

public sealed class MarkdownParseOptions
{
    public MarkdownParseOptions(int maxInputUtf16 = 1048576, int maxOutputItems = 131072,
        int maxNestingDepth = ParserLimits.MaxNestingDepth, int maxScanUnits = 16777216,
        string profileId = MarkdownProfile.CommonMark, int optionsSchemaVersion = 1, MarkdownFeatures? features = null)
        : this(MarkdownFrontMatterRecovery.None, maxInputUtf16, maxOutputItems, maxNestingDepth, maxScanUnits,
            profileId, optionsSchemaVersion, features)
    {
    }

    public MarkdownParseOptions(MarkdownFrontMatterRecovery frontMatterRecovery, int maxInputUtf16 = 1048576, int maxOutputItems = 131072,
        int maxNestingDepth = ParserLimits.MaxNestingDepth, int maxScanUnits = 16777216,
        string profileId = MarkdownProfile.CommonMark, int optionsSchemaVersion = 1, MarkdownFeatures? features = null)
        : this(MarkdownInputKind.Document, frontMatterRecovery, maxInputUtf16, maxOutputItems, maxNestingDepth, maxScanUnits,
            profileId, optionsSchemaVersion, features)
    {
    }

    public MarkdownParseOptions(MarkdownInputKind inputKind, MarkdownFrontMatterRecovery frontMatterRecovery = MarkdownFrontMatterRecovery.None,
        int maxInputUtf16 = 1048576, int maxOutputItems = 131072, int maxNestingDepth = ParserLimits.MaxNestingDepth, int maxScanUnits = 16777216,
        string profileId = MarkdownProfile.CommonMark, int optionsSchemaVersion = 1, MarkdownFeatures? features = null)
    {
        if (inputKind is not (MarkdownInputKind.Document or MarkdownInputKind.Body))
            throw new ArgumentOutOfRangeException(nameof(inputKind));
        if (frontMatterRecovery is not (MarkdownFrontMatterRecovery.None or MarkdownFrontMatterRecovery.TreatAsBody))
            throw new ArgumentOutOfRangeException(nameof(frontMatterRecovery));
        if (maxInputUtf16 < 1 || maxOutputItems < 1 || maxNestingDepth < 1 || maxScanUnits < 1)
            throw new ArgumentOutOfRangeException(nameof(maxInputUtf16), "Resource limits must be positive integers.");
        if (maxNestingDepth > ParserLimits.MaxNestingDepth)
            throw new ArgumentOutOfRangeException(nameof(maxNestingDepth));
        if (profileId is not (MarkdownProfile.CommonMark or MarkdownProfile.Documentation) || optionsSchemaVersion != 1)
            throw new ArgumentException("Unknown Markdown profile or options schema.");
        Features = features ?? (profileId == MarkdownProfile.Documentation ? MarkdownFeatures.All : MarkdownFeatures.None);
        if ((Features & ~MarkdownFeatures.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(features));
        MaxInputUtf16 = maxInputUtf16;
        MaxOutputItems = maxOutputItems;
        MaxNestingDepth = maxNestingDepth;
        MaxScanUnits = maxScanUnits;
        ProfileId = Features == MarkdownFeatures.None ? profileId : MarkdownProfile.Documentation;
        OptionsSchemaVersion = optionsSchemaVersion;
        FrontMatterRecovery = frontMatterRecovery;
        InputKind = inputKind;
    }
    private readonly List<string>? externalLabels;
    public IReadOnlyCollection<string>? ExternalFootnoteLabels
    {
        get => externalLabels?.AsReadOnly();
        init
        {
            if (value is not { Count: > 0 })
                return;
            var labels = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var label in value)
            {
                if (string.IsNullOrEmpty(label) || ContentHash.InvalidUnicode(label, CancellationToken.None) >= 0)
                    throw new ArgumentException("Expected nonempty Unicode footnote labels.", nameof(ExternalFootnoteLabels));
                labels.Add(label);
            }
            externalLabels = new(labels);
        }
    }
    internal bool HasExternalLabel(string label) => externalLabels?.BinarySearch(label, StringComparer.Ordinal) >= 0;
    public int MaxInputUtf16 { get; }
    public int MaxOutputItems { get; }
    public int MaxNestingDepth { get; }
    public int MaxScanUnits { get; }
    public string ProfileId { get; }
    public MarkdownFeatures Features { get; }
    internal System.Collections.Generic.IReadOnlyList<MarkdownCapability> Capabilities => field ??= Freeze.Owned(new[]
    {
        new MarkdownCapability("markdownSyntax", MarkdownFeatureState.Supported),
        new MarkdownCapability("frontmatterSyntax", Has(MarkdownFeatures.FrontMatter) ? MarkdownFeatureState.Supported : MarkdownFeatureState.Unsupported),
        new MarkdownCapability("footnotes", HasFootnotes ? MarkdownFeatureState.Supported : MarkdownFeatureState.Unsupported),
        new MarkdownCapability("decodedSourceMapping", MarkdownFeatureState.Partial),
        new MarkdownCapability("rawHtmlMdxProjection", MarkdownFeatureState.Unsupported),
        new MarkdownCapability("siteResolution", MarkdownFeatureState.Unsupported),
    });
    internal bool Has(MarkdownFeatures features) => (Features & features) != 0;
    internal bool HasFootnotes => Has(MarkdownFeatures.Footnotes);
    public int OptionsSchemaVersion { get; }
    public MarkdownFrontMatterRecovery FrontMatterRecovery { get; }
    public MarkdownInputKind InputKind { get; }
    public string Hash
    {
        get
        {
            var cached = Volatile.Read(ref field);
            if (cached is not null)
                return cached;
            var recovery = InputKind == MarkdownInputKind.Document && FrontMatterRecovery == MarkdownFrontMatterRecovery.TreatAsBody && Has(MarkdownFeatures.FrontMatter)
                ? "\"frontMatterRecovery\":\"treatAsBody\"," : "";
            var input = InputKind == MarkdownInputKind.Body ? "\"inputKind\":\"body\"," : "";
            var computed = ContentHash.Compute("{\"features\":" + ((int)Features).ToString(CultureInfo.InvariantCulture)
                + "," + recovery + input + "\"maxInputUtf16\":" + MaxInputUtf16.ToString(CultureInfo.InvariantCulture)
                + ",\"maxNestingDepth\":" + MaxNestingDepth.ToString(CultureInfo.InvariantCulture)
                + ",\"maxOutputItems\":" + MaxOutputItems.ToString(CultureInfo.InvariantCulture)
                + ",\"maxScanUnits\":" + MaxScanUnits.ToString(CultureInfo.InvariantCulture)
                + ",\"optionsSchemaVersion\":" + OptionsSchemaVersion.ToString(CultureInfo.InvariantCulture)
                + ",\"profileId\":\"" + ProfileId + "\"}");
            if (externalLabels is not null)
            {
                var key = new StringBuilder(computed);
                foreach (var label in externalLabels)
                    key.Append(label.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(label);
                computed = ContentHash.Compute(key.ToString());
            }
            return Interlocked.CompareExchange(ref field, computed, null) ?? computed;
        }
    }
}

internal static class ContentHash
{
    internal static string Compute(string text)
    {
#if NETSTANDARD2_0
        using var hash = SHA256.Create();
        var bytes = hash.ComputeHash(new UTF8Encoding(false, true).GetBytes(text));
        var result = new StringBuilder(64);
        foreach (var value in bytes)
            result.Append(value.ToString("x2", CultureInfo.InvariantCulture));
        return result.ToString();
#else
        byte[]? rented = null;
        Span<byte> utf8 = text.Length <= 512 / 3 ? stackalloc byte[512]
            : rented = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetByteCount(text));
        try
        {
            var length = Encoding.UTF8.GetBytes(text, utf8);
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(utf8[..length], digest);
            return Convert.ToHexStringLower(digest);
        }
        finally
        {
            if (rented is not null)
                ArrayPool<byte>.Shared.Return(rented);
        }
#endif
    }
    internal static int InvalidUnicode(TextSlice text, CancellationToken cancellationToken, int? length = null)
    {
        var count = length ?? text.Length;
#if !NETSTANDARD2_0
        if (text.IsContiguous)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var span = text.Span.Slice(0, count);
            for (var start = 0; start < span.Length;)
            {
                var next = span.Slice(start).IndexOfAnyInRange('\uD800', '\uDFFF');
                if (next < 0)
                    break;
                start += next;
                if (start + 1 >= span.Length || !char.IsSurrogatePair(span[start], span[start + 1]))
                    return start;
                start += 2;
                cancellationToken.ThrowIfCancellationRequested();
            }
            return -1;
        }
#endif
        for (var i = 0; i < count; i++)
        {
            if ((i & 127) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (char.IsHighSurrogate(text[i]))
            {
                if (i + 1 >= count || !char.IsLowSurrogate(text[i + 1]))
                    return i;
                i++;
            }
            else if (char.IsLowSurrogate(text[i]))
                return i;
        }
        return -1;
    }
}

internal sealed class ResourceLimit(string reason) : Exception(reason)
{
    internal string Reason { get; } = reason;
}

internal sealed class ParseContext(MarkdownParseOptions options, CancellationToken cancellationToken)
{
    private long remainingScanUnits = options.MaxScanUnits;
    private int outputItems;
    internal MarkdownParseOptions Options { get; } = options;
    internal CancellationToken CancellationToken { get; } = cancellationToken;
    internal bool CaptureUnsupportedSyntax { get; set; }
    internal System.Collections.Generic.List<MarkdownLink> Definitions { get; } = new();
    internal MarkdownFrontMatterEnvelope? Header { get; set; }
    internal MarkdownFootnoteState? ActiveFootnotes { get; private set; }
    internal MarkdownFootnoteState Footnotes => ActiveFootnotes ??= new();
    internal MarkdownAnalysisParts Parts { get; init; } = MarkdownAnalysisParts.All;
    internal bool Wants(MarkdownAnalysisParts parts) => (Parts & parts) != 0;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void Scan(long units = 1)
    {
        CancellationToken.ThrowIfCancellationRequested();
        if ((ulong)units > (ulong)remainingScanUnits)
        {
            if (units < 0)
                throw new ArgumentOutOfRangeException(nameof(units));
            throw new ResourceLimit("scan");
        }
        remainingScanUnits -= units;
    }
    internal string Inspect(string value)
    {
        Scan(value.Length);
        return value;
    }
    internal void Depth(int depth)
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (depth > Options.MaxNestingDepth)
            throw new ResourceLimit("depth");
    }
    internal void Emit(int count = 1)
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (count > Options.MaxOutputItems - 1 - outputItems)
            throw new ResourceLimit("output");
        outputItems += count;
    }
}
