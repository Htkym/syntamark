using System;
using System.Collections.Generic;
using System.Globalization;

namespace Syntamark;

[Flags]
public enum MarkdownAnalysisParts
{
    None = 0,
    FrontMatter = 1,
    Headings = 2,
    Sections = 4,
    Links = 8,
    Fences = 16,
    TextRegions = 32,
    Syntax = 64,
    UnsupportedSyntax = 128,
    CodeSpans = 256,
    Directives = 512,
    AllFacts = FrontMatter | Headings | Sections | Links | Fences | TextRegions | CodeSpans | Directives,
    All = AllFacts | Syntax,
}

public enum MarkdownAnalysisAvailability
{
    NotRequested,
    Complete,
    Partial,
    Unavailable,
}

public sealed class MarkdownAnalysisResult
{
    private readonly MarkdownDocument facts;

    internal MarkdownAnalysisResult(MarkdownDocument facts, MarkdownSyntaxNode? root, MarkdownAnalysisParts requestedParts,
        IReadOnlyList<MarkdownUnsupportedSyntaxCandidate> unsupportedSyntax)
    {
        if (facts is null)
            throw new ArgumentNullException(nameof(facts));
        Validate(requestedParts);
        this.facts = facts;
        Root = root;
        RequestedParts = requestedParts;
        UnsupportedSyntax = HasOutput(MarkdownAnalysisParts.UnsupportedSyntax) ? Freeze.Owned(unsupportedSyntax) : null;
    }

    public int AnalysisSchemaVersion => 1;
    public string RawText => facts.RawText;
    public string ScopeId => facts.ScopeId;
    public string SourceId => facts.SourceId;
    public string? SourceVersion => facts.SourceVersion;
    public string ParserVersion => facts.ParserVersion;
    public string ProfileId => facts.ProfileId;
    public string YamlProfileId => facts.YamlProfileId;
    public string ContractVersion => facts.ContractVersion;
    public string OptionsHash => facts.OptionsHash;
    public string? TextHash => facts.TextHash;
    public MarkdownParseStatus Status => facts.Status;
    public SourceSpan? BodySpan => facts.BodySpan;
    public IReadOnlyList<MarkdownDiagnostic> Diagnostics => facts.Diagnostics;
    public IReadOnlyList<MarkdownCapability> Capabilities => facts.Capabilities;
    public MarkdownCoverage Coverage => facts.Coverage;
    public MarkdownFrontMatter? FrontMatter => HasOutput(MarkdownAnalysisParts.FrontMatter) ? facts.FrontMatter : null;
    public IReadOnlyList<MarkdownHeading>? Headings => HasOutput(MarkdownAnalysisParts.Headings) ? facts.Headings : null;
    public IReadOnlyList<MarkdownSection>? Sections => HasOutput(MarkdownAnalysisParts.Sections) ? facts.Sections : null;
    public IReadOnlyList<MarkdownLink>? Links => HasOutput(MarkdownAnalysisParts.Links) ? facts.Links : null;
    public IReadOnlyList<MarkdownFence>? Fences => HasOutput(MarkdownAnalysisParts.Fences) ? facts.Fences : null;
    public IReadOnlyList<MarkdownTextRegion>? TextRegions => HasOutput(MarkdownAnalysisParts.TextRegions) ? facts.TextRegions : null;
    public MarkdownSyntaxNode? Root { get; }
    public IReadOnlyList<MarkdownUnsupportedSyntaxCandidate>? UnsupportedSyntax { get; }
    public IReadOnlyList<MarkdownBlock>? Blocks => (Root as MarkdownRoot)?.Blocks;
    public MarkdownAnalysisParts RequestedParts { get; }
    public MarkdownDocument Document => facts;
    public MarkdownLinePosition GetLinePosition(int rawOffset) => facts.GetLinePosition(rawOffset);
    public IReadOnlyList<MarkdownCodeSpanFact>? CodeSpans => HasOutput(MarkdownAnalysisParts.CodeSpans) ? facts.CodeSpans : null;
    public IReadOnlyList<MarkdownDirectiveSyntax>? Directives => HasOutput(MarkdownAnalysisParts.Directives) ? facts.Directives : null;
    public string AnalysisHash => field ??= ContentHash.Compute("{\"analysisSchemaVersion\":1,\"optionsHash\":\"" + facts.OptionsHash
        + "\",\"requestedParts\":" + ((int)RequestedParts).ToString(CultureInfo.InvariantCulture) + "}");

    internal static void Validate(MarkdownAnalysisParts parts)
    {
        if ((parts & ~(MarkdownAnalysisParts.All | MarkdownAnalysisParts.UnsupportedSyntax)) != 0)
            throw new ArgumentOutOfRangeException(nameof(parts));
    }

    public MarkdownAnalysisAvailability GetAvailability(MarkdownAnalysisParts part)
    {
        var value = (int)part;
        if (value <= 0 || (part & ~(MarkdownAnalysisParts.All | MarkdownAnalysisParts.UnsupportedSyntax)) != 0 || (value & (value - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(part));
        if ((RequestedParts & part) == 0)
            return MarkdownAnalysisAvailability.NotRequested;
        if (facts.Status == MarkdownParseStatus.Failed || (part == MarkdownAnalysisParts.Syntax && Root is null))
            return MarkdownAnalysisAvailability.Unavailable;
        return facts.Status == MarkdownParseStatus.Partial
            ? MarkdownAnalysisAvailability.Partial : MarkdownAnalysisAvailability.Complete;
    }

    private bool HasOutput(MarkdownAnalysisParts part) => GetAvailability(part) is
        MarkdownAnalysisAvailability.Complete or MarkdownAnalysisAvailability.Partial;
}
