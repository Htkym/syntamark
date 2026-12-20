using System.Text.Json;
using Syntamark;

public sealed class SyntaxPositionChecks
{
    [Fact]
    public void DirectiveAttributesAndContentRangesUseOriginalOffsets()
    {
        var docs = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
        const string input = "\uFEFFintro\r\n\r\n# A &amp; 😀 ###\r\n\r\n[label `]`][ref]\r\n\r\n[ref]: /destination\r\n\r\n:::Card title=\"A \\\"quote\\\" 😀\" count=2\r\nbody\r\n:::\r\n\r\n```cs\r\na😀\r\n```\r\n\r\n| A | B |\r\n| --- | --- |\r\n| x\\|y | |\r\n| z |\r\n";
        var parsed = MarkdownParser.ParseWithSyntax(input, "syntax", "positions", "r1", docs, TestContext.Current.CancellationToken);
        var nodes = parsed.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).ToArray();
        var heading = nodes.Single(node => node.Kind == MarkdownSyntaxKind.Heading);
        Assert.True(Slice(heading.ContentRawSpan) == "A &amp; 😀", "Heading content excludes ATX and closing markers.");
        Assert.True(heading.Content!.Text == "A & 😀" && heading.Content.Map(new SourceSpan(2, 1)).Precision == MarkdownMappingPrecision.CoveringTokens,
            "Decoded heading content retains the entity token's source mapping.");
        var link = nodes.Single(node => node.Kind == MarkdownSyntaxKind.Link);
        Assert.True(Slice(link.ContentRawSpan) == "label `]`" && Slice(link.ReferenceLabelRawSpan) == "ref"
            && Slice(link.TargetRawSpan) == "/destination", "Link label, code-span bracket, reference label and destination differ.");
        var directive = nodes.Single(node => node.Kind == MarkdownSyntaxKind.Directive).Directive!;
        Assert.True(directive.Name == "Card" && Slice(directive.NameRawSpan) == "Card"
            && Slice(directive.OpeningMarkerRawSpan) == ":::" && Slice(directive.ClosingMarkerRawSpan) == ":::"
            && Slice(directive.ContentRawSpan) == "body\r\n" && directive.IsComplete,
            "Directive name, fence and body positions use original UTF-16 offsets.");
        var title = directive.Attributes[0];
        Assert.True(title.Name == "title" && Slice(title.NameRawSpan) == "title" && title.Value!.Text == "A \"quote\" 😀"
            && Slice(title.ValueRawSpan) == "A \\\"quote\\\" 😀" && Slice(title.OpeningQuoteRawSpan) == "\""
            && Slice(title.ClosingQuoteRawSpan) == "\""
            && title.Value.Map(new SourceSpan(2, 1)).Precision == MarkdownMappingPrecision.CoveringTokens,
            "Escaped attribute quotes retain token mapping without changing raw quote positions.");
        var code = nodes.Single(node => node.Kind == MarkdownSyntaxKind.FencedCodeBlock);
        Assert.True(Slice(code.ContentRawSpan) == "a😀\r\n" && code.Content!.Text == "a😀\n"
            && code.Content.Map(new SourceSpan(0, 3)).RawFragments.Single() == new SourceSpan(input.IndexOf("a😀", StringComparison.Ordinal), 3),
            "Code content mapping distinguishes CRLF from decoded LF.");
        var table = nodes.Single(node => node.Kind == MarkdownSyntaxKind.Table);
        Assert.True(table.TableCells.Count == 6 && Slice(table.TableCells[2].RawSpan) == "x\\|y"
            && table.TableCells[2].Content.Text == "x|y" && table.TableCells[3].RawSpan is { Length: 0 }
            && table.TableCells[5].RawSpan is null,
            "Table cells keep escaped pipes, real empty cells and synthesized missing cells distinct.");

