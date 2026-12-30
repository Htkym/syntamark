using System;
using System.Collections.Generic;
using System.Threading;

namespace Syntamark;

internal readonly record struct MarkdownFrontMatterEnvelope(
    SourceSpan? Opening, SourceSpan? Yaml, SourceSpan? Closing, SourceSpan? Body, int FailureLine);

public enum MarkdownFrontMatterScanState { Absent, Closed, Unterminated, Unknown }

public sealed class MarkdownFrontMatterScanResult
{
    internal MarkdownFrontMatterScanResult(int rawLength, MarkdownParseOptions options, MarkdownParseStatus status,
        MarkdownFrontMatterScanState state, MarkdownFrontMatterEnvelope? envelope, MarkdownDiagnostic? diagnostic)
    {
        ParserVersion = SyntamarkInfo.ParserVersion;
        ProfileId = options.ProfileId;
        OptionsHash = options.Hash;
        Status = status;
        State = state;
        OpeningSpan = envelope?.Opening;
        YamlSpan = envelope?.Yaml;
        ClosingSpan = envelope?.Closing;
        BodySpan = envelope?.Body;
        HeaderSpan = envelope.HasValue ? new SourceSpan(0, envelope.Value.Body?.Start ?? rawLength) : null;
        FailureSpan = state == MarkdownFrontMatterScanState.Unterminated ? new SourceSpan(rawLength, 0) : null;
        FailureLine = state == MarkdownFrontMatterScanState.Unterminated ? envelope?.FailureLine : null;
        Diagnostics = diagnostic is null ? Freeze.Empty<MarkdownDiagnostic>() : Freeze.Owned(new[] { diagnostic });
    }

    public string ContractVersion => "frontmatter-scan/1";
    public string ParserVersion { get; }
    public string ProfileId { get; }
    public string OptionsHash { get; }
    public MarkdownParseStatus Status { get; }
    public MarkdownFrontMatterScanState State { get; }
    public SourceSpan? OpeningSpan { get; }
    public SourceSpan? YamlSpan { get; }
    public SourceSpan? ClosingSpan { get; }
    public SourceSpan? BodySpan { get; }
    public SourceSpan? HeaderSpan { get; }
    public SourceSpan? FailureSpan { get; }
    public int? FailureLine { get; }
    public IReadOnlyList<MarkdownDiagnostic> Diagnostics { get; }
}

internal static class MarkdownFrontMatterScan
{
    internal static MarkdownFrontMatterEnvelope Scan(TextSlice raw, CancellationToken cancellationToken, ParseContext? context = null)
        => ScanCore(raw, cancellationToken, context, null);

