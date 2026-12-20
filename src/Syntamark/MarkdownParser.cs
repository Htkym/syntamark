using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace Syntamark;

internal static class MarkdownInlineFacts
{
    internal static string? LeafText(MarkdownInline node) => node switch
    {
        MarkdownTextNode text => text.Text,
        MarkdownCodeSpanNode code => code.Code,
        MarkdownAutolinkNode link => link.Text,
        MarkdownMathInlineNode math => math.Formula,
        MarkdownLineBreakNode => "\n",
        RawText => throw new InvalidOperationException("Unresolved raw text reached text projection."),
        _ => null,
    };

    internal static MarkdownTextProjection Text(IReadOnlyList<MarkdownInline> inlines, CancellationToken cancellationToken, bool includeImageLabels = true)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (inlines.Count == 1 && inlines[0] is not MarkdownLinkNode && inlines[0].Projection is { } projection)
            return projection;
        var pieces = new List<MarkdownTextProjection>(inlines.Count);
        Collect(inlines);
        return MarkdownSourceMapping.Join(pieces);

        void Collect(IReadOnlyList<MarkdownInline> nodes)
        {
            for (var index = 0; index < nodes.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var node = nodes[index];
                if (node is MarkdownLinkNode { Image: true } && !includeImageLabels)
                    continue;
                if (node.NestedInlines is { } children)
                    Collect(children);
                else if (node.Projection is { } projection)
                    pieces.Add(projection);
                else if (LeafText(node) is { } value)
                    pieces.Add(MarkdownSourceMapping.Unknown(value));
            }
        }
    }
}

/// <summary>Parses immutable UTF-16 snapshots. Keep memory and indexed sources stable for the lifetime of the result.</summary>
public static class MarkdownParser
{
    private static readonly MarkdownParseOptions Defaults = new();
    private static readonly MarkdownParseOptions Documentation = new(profileId: MarkdownProfile.Documentation);

