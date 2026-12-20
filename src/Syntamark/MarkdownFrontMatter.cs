using System;
using System.Collections.Generic;

namespace Syntamark;

internal static class MarkdownFrontMatterParser
{
    internal static (MarkdownFrontMatter Facts, SourceSpan? Body, MarkdownDiagnostic? Diagnostic) Split(TextSlice raw, ParseContext context)
    {
        if (context.Options.InputKind == MarkdownInputKind.Body || !context.Options.Has(MarkdownFeatures.FrontMatter))
            return (new MarkdownFrontMatter(MarkdownFrontMatterState.Absent, null, null, null, null), new SourceSpan(0, raw.Length), null);
        var envelope = context.Header ?? MarkdownFrontMatterScan.Scan(raw, context.CancellationToken, context);
        if (!envelope.Opening.HasValue)
            return (new MarkdownFrontMatter(MarkdownFrontMatterState.Absent, null, null, null, null), envelope.Body, null);
        if (!envelope.Closing.HasValue)
            return (new MarkdownFrontMatter(MarkdownFrontMatterState.Unterminated, envelope.Opening, envelope.Yaml, null, null,
                    new SourceSpan(raw.Length, 0), envelope.FailureLine),
                context.Options.FrontMatterRecovery == MarkdownFrontMatterRecovery.TreatAsBody ? new SourceSpan(0, raw.Length) : null,
                Diagnostic("LMD004", "Frontmatter has no closing delimiter.", envelope.Opening, "unterminated"));
        var yaml = envelope.Yaml!.Value;
        if (!context.Wants(MarkdownAnalysisParts.FrontMatter))
            return (new MarkdownFrontMatter(MarkdownFrontMatterState.Unknown, envelope.Opening, yaml, envelope.Closing, null), envelope.Body, null);
        var parsed = YamlParser.ParseFrontMatter(raw, yaml, context);
        var root = parsed.Root;
        MarkdownDiagnostic? diagnostic = null;
        if (parsed.Diagnostics.Count != 0)
        {
            var first = parsed.Diagnostics[0];
            if (first.Kind == YamlDiagnosticKind.ResourceLimit)
                throw new ResourceLimit(first.Reason == "nodes" ? "output" : first.Reason);
            diagnostic = Diagnostic("LMD005", first.Message,
                first.RawSpan, first.Reason);
        }
        if (root is not null && root.Kind != MarkdownYamlKind.Mapping)
            diagnostic = Diagnostic("LMD005", "Frontmatter YAML root must be a mapping.",
                root.RawSpan, "invalidRoot");
        if (root is null && diagnostic is null)
            return (new MarkdownFrontMatter(MarkdownFrontMatterState.Empty, envelope.Opening, yaml, envelope.Closing, null) { YamlSyntax = parsed }, envelope.Body, null);
        var projected = root?.Kind == MarkdownYamlKind.Mapping ? root : null;
        return (new MarkdownFrontMatter(diagnostic is null ? MarkdownFrontMatterState.Parsed : MarkdownFrontMatterState.Invalid,
            envelope.Opening, yaml, envelope.Closing, projected)
        { YamlSyntax = parsed }, envelope.Body, diagnostic);
    }

    private static MarkdownDiagnostic Diagnostic(string id, string message, SourceSpan? span, string reason) =>
        new(id, MarkdownDiagnosticSeverity.Warning, message, span, "frontmatter", reason);
}