    internal static MarkdownFrontMatterScanResult AnalyzeHeader(TextSlice raw, MarkdownParseOptions options, CancellationToken cancellationToken)
    {
        if (options is null)
            throw new ArgumentNullException(nameof(options));
        if (options.InputKind != MarkdownInputKind.Document)
            throw new ArgumentException("Front matter scanning requires document input.", nameof(options));
        cancellationToken.ThrowIfCancellationRequested();
        var context = new ParseContext(options, cancellationToken);
        try
        {
            var envelope = !options.Has(MarkdownFeatures.FrontMatter)
                ? new MarkdownFrontMatterEnvelope(null, null, null, new SourceSpan(0, raw.Length), 1)
                : ScanCore(raw, cancellationToken, context, options.MaxInputUtf16);
            var headerLength = envelope.Body?.Start ?? raw.Length;
            context.Scan(headerLength);
            var invalid = ContentHash.InvalidUnicode(raw, cancellationToken, headerLength);
            if (invalid >= 0)
                return Finish(MarkdownParseStatus.Failed, MarkdownFrontMatterScanState.Unknown, null,
                    new MarkdownDiagnostic("LMD001", MarkdownDiagnosticSeverity.Error, "Front matter prefix contains an unpaired surrogate.",
                        new SourceSpan(invalid, 1), "input", "invalidUnicode"));
            var state = !envelope.Opening.HasValue ? MarkdownFrontMatterScanState.Absent
                : envelope.Closing.HasValue ? MarkdownFrontMatterScanState.Closed : MarkdownFrontMatterScanState.Unterminated;
            var diagnostic = state == MarkdownFrontMatterScanState.Unterminated
                ? new MarkdownDiagnostic("LMD004", MarkdownDiagnosticSeverity.Warning, "Frontmatter has no closing delimiter.",
                    envelope.Opening, "frontmatter", "unterminated") : null;
            return Finish(diagnostic is null ? MarkdownParseStatus.Complete : MarkdownParseStatus.Partial,
                state, envelope, diagnostic);
        }
        catch (ResourceLimit limit)
        {
            var input = limit.Reason == "input";
            return Finish(input ? MarkdownParseStatus.Failed : MarkdownParseStatus.Partial,
                MarkdownFrontMatterScanState.Unknown, null, new MarkdownDiagnostic(input ? "LMD002" : "LMD003",
                    input ? MarkdownDiagnosticSeverity.Error : MarkdownDiagnosticSeverity.Warning,
                    input ? "Front matter prefix exceeds maxInputUtf16." : "Front matter scanning stopped at a resource limit.",
                    null, input ? "input" : "resource", limit.Reason));
        }

        MarkdownFrontMatterScanResult Finish(MarkdownParseStatus status, MarkdownFrontMatterScanState state,
            MarkdownFrontMatterEnvelope? envelope, MarkdownDiagnostic? diagnostic)
        {
            var result = new MarkdownFrontMatterScanResult(raw.Length, options, status, state, envelope, diagnostic);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
    }

    internal static MarkdownFrontMatterEnvelope ScanCore(TextSlice raw, CancellationToken cancellationToken, ParseContext? context,
        int? maxHeaderUtf16)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var first = raw.Length != 0 && raw[0] == '\uFEFF' ? 1 : 0;
        context?.Scan(first);
        if (!OpeningCandidate(first))
            return new MarkdownFrontMatterEnvelope(null, null, null, new SourceSpan(first, raw.Length - first), 1);
        var openingEnd = first + 3;
        HeaderBoundary(openingEnd);
        var opening = new SourceSpan(first, 3);
        var yamlStart = AfterBreak(openingEnd);
        var lineStart = yamlStart;
        var line = 2;
        while (lineStart < raw.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var end = LineEnd(lineStart);
            if (Marker(lineStart, end))
            {
                var bodyStart = AfterBreak(end);
                return new MarkdownFrontMatterEnvelope(opening, new SourceSpan(yamlStart, lineStart - yamlStart),
                    new SourceSpan(lineStart, 3), new SourceSpan(bodyStart, raw.Length - bodyStart), 1);
            }
            lineStart = AfterBreak(end);
            line++;
        }
        return new MarkdownFrontMatterEnvelope(opening, new SourceSpan(yamlStart, raw.Length - yamlStart), null, null, line);

        int LineEnd(int cursor)
        {
#if !NETSTANDARD2_0
            if (raw.IsContiguous)
            {
                var limit = Math.Min(maxHeaderUtf16 ?? raw.Length, raw.Length);
                var offset = raw.Span[cursor..limit].IndexOfAny('\r', '\n');
                context?.Scan(offset < 0 ? limit - cursor : offset + 1);
                if (offset >= 0)
                    return cursor + offset;
                HeaderBoundary(raw.Length);
                return raw.Length;
            }
#endif
            while (cursor < raw.Length)
            {
                HeaderBoundary(cursor + 1);
                if (context is not null)
                    context.Scan();
                else if ((cursor & 127) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                if (raw[cursor] is '\r' or '\n')
                    break;
                cursor++;
            }
            return cursor;
        }
        bool Marker(int start, int end)
        {
            if (end - start != 3)
                return false;
            context?.Scan(3);
            return raw[start] == '-' && raw[start + 1] == '-' && raw[start + 2] == '-';
        }
        int AfterBreak(int end)
        {
            if (end >= raw.Length)
                return end;
            HeaderBoundary(end + 1);
            context?.Scan();
            if (raw[end] != '\r' || end + 1 >= raw.Length)
                return end + 1;
            var hasLf = raw[end + 1] == '\n';
            if (!maxHeaderUtf16.HasValue || hasLf)
                context?.Scan();
            var next = end + (hasLf ? 2 : 1);
            HeaderBoundary(next);
            return next;
        }

        void HeaderBoundary(int end)
        {
            if (maxHeaderUtf16.HasValue && end > maxHeaderUtf16.Value)
                throw new ResourceLimit("input");
        }

        bool OpeningCandidate(int start)
        {
            for (var index = 0; index < 3; index++)
            {
                if (start + index >= raw.Length)
                    return false;
                context?.Scan();
                if (raw[start + index] != '-')
                    return false;
            }
            if (start + 3 == raw.Length)
                return true;
            context?.Scan();
            return raw[start + 3] is '\r' or '\n';
        }
    }
}