        const string broken = ":::Card key=one key='two' missing empty=\r\n:::";
        var partialDocument = MarkdownParser.ParseWithSyntax(broken, "syntax", "partial", options: docs, cancellationToken: TestContext.Current.CancellationToken);
        var partial = partialDocument.Root!
            .DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.Directive).Directive!;
        Assert.True(!partial.IsComplete && partial.Attributes.Count == 4
            && partial.Diagnostics.Any(diagnostic => diagnostic.Reason == "duplicateAttribute")
            && partial.Diagnostics.Count(diagnostic => diagnostic.Reason == "missingValue") == 2,
            "Duplicate and missing attributes remain available with diagnostics.");
        CheckDirectiveDiagnostics(broken, partialDocument);
        var mixedDiagnostics = broken + "\r\n\r\n    indented code\r\n";
        CheckDirectiveDiagnostics(mixedDiagnostics,
            MarkdownParser.ParseWithSyntax(mixedDiagnostics, "syntax", "partial", options: docs, cancellationToken: TestContext.Current.CancellationToken));
        const string offsetBroken = "\uFEFF---\r\ntitle: test\r\n---\r\n> :::Card x='unfinished\r\n> body";
        var offsetDocument = MarkdownParser.ParseWithSyntax(offsetBroken, "syntax", "partial", options: docs, cancellationToken: TestContext.Current.CancellationToken);
        CheckDirectiveDiagnostics(offsetBroken, offsetDocument);
        Assert.True(offsetDocument.Facts.Diagnostics.Single(diagnostic => diagnostic.Reason == "unclosedQuote").RawSpan
            == new SourceSpan(offsetBroken.IndexOf('\''), 1), "Directive diagnostics use complete-input offsets after BOM/frontmatter/container stripping.");
        var unclosed = MarkdownParser.ParseWithSyntax(":::Card title=\"unfinished\r\nbody", "syntax", "unclosed", options: docs, cancellationToken: TestContext.Current.CancellationToken).Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.Directive).Directive!;
        Assert.True(!unclosed.IsComplete && unclosed.ClosingMarkerRawSpan is null
            && unclosed.Attributes.Single().ClosingQuoteRawSpan is null
            && unclosed.Diagnostics.Any(diagnostic => diagnostic.Reason == "unclosedQuote")
            && unclosed.Diagnostics.Any(diagnostic => diagnostic.Reason == "unterminated"),
            "Unclosed quote and fence do not become exact, complete editing input.");
        var opaque = MarkdownParser.ParseWithSyntax("```\n:::Card title=x\n```\n", "syntax", "opaque", options: docs, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(!opaque.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).Any(node => node.Directive is not null), "Code content is not reinterpreted as a directive.");
        var nested = MarkdownParser.ParseWithSyntax("> :::Card title='nested'\r\n> body\r\n> :::\r\n", "syntax", "nested", options: docs, cancellationToken: TestContext.Current.CancellationToken);
        var nestedDirective = nested.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.Directive).Directive!;
        Assert.True(nestedDirective.NameRawSpan.Start == 5 && nestedDirective.Attributes.Single().Value!.Text == "nested"
            && nestedDirective.IsComplete, "Nested directives keep raw container offsets.");
        var splitHeading = MarkdownParser.ParseWithSyntax("> first\r\n> second\r\n> ===\r\n", "syntax", "split-heading", options: new MarkdownParseOptions(profileId: MarkdownProfile.CommonMark), cancellationToken: TestContext.Current.CancellationToken).Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.Heading);
        Assert.True(splitHeading.ContentRawSpan is null
            && splitHeading.Content!.Map(new SourceSpan(0, splitHeading.Content.Text!.Length)).RawFragments.Count > 1,
            "Removed container prefixes do not produce a false contiguous editing range.");

        string? Slice(SourceSpan? span) => span.HasValue ? input.Substring(span.Value.Start, span.Value.Length) : null;

        void CheckDirectiveDiagnostics(string source, MarkdownSyntaxDocument withSyntax)
        {
            var factsOnly = MarkdownParser.Parse(source, "syntax", "partial", options: docs);
            var syntaxDiagnostics = withSyntax.Facts.Diagnostics.Where(diagnostic => diagnostic.Origin == "directive").ToArray();
            var ordinaryDiagnostics = factsOnly.Diagnostics.Where(diagnostic => diagnostic.Origin == "directive").ToArray();
            Assert.True(factsOnly.Status == MarkdownParseStatus.Partial && withSyntax.Facts.Status == MarkdownParseStatus.Partial
                && syntaxDiagnostics.Length != 0
                && syntaxDiagnostics.Select(diagnostic => (diagnostic.Id, diagnostic.RawSpan, diagnostic.Reason)).Distinct().Count()
                    == syntaxDiagnostics.Length
                && JsonSerializer.Serialize(syntaxDiagnostics) == JsonSerializer.Serialize(ordinaryDiagnostics),
                "Facts-only and syntax analysis return the same non-duplicated directive diagnostics.");
            Assert.True(JsonSerializer.Serialize(withSyntax.Facts.Diagnostics) == JsonSerializer.Serialize(factsOnly.Diagnostics),
                "Directive and mapping diagnostics retain the same ordering across analysis entry points.");
        }
    }
}
