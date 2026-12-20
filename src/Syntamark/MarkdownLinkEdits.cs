using System;
using System.Globalization;
using System.Text;
using System.Threading;

namespace Syntamark;

public enum MarkdownLinkEditFailure
{
    None, SnapshotMismatch, AnalysisIncomplete, LinksUnavailable, LinkNotFound,
    UnresolvedReference, UnknownDestinationRange, UnsupportedLinkKind, UnsupportedProfile,
    EmptyDestination, InvalidDestination,
}

public static class MarkdownLinkEdits
{
    public static bool TryCreateDestinationEdit(SourceSnapshot source, MarkdownAnalysisResult analysis,
        int linkIndex, string destination, out SourceEdit? edit, out MarkdownLinkEditFailure failure,
        CancellationToken cancellationToken = default)
    {
        if (source is null)
            throw new ArgumentNullException(nameof(source));
        if (analysis is null)
            throw new ArgumentNullException(nameof(analysis));
        if (destination is null)
            throw new ArgumentNullException(nameof(destination));
        cancellationToken.ThrowIfCancellationRequested();
        edit = null;
        failure = ValidateAnalysis(source, analysis.SourceId, analysis.SourceVersion, analysis.TextHash,
            analysis.ParserVersion, analysis.Status, analysis.GetAvailability(MarkdownAnalysisParts.Links));
        if (failure != MarkdownLinkEditFailure.None)
            return false;
        if (linkIndex < 0 || linkIndex >= analysis.Links!.Count)
        {
            failure = MarkdownLinkEditFailure.LinkNotFound;
            return false;
        }
        var link = analysis.Links[linkIndex];
        return TryCreate(source, analysis.ProfileId, link.Kind, link.Resolution, link.TargetRawSpan,
            destination, out edit, out failure, cancellationToken);
    }

    internal static MarkdownLinkEditFailure ValidateAnalysis(SourceSnapshot source, string sourceId,
        string? sourceVersion, string? textHash, string parserVersion, MarkdownParseStatus status,
        MarkdownAnalysisAvailability linksAvailability)
    {
        if (source.SourceId != sourceId || source.Version != sourceVersion || source.TextHash != textHash
            || parserVersion != SyntamarkInfo.ParserVersion)
            return MarkdownLinkEditFailure.SnapshotMismatch;
        if (status != MarkdownParseStatus.Complete)
            return MarkdownLinkEditFailure.AnalysisIncomplete;
        return linksAvailability == MarkdownAnalysisAvailability.Complete
            ? MarkdownLinkEditFailure.None : MarkdownLinkEditFailure.LinksUnavailable;
    }

    internal static bool TryCreate(SourceSnapshot source, string profileId, MarkdownLinkKind kind,
        MarkdownLinkResolution resolution, SourceSpan? target, string destination, out SourceEdit? edit,
        out MarkdownLinkEditFailure failure, CancellationToken cancellationToken)
    {
        edit = null;
        failure = MarkdownLinkEditFailure.None;
        if (profileId is not (MarkdownProfile.CommonMark or MarkdownProfile.Documentation))
            failure = MarkdownLinkEditFailure.UnsupportedProfile;
        else if (resolution == MarkdownLinkResolution.UnresolvedReference)
            failure = MarkdownLinkEditFailure.UnresolvedReference;
        else if (kind is not (MarkdownLinkKind.Inline or MarkdownLinkKind.ReferenceUse or MarkdownLinkKind.ReferenceDefinition))
            failure = MarkdownLinkEditFailure.UnsupportedLinkKind;
        else if (target is not { } span || span.End > source.Text.Length
            || !source.IsBoundary(span.Start) || !source.IsBoundary(span.End))
            failure = MarkdownLinkEditFailure.UnknownDestinationRange;
        else if (destination.Length == 0)
            failure = MarkdownLinkEditFailure.EmptyDestination;
        else if (ContentHash.InvalidUnicode(destination, cancellationToken) >= 0)
            failure = MarkdownLinkEditFailure.InvalidDestination;
        if (failure != MarkdownLinkEditFailure.None)
            return false;

        var replacement = new StringBuilder(destination.Length);
        for (var index = 0; index < destination.Length; index++)
        {
            if ((index & 127) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var value = destination[index];
            if (char.IsControl(value))
            {
                failure = MarkdownLinkEditFailure.InvalidDestination;
                return false;
            }
            if (value is '&' or '\\' or '(' or ')' or '<' or '>' or '"' or '\'' or '`' or '[' or ']' or '|'
                || char.IsWhiteSpace(value))
                replacement.Append("&#").Append(((int)value).ToString(CultureInfo.InvariantCulture)).Append(';');
            else
                replacement.Append(value);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var range = target!.Value;
        edit = new SourceEdit(new SourceRange(source, range),
            source.Text.Substring(range.Start, range.Length), replacement.ToString());
        return true;
    }
}