    public static MarkdownFrontMatterScanResult ScanFrontMatter(string rawText, MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => ScanFrontMatterCore(rawText, options, cancellationToken);

    public static MarkdownDocument Parse(string rawText, string scopeId, string sourceId, string? sourceVersion = null,
        MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => ParseCore(rawText, scopeId, sourceId, sourceVersion, options, cancellationToken);

    public static MarkdownSyntaxDocument ParseWithSyntax(string rawText, string scopeId, string sourceId, string? sourceVersion = null,
        MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => ParseWithSyntaxCore(rawText, scopeId, sourceId, sourceVersion, options, cancellationToken);

    /// <summary>Projects only requested parts. A front-matter-only document request validates the header without visiting the body.</summary>
    public static MarkdownAnalysisResult Analyze(string rawText, MarkdownAnalysisParts parts, string scopeId, string sourceId,
        string? sourceVersion = null, MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => AnalyzeCore(rawText, parts, scopeId, sourceId, sourceVersion, options, cancellationToken);

#if !NETSTANDARD2_0
    public static MarkdownFrontMatterScanResult ScanFrontMatter(ReadOnlyMemory<char> rawText, MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => ScanFrontMatterCore(new TextSlice(rawText), options, cancellationToken);

    public static MarkdownDocument Parse(ReadOnlyMemory<char> rawText, string scopeId, string sourceId, string? sourceVersion = null,
        MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => ParseCore(new TextSlice(rawText), scopeId, sourceId, sourceVersion, options, cancellationToken);

    public static MarkdownSyntaxDocument ParseWithSyntax(ReadOnlyMemory<char> rawText, string scopeId, string sourceId, string? sourceVersion = null,
        MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => ParseWithSyntaxCore(new TextSlice(rawText), scopeId, sourceId, sourceVersion, options, cancellationToken);

    public static MarkdownAnalysisResult Analyze(ReadOnlyMemory<char> rawText, MarkdownAnalysisParts parts, string scopeId, string sourceId,
        string? sourceVersion = null, MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => AnalyzeCore(new TextSlice(rawText), parts, scopeId, sourceId, sourceVersion, options, cancellationToken);

#endif

    public static MarkdownFrontMatterScanResult ScanFrontMatter(int length, Action<int, char[], int, int> copyTo, MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => ScanFrontMatterCore(TextSlice.Prefix(length, copyTo), options, cancellationToken);

    public static MarkdownDocument Parse(int length, Action<int, char[], int, int> copyTo, string scopeId, string sourceId, string? sourceVersion = null,
        MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => ParseCore(new TextSlice(length, copyTo, cancellationToken), scopeId, sourceId, sourceVersion, options, cancellationToken);

    public static MarkdownSyntaxDocument ParseWithSyntax(int length, Action<int, char[], int, int> copyTo, string scopeId, string sourceId, string? sourceVersion = null,
        MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => ParseWithSyntaxCore(new TextSlice(length, copyTo, cancellationToken), scopeId, sourceId, sourceVersion, options, cancellationToken);

    public static MarkdownAnalysisResult Analyze(int length, Action<int, char[], int, int> copyTo, MarkdownAnalysisParts parts, string scopeId, string sourceId,
        string? sourceVersion = null, MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => AnalyzeCore(parts == MarkdownAnalysisParts.FrontMatter && options?.InputKind != MarkdownInputKind.Body
            ? TextSlice.Prefix(length, copyTo)
            : new TextSlice(length, copyTo, cancellationToken), parts, scopeId, sourceId, sourceVersion, options, cancellationToken);

    public static MarkdownFrontMatterScanResult ScanFrontMatter(int length, Func<int, char> charAt, MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => ScanFrontMatterCore(new TextSlice(length, charAt), options, cancellationToken);

    /// <summary>Reads an immutable UTF-16 snapshot through its zero-based character indexer.</summary>
    public static MarkdownDocument Parse(int length, Func<int, char> charAt, string scopeId, string sourceId, string? sourceVersion = null,
        MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => ParseCore(new TextSlice(length, charAt), scopeId, sourceId, sourceVersion, options, cancellationToken);

    public static MarkdownSyntaxDocument ParseWithSyntax(int length, Func<int, char> charAt, string scopeId, string sourceId, string? sourceVersion = null,
        MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => ParseWithSyntaxCore(new TextSlice(length, charAt), scopeId, sourceId, sourceVersion, options, cancellationToken);

    public static MarkdownAnalysisResult Analyze(int length, Func<int, char> charAt, MarkdownAnalysisParts parts, string scopeId, string sourceId,
        string? sourceVersion = null, MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => AnalyzeCore(new TextSlice(length, charAt), parts, scopeId, sourceId, sourceVersion, options, cancellationToken);

    private static MarkdownFrontMatterScanResult ScanFrontMatterCore(TextSlice rawText, MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => MarkdownFrontMatterScan.AnalyzeHeader(rawText, options ?? Documentation, cancellationToken);

    private static MarkdownDocument ParseCore(TextSlice rawText, string scopeId, string sourceId, string? sourceVersion = null,
        MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => ParseCore(rawText, scopeId, sourceId, sourceVersion, options ?? Defaults, cancellationToken, false, out _, out _);

    private static MarkdownSyntaxDocument ParseWithSyntaxCore(TextSlice rawText, string scopeId, string sourceId, string? sourceVersion = null,
        MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
    {
        var facts = ParseCore(rawText, scopeId, sourceId, sourceVersion, options ?? Defaults, cancellationToken, true, out var root, out _, MarkdownAnalysisParts.All);
        return new MarkdownSyntaxDocument(facts, root);
    }

    private static MarkdownAnalysisResult AnalyzeCore(TextSlice rawText, MarkdownAnalysisParts parts, string scopeId, string sourceId,
        string? sourceVersion = null, MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
    {
        MarkdownAnalysisResult.Validate(parts);
        var facts = ParseCore(rawText, scopeId, sourceId, sourceVersion, options ?? Defaults, cancellationToken,
            (parts & MarkdownAnalysisParts.Syntax) != 0, out var root, out var candidates, parts);
        return new MarkdownAnalysisResult(facts, (parts & MarkdownAnalysisParts.Syntax) != 0 ? root : null, parts, candidates);
    }

    public static MarkdownFootnoteDocument AnalyzeFootnotes(string rawText, string scopeId, string sourceId, string? sourceVersion = null,
        MarkdownParseOptions? options = null, CancellationToken cancellationToken = default)
        => MarkdownFootnoteDocument.FromAnalysis(Analyze(rawText, MarkdownAnalysisParts.All, scopeId, sourceId,
            sourceVersion, options ?? Documentation, cancellationToken), cancellationToken);

    private static MarkdownDocument ParseCore(TextSlice raw, string scopeId, string sourceId, string? sourceVersion,
        MarkdownParseOptions options, CancellationToken cancellationToken, bool includeSyntax, out MarkdownSyntaxNode? syntaxRoot,
        out IReadOnlyList<MarkdownUnsupportedSyntaxCandidate> unsupportedSyntax,
        MarkdownAnalysisParts requestedParts = MarkdownAnalysisParts.AllFacts)
    {
        ValidateId(scopeId, nameof(scopeId));
        ValidateId(sourceId, nameof(sourceId));
        if (sourceVersion is not null && ContentHash.InvalidUnicode(sourceVersion, cancellationToken) >= 0)
            throw new ArgumentException("SourceVersion must be well-formed Unicode.", nameof(sourceVersion));
        cancellationToken.ThrowIfCancellationRequested();
        var builder = new FactsBuilder(raw, scopeId, sourceId, sourceVersion, options, cancellationToken, includeSyntax, requestedParts);
        MarkdownDocument facts;
        if (requestedParts == MarkdownAnalysisParts.FrontMatter && options.InputKind == MarkdownInputKind.Document)
            facts = builder.ParseHeader();
        else if (raw.Length > options.MaxInputUtf16)
            facts = builder.Failed(new MarkdownDiagnostic("LMD002", MarkdownDiagnosticSeverity.Error,
                "Input exceeds maxInputUtf16.", null, "input", "input"));
        else
        {
            var invalid = ContentHash.InvalidUnicode(raw, cancellationToken);
            facts = invalid >= 0
                ? builder.Failed(new MarkdownDiagnostic("LMD001", MarkdownDiagnosticSeverity.Error,
                    "Input contains an unpaired surrogate.", new SourceSpan(invalid, 1), "input", "invalidUnicode"))
                : builder.Parse();
        }
        syntaxRoot = builder.SyntaxRoot;
        unsupportedSyntax = builder.UnsupportedSyntax;
        return facts;
    }

    private static void ValidateId(string value, string name)
    {
        if (string.IsNullOrEmpty(value) || ContentHash.InvalidUnicode(value, CancellationToken.None) >= 0)
            throw new ArgumentException("Identifiers must be non-empty, well-formed Unicode.", name);
    }

    private sealed class FactsBuilder(TextSlice raw, string scopeId, string sourceId, string? sourceVersion,
        MarkdownParseOptions options, CancellationToken cancellationToken, bool includeSyntax, MarkdownAnalysisParts requestedParts)
    {
        internal MarkdownAnalysisParts RequestedParts { get; } = requestedParts;
        internal MarkdownSyntaxNode? SyntaxRoot { get; private set; }
        internal IReadOnlyList<MarkdownBlock>? Blocks { get; private set; }
        internal List<MarkdownUnsupportedSyntaxCandidate> UnsupportedSyntax { get; } = new();
        private readonly ParseContext context = new(options, cancellationToken) { Parts = requestedParts };
        private readonly List<MarkdownCodeSpanFact> codeSpans = new();
        private readonly List<MarkdownDirectiveSyntax> directives = new();
        private string sectionKey = "preamble";
        private int sectionIndex;
        private int nextDefinition;
        private MarkdownFrontMatter frontmatter = omittedFrontMatter;
        private SourceSpan? body;
        private MarkdownParseStatus status = MarkdownParseStatus.Complete;
        private readonly List<MarkdownHeading> headings = new();
        private readonly List<MarkdownSection> sections = new();
        private readonly List<MarkdownLink> links = new();
        private Dictionary<string, SourceSpan?>? referenceTargets;
        private readonly List<MarkdownFence> fences = new();
        private readonly List<MarkdownTextRegion> regions = new();
        private readonly List<MarkdownDiagnostic> diagnostics = new();
        private readonly List<MarkdownTextRegion> unprojected = new();
        private readonly HashSet<string> reasons = new(StringComparer.Ordinal);
        private AnchorIds? anchorIds;
        private bool unknownMapping;
        private bool incompleteRaw;
        private List<SectionHeading>? sectionHeadings;
        private static readonly MarkdownFrontMatter omittedFrontMatter = new(MarkdownFrontMatterState.Unknown, null, null, null, null);

        private bool Wants(MarkdownAnalysisParts part) => (RequestedParts & part) != 0;
        private bool WantsInlineTargets => Wants(MarkdownAnalysisParts.Links | MarkdownAnalysisParts.CodeSpans | MarkdownAnalysisParts.TextRegions) || includeSyntax;
        private bool WantsMappedFacts => Wants(MarkdownAnalysisParts.FrontMatter | MarkdownAnalysisParts.Headings
            | MarkdownAnalysisParts.Links | MarkdownAnalysisParts.Fences | MarkdownAnalysisParts.TextRegions);
        private readonly record struct SectionHeading(int RawLevel, SourceSpan RawSpan, string LocalKey);

        internal MarkdownDocument Failed(MarkdownDiagnostic diagnostic)
        {
            status = MarkdownParseStatus.Failed;
            incompleteRaw = true;
            unknownMapping = true;
            diagnostics.Add(diagnostic);
            reasons.Add(diagnostic.Reason);
            return Finish();
        }

        private bool headerOnly;

        internal MarkdownDocument ParseHeader()
        {
            headerOnly = true;
            try
            {
                if (options.Has(MarkdownFeatures.FrontMatter))
                {
                    context.Header = MarkdownFrontMatterScan.ScanCore(raw, cancellationToken, context, options.MaxInputUtf16);
                    var length = context.Header.Value.Body?.Start ?? raw.Length;
                    context.Scan(length);
                    var invalid = ContentHash.InvalidUnicode(raw, cancellationToken, length);
                    if (invalid >= 0)
                        return Failed(new MarkdownDiagnostic("LMD001", MarkdownDiagnosticSeverity.Error,
                            "Input contains an unpaired surrogate.", new SourceSpan(invalid, 1), "input", "invalidUnicode"));
                }
                return Parse();
            }
            catch (ResourceLimit limit)
            {
                if (limit.Reason == "input")
                    return Failed(new MarkdownDiagnostic("LMD002", MarkdownDiagnosticSeverity.Error,
                        "Front matter prefix exceeds maxInputUtf16.", null, "input", "input"));
                Partial(limit.Reason);
                incompleteRaw = true;
                diagnostics.Add(new MarkdownDiagnostic("LMD003", MarkdownDiagnosticSeverity.Warning,
                    "Front matter scanning stopped at a resource limit.", null, "resource", limit.Reason));
                return Finish();
            }
        }

        internal MarkdownDocument Parse()
        {
            context.CaptureUnsupportedSyntax = Wants(MarkdownAnalysisParts.UnsupportedSyntax);
            try
            {
                var split = MarkdownFrontMatterParser.Split(raw, context);
                frontmatter = split.Facts;
                body = split.Body;
                if (split.Diagnostic is not null)
                {
                    context.Emit();
                    diagnostics.Add(split.Diagnostic);
                    Partial(split.Diagnostic.Reason);
                }
                if (Wants(MarkdownAnalysisParts.FrontMatter))
                    CheckYaml(frontmatter.Root);
                if (body.HasValue)
                {
                    if ((RequestedParts & ~MarkdownAnalysisParts.FrontMatter) == 0)
                        return Finish();
                    var parsed = BlockParser.ParseFactsBlocks(raw, context, body.Value.Start);
                    if (context.ActiveFootnotes is { } footnotes)
                        foreach (var diagnostic in footnotes.Diagnostics)
                        {
                            diagnostics.Add(diagnostic);
                            Partial(diagnostic.Reason);
                        }
                    Blocks = parsed;
                    if (WantsInlineTargets)
                    {
                        foreach (var definition in context.Definitions)
                        {
                            if (Wants(MarkdownAnalysisParts.Links))
                            {
                                definition.Label = definition.Label.Verify(raw);
                                links.Add(definition);
                            }
                            var key = BlockParser.NormalizeLabel(definition.ReferenceLabel!, context);
                            referenceTargets ??= new(StringComparer.Ordinal);
                            if (!referenceTargets.ContainsKey(key))
                                referenceTargets.Add(key, definition.TargetRawSpan);
                        }
                    }
                    if (Wants(MarkdownAnalysisParts.UnsupportedSyntax))
                        MarkdownUnsupportedSyntax.Collect(raw, parsed, Array.Empty<SourceSpan>(), context, UnsupportedSyntax);
                    ProjectBlocks(parsed);
                    AssignDefinitions(raw.Length);
                    if (Wants(MarkdownAnalysisParts.Sections))
                        MakeSections();
                }
                else
                {
                    incompleteRaw = true;
                    if (Wants(MarkdownAnalysisParts.Sections))
                    {
                        context.Emit();
                        sections.Add(new MarkdownSection("preamble", null, null, null, null));
                    }
                }
                if (unknownMapping)
                {
                    context.Emit();
                    diagnostics.Add(new MarkdownDiagnostic("LMD006", MarkdownDiagnosticSeverity.Information,
                        "Some decoded text cannot be mapped to raw tokens.", null, "mapping", "decodedMapping"));
                    reasons.Add("decodedMapping");
                }
                if (Blocks is not null && (includeSyntax || Wants(MarkdownAnalysisParts.TextRegions)))
                {
                    var root = new MarkdownRoot(raw, Blocks);
                    if (includeSyntax)
                    {
                        BindSource(root);
                        context.Emit(syntaxNodes);
                    }
                    SyntaxRoot = root;
                }
            }
            catch (ResourceLimit limit)
            {
                Partial(limit.Reason);
                incompleteRaw = true;
                diagnostics.Add(new MarkdownDiagnostic("LMD003", MarkdownDiagnosticSeverity.Warning,
                    "Parsing stopped at a resource limit.", null, "resource", limit.Reason));
                if (body.HasValue && Wants(MarkdownAnalysisParts.Links))
                {
                    var retained = new HashSet<int>(links.Where(link => link.Kind == MarkdownLinkKind.ReferenceDefinition).Select(link => link.RawSpan.Start));
                    foreach (var definition in context.Definitions)
                        if (retained.Add(definition.RawSpan.Start))
                            links.Add(definition);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return Finish();
        }

        private int syntaxNodes;

        private void BindSource(MarkdownSyntaxNode node)
        {
            if (!includeSyntax)
                return;
            node.Source = raw;
            syntaxNodes++;
        }

        private void Partial(string reason)
        {
            status = MarkdownParseStatus.Partial;
            reasons.Add(reason);
        }
        private void AddDirectiveDiagnostics(MarkdownDirectiveSyntax directive)
        {
            foreach (var diagnostic in directive.Diagnostics)
            {
                diagnostics.Add(diagnostic);
                Partial(diagnostic.Reason);
            }
        }
        private MarkdownTextProjection PublishText(MarkdownTextProjection source)
        {
            context.Emit(source.Count);
            for (var i = 0; i < source.Count; i++)
            {
                var segment = source.Segment(i);
                context.Scan(segment.DecodedSpan.Length);
                if (segment.Kind == MarkdownSegmentKind.Unknown)
                    unknownMapping = true;
            }
            return source.Verify(raw);
        }

        private void CheckYaml(YamlNode? node)
        {
            if (node is null)
                return;
            context.Emit(node.Projection.Count);
            for (var i = 0; i < node.Projection.Count; i++)
                if (node.Projection.Segment(i).Kind == MarkdownSegmentKind.Unknown)
                    unknownMapping = true;
            for (var i = 0; i < node.Entries.Count; i++)
            {
                CheckYaml(node.Entries[i].Key);
                CheckYaml(node.Entries[i].Value);
            }
            for (var i = 0; i < node.Children.Count; i++)
                CheckYaml(node.Children[i]);
        }

        private void ProjectBlocks(IReadOnlyList<MarkdownBlock> nodes)
        {
            for (var i = 0; i < nodes.Count; i++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var node = nodes[i];
                BindSource(node);
                Project(node);
                if (node is MarkdownListNode list)
                {
                    for (var item = 0; item < list.Items.Count; item++)
                    {
                        var child = list.Items[item];
                        BindSource(child);
                        ProjectBlocks(child.Children);
                    }
                }
                else if (node.NestedBlocks is { } children)
                    ProjectBlocks(children);
            }
        }

        private void AssignDefinitions(int before)
        {
            while (nextDefinition < context.Definitions.Count && context.Definitions[nextDefinition].RawSpan.Start < before)
                context.Definitions[nextDefinition++].SectionLocalKey = sectionKey;
        }

        private void Project(MarkdownBlock block)
        {
            if (block is MarkdownHeadingNode)
            {
                AssignDefinitions(block.Span.Start);
                sectionKey = "section-" + (sectionIndex++).ToString(CultureInfo.InvariantCulture);
            }
            if (block is MarkdownDirectiveNode or MarkdownAdmonitionNode && options.Has(MarkdownFeatures.Directives))
            {
                var name = block is MarkdownDirectiveNode directive ? directive.Name : ((MarkdownAdmonitionNode)block).Name;
                if (MarkdownDirectiveSyntax.Parse(raw, block.Span, name, context) is { } details)
                {
                    details.SectionLocalKey = sectionKey;
                    if (block is MarkdownDirectiveNode container)
                        container.Details = details;
                    else
                        ((MarkdownAdmonitionNode)block).Details = details;
                    AddDirectiveDiagnostics(details);
                    if (Wants(MarkdownAnalysisParts.Directives))
                    {
                        context.Emit();
                        directives.Add(details);
                    }
                }
            }
            switch (block)
            {
                case MarkdownHtmlBlockNode html when Wants(MarkdownAnalysisParts.TextRegions):
                    Opaque("rawHtmlBlock", html.Span);
                    break;
                case MarkdownHeadingNode heading:
                    {
                        if (Wants(MarkdownAnalysisParts.Headings))
                        {
                            var text = PublishText(heading.Projected ?? MarkdownInlineFacts.Text(heading.Inlines, cancellationToken, includeImageLabels: false));
                            var title = text.Text!;
                            context.Scan((long)title.Length * 8);
                            var anchor = (anchorIds ??= new AnchorIds(context)).Next(MarkdownSlug.Slugify(title));
                            var textSpan = heading.LiteralSpan;
                            if (heading.RawContent is not null)
                            {
                                var content = heading.RawContent;
                                var from = content.Map.Global(0);
                                var to = content.Map.GlobalEnd(content.Value.Length);
                                textSpan = new SourceSpan(from, to - from);
                            }
                            context.Emit();
                            headings.Add(new MarkdownHeading("heading-" + headings.Count.ToString(CultureInfo.InvariantCulture),
                            heading.Level, text, heading.Span, textSpan, anchor)
                            { SectionLocalKey = sectionKey });
                            heading.Projected = text;
                        }
                        else if (Wants(MarkdownAnalysisParts.Sections))
                        {
                            context.Emit();
                            var boundaries = sectionHeadings ??= new List<SectionHeading>();
                            boundaries.Add(new SectionHeading(heading.Level, heading.Span,
                                "heading-" + boundaries.Count.ToString(CultureInfo.InvariantCulture)));
                        }
                        if (WantsInlineTargets)
                            ProjectInlines(heading.Inlines);
                        break;
                    }
                case MarkdownParagraphNode paragraph:
                    {
                        if (Wants(MarkdownAnalysisParts.TextRegions))
                        {
                            var text = PublishText(paragraph.Projected ?? MarkdownInlineFacts.Text(paragraph.Inlines, cancellationToken));
                            context.Emit();
                            paragraph.Projected = text;
                            regions.Add(new MarkdownTextRegion("paragraph", paragraph.Span, text) { SectionLocalKey = sectionKey });
                        }
                        if (WantsInlineTargets)
                            ProjectInlines(paragraph.Inlines);
                        break;
                    }
                case MarkdownCodeNode code when code.Fenced && code.FenceSyntax is not null:
                    {
                        if (Wants(MarkdownAnalysisParts.Fences))
                        {
                            var fence = code.FenceSyntax;
                            var text = PublishText(fence.Text);
                            context.Emit();
                            fences.Add(new MarkdownFence(code.Span, fence.Opening, fence.Info,
                            fence.Content, fence.Closing, fence.Closing.HasValue, fence.InfoText, text)
                            { SectionLocalKey = sectionKey });
                        }
                        break;
                    }
                case MarkdownCodeNode code:
                    {
                        if (Wants(MarkdownAnalysisParts.TextRegions))
                        {
                            var text = PublishText(MarkdownSourceMapping.Unknown(code.Text));
                            context.Emit();
                            regions.Add(new MarkdownTextRegion("indentedCode", code.Span, text) { SectionLocalKey = sectionKey });
                        }
                        break;
                    }
                case MarkdownMathNode math:
                    {
                        if (Wants(MarkdownAnalysisParts.TextRegions))
                        {
                            var text = PublishText(MarkdownSourceMapping.Unknown(math.Formula));
                            context.Emit();
                            regions.Add(new MarkdownTextRegion("blockMath", math.Span, text) { SectionLocalKey = sectionKey });
                        }
                        break;
                    }
                case MarkdownTableNode table:
                    var cells = includeSyntax ? new List<MarkdownTableCellSyntax>() : null;
                    for (var row = 0; row < table.Rows.Count; row++)
                    {
                        var columns = table.Rows[row];
                        for (var column = 0; column < columns.Count; column++)
                        {
                            var cell = columns[column];
                            if (includeSyntax || Wants(MarkdownAnalysisParts.TextRegions))
                            {
                                var text = MarkdownInlineFacts.Text(cell, cancellationToken);
                                if (Wants(MarkdownAnalysisParts.TextRegions))
                                {
                                    text = PublishText(text);
                                    context.Emit();
                                    regions.Add(new MarkdownTextRegion("tableCell", table.Span, text) { SectionLocalKey = sectionKey });
                                }
                                else
                                    text = text.Verify(raw);
                                if (cells is not null)
                                {
                                    var node = new MarkdownTableCellSyntax(row, column, table.CellSpans[row][column], text, cell);
                                    BindSource(node);
                                    cells.Add(node);
                                }
                            }
                            if (WantsInlineTargets)
                                ProjectInlines(cell);
                        }
                    }
                    if (cells is not null)
                        table.Cells = cells.AsReadOnly();
                    break;
            }
        }

        private void Opaque(string kind, SourceSpan span)
        {
            context.Emit();
            var region = new MarkdownTextRegion(kind, span, MarkdownSourceMapping.Unknown(null)) { SectionLocalKey = sectionKey };
            regions.Add(region);
            unprojected.Add(region);
            unknownMapping = true;
            reasons.Add(kind);
        }

        private void ProjectInlines(IReadOnlyList<MarkdownInline> nodes)
        {
            for (var index = 0; index < nodes.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var node = nodes[index];
                BindSource(node);
                if (node is MarkdownTextNode { UnresolvedReference: null } or MarkdownLineBreakNode)
                    continue;
                if (node.NestedInlines is { } children)
                    ProjectInlines(children);
                if (node is MarkdownCodeSpanNode code && Wants(MarkdownAnalysisParts.CodeSpans))
                {
                    var start = code.Span.Start;
                    var width = 0;
                    while (start + width < code.Span.End && raw[start + width] == '`')
                        width++;
                    context.Emit();
                    codeSpans.Add(new(code.Span, new SourceSpan(start + width, code.Span.Length - width * 2), code.Code, sectionKey));
                }
                if (node is MarkdownHtmlInlineNode html && Wants(MarkdownAnalysisParts.TextRegions))
                    Opaque("rawHtmlInline", html.Span);
                if (!includeSyntax && !Wants(MarkdownAnalysisParts.Links))
                    continue;
                if (node.UnresolvedReference is { } unresolved && Wants(MarkdownAnalysisParts.Links))
                {
                    unresolved.Label = unresolved.Label.Verify(raw);
                    unresolved.SectionLocalKey = sectionKey;
                    links.Add(unresolved);
                    continue;
                }
                if (node is MarkdownLinkNode link)
                {
                    var syntax = link.LinkSyntax ?? throw new InvalidOperationException("Missing link syntax facts.");
                    var label = Wants(MarkdownAnalysisParts.Links)
                        ? PublishText(MarkdownInlineFacts.Text(link.Label, cancellationToken)) : null;
                    var targetSpan = syntax.Target;
                    if (syntax.Kind == MarkdownLinkKind.ReferenceUse)
                    {
                        var normalized = BlockParser.NormalizeLabel(syntax.ReferenceLabel!, context);
                        referenceTargets?.TryGetValue(normalized, out targetSpan);
                    }
                    link.Destination = targetSpan;
                    if (Wants(MarkdownAnalysisParts.Links))
                    {
                        context.Emit();
                        links.Add(new MarkdownLink(syntax.Kind,
                            syntax.Kind == MarkdownLinkKind.ReferenceUse ? MarkdownLinkResolution.ResolvedReference : MarkdownLinkResolution.Inline,
                            link.Image, link.Span, label!, link.Url, link.Title, targetSpan, syntax.ReferenceLabel)
                        { SectionLocalKey = sectionKey });
                    }
                }
                else if (node is MarkdownAutolinkNode autolink)
                {
                    var label = PublishText(node.Projection ?? MarkdownSourceMapping.Unknown(autolink.Text));
                    var mapped = MarkdownSourceMapping.Map(label, new SourceSpan(0, label.Text!.Length));
                    var target = mapped.RawFragments.Count == 1 ? mapped.RawFragments[0] : (SourceSpan?)null;
                    if (Wants(MarkdownAnalysisParts.Links))
                    {
                        context.Emit();
                        links.Add(new MarkdownLink(MarkdownLinkKind.Autolink, MarkdownLinkResolution.Inline, false,
                            autolink.Span, label, autolink.Href, null, target, null)
                        { SectionLocalKey = sectionKey });
                    }
                }
            }
        }

        private SectionHeading SectionHeadingAt(int index)
        {
            if (!Wants(MarkdownAnalysisParts.Headings))
                return sectionHeadings![index];
            var heading = headings[index];
            return new SectionHeading(heading.RawLevel, heading.RawSpan, heading.LocalKey);
        }

        private void MakeSections()
        {
            var source = body!.Value;
            context.Emit();
            var count = Wants(MarkdownAnalysisParts.Headings) ? headings.Count : sectionHeadings?.Count ?? 0;
            var firstStart = count == 0 ? source.End : SectionHeadingAt(0).RawSpan.Start;
            sections.Add(new MarkdownSection("preamble", null, null,
                new SourceSpan(source.Start, firstStart - source.Start),
                new SourceSpan(source.Start, firstStart - source.Start)));
            if (count == 0)
                return;
            var parents = new Stack<int>(6);
            var ends = new int[count];
            var unfinished = new Stack<int>(6);
            for (var i = 0; i < count; i++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var heading = SectionHeadingAt(i);
                while (unfinished.Count != 0 && SectionHeadingAt(unfinished.Peek()).RawLevel >= heading.RawLevel)
                    ends[unfinished.Pop()] = heading.RawSpan.Start;
                unfinished.Push(i);
            }
            while (unfinished.Count != 0)
                ends[unfinished.Pop()] = source.End;
            for (var i = 0; i < count; i++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var heading = SectionHeadingAt(i);
                while (parents.Count != 0 && SectionHeadingAt(parents.Peek()).RawLevel >= heading.RawLevel)
                    parents.Pop();
                var parent = parents.Count == 0 ? null : sections[parents.Peek() + 1].LocalKey;
                var end = ends[i];
                var directEnd = i + 1 < count ? Math.Min(end, SectionHeadingAt(i + 1).RawSpan.Start) : end;
                var directStart = heading.RawSpan.End;
                if (directStart < raw.Length && raw[directStart] == '\r')
                    directStart++;
                if (directStart < raw.Length && raw[directStart] == '\n')
                    directStart++;
                context.Emit();
                sections.Add(new MarkdownSection(Wants(MarkdownAnalysisParts.Headings) ? headings[i].SectionLocalKey : "section-" + i.ToString(CultureInfo.InvariantCulture), parent, heading.LocalKey,
                    new SourceSpan(directStart, Math.Max(0, directEnd - directStart)), new SourceSpan(heading.RawSpan.Start, end - heading.RawSpan.Start)));
                parents.Push(i);
            }
        }

        private bool HasNestedLinks()
        {
            for (var i = 1; i < links.Count; i++)
                if (links[i - 1].RawSpan.Start > links[i].RawSpan.Start)
                    return true;
            return false;
        }

        private MarkdownDocument Finish()
        {
            var coverage = new MarkdownCoverage(incompleteRaw ? MarkdownCoverageState.Partial : MarkdownCoverageState.Complete,
                status == MarkdownParseStatus.Failed || !WantsMappedFacts ? MarkdownCoverageState.Unknown
                    : unknownMapping || incompleteRaw ? MarkdownCoverageState.Partial : MarkdownCoverageState.Complete,
                unprojected, reasons.Count == 0 ? Array.Empty<string>() : reasons.OrderBy(value => value, StringComparer.Ordinal).ToArray());
            if (links.Count > 1 && (context.Definitions.Count > 0 || HasNestedLinks()))
                links.Sort(static (left, right) => left.RawSpan.Start.CompareTo(right.RawSpan.Start));
            return new MarkdownDocument(raw, scopeId, sourceId, sourceVersion, SyntamarkInfo.ParserVersion, options.Hash,
                status, body, Wants(MarkdownAnalysisParts.FrontMatter) ? frontmatter : omittedFrontMatter,
                headings, sections, links, fences, regions, diagnostics,
                options.Capabilities, coverage, "4.0", options.ProfileId)
            {
                CodeSpans = Freeze.Owned(codeSpans),
                Directives = Freeze.Owned(directives),
                Features = options.Features,
                HeaderOnly = headerOnly,
                SyntaxRoot = SyntaxRoot,
            };
        }
    }
}
