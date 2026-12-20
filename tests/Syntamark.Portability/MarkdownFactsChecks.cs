using Syntamark;

public sealed class MarkdownFactsChecks
{
    [Fact]
    public void RawSpansSurviveBomYamlNestedMarkdownAndRecovery()
    {
        var doc = Parse("\uFEFF---\r\ntitle: A\r\n---\r\n# A\r\n");
        Assert.True(doc.Status == MarkdownParseStatus.Complete && doc.FrontMatter.State == MarkdownFrontMatterState.Parsed, "BOM/FM status");
        Span(doc.FrontMatter.OpeningSpan, 1, 4);
        Span(doc.FrontMatter.YamlSpan, 6, 16);
        Span(doc.FrontMatter.ClosingSpan, 16, 19);
        Span(doc.BodySpan, 21, 26);
        Span(doc.Headings[0].RawSpan, 21, 24);
        Span(doc.Headings[0].TextRawSpan, 23, 24);
        Span(doc.FrontMatter.Root!.Entries[0].Key.RawSpan, 6, 11);
        Span(doc.FrontMatter.Root.Entries[0].Value.RawSpan, 13, 14);
        Span(doc.Sections[1].SubtreeSpan, 21, 26);
        Span(doc.Sections[1].DirectBodySpan, 26, 26);
        Assert.True(doc.TextHash == "dd4912570ba5d83a5629e11798ccf3d378862ec206fbd2ece9bd14609b889930", "Strict full-input hash");
        doc = Parse("\uFEFF# A\r\n");
        Span(doc.BodySpan, 1, 6);
        Span(doc.Sections[0].SubtreeSpan, 1, 1);

        doc = Parse("# A&amp;\\*😀\r\n");
        var text = doc.Headings[0].Text;
        Assert.True(doc.Status == MarkdownParseStatus.Complete && text.Text == "A&*😀", "Entity/escape/emoji text");
        Assert.True(text.SourceSegments.Count == 4, "Four token mappings");
        var mapped = text.Map(new SourceSpan(1, 1));
        Assert.True(mapped.Precision == MarkdownMappingPrecision.CoveringTokens, "Entity query precision");
        Span(mapped.RawFragments.Single(), 3, 8);
        mapped = text.Map(new SourceSpan(2, 1));
        Span(mapped.RawFragments.Single(), 8, 10);
        mapped = text.Map(new SourceSpan(3, 1));
        Assert.True(mapped.Precision == MarkdownMappingPrecision.Exact, "UTF-16 surrogate half is selectable");
        Span(mapped.RawFragments.Single(), 10, 11);
        doc = Parse("> a\r\n> b");
        text = doc.TextRegions.Single().Content;
        mapped = text.Map(new SourceSpan(0, 3));
        Assert.True(text.Text == "a\nb" && mapped.RawFragments.Count == 2 && mapped.Precision == MarkdownMappingPrecision.CoveringTokens, "Quote prefix gap");
        Span(mapped.RawFragments[0], 2, 5);
        Span(mapped.RawFragments[1], 7, 8);
        Assert.True(text.Map(new SourceSpan(2, 0)).Precision == MarkdownMappingPrecision.Unknown, "Ambiguous gap boundary");

        const string nested = "intro\r\n# Parent\r\nparent\r\n> ### Child\r\n> [Guide][r]\r\n\r\n## Sibling\r\n~~~csharp\r\nx😀\r\n~~~\r\n[r]: /docs?a=1&amp;b=2 \"Guide\"\r\n[missing][none]\r\n";
        doc = Parse(nested);
        Assert.True(doc.Status == MarkdownParseStatus.Complete, "Nested/ref/fence facts complete");
        Assert.True(doc.Headings.Select(h => h.RawLevel).SequenceEqual(new[] { 1, 3, 2 }), "Nested outline raw levels");
        Assert.True(doc.Sections[2].ParentLocalKey == "section-0" && doc.Sections[3].ParentLocalKey == "section-0", "Skipped-level outline parents");
        Assert.True(nested.Substring(doc.Sections[1].DirectBodySpan!.Value.Start, doc.Sections[1].DirectBodySpan!.Value.Length) == "parent\r\n> ", "Direct body stops at child heading");
        var reference = doc.Links.Single(l => l.Kind == MarkdownLinkKind.ReferenceUse && l.Resolution == MarkdownLinkResolution.ResolvedReference);
        Assert.True(reference.Target == "/docs?a=1&b=2" && reference.TargetRawSpan.HasValue, "Forward definition resolution");
        Assert.True(doc.Links.Any(l => l.Resolution == MarkdownLinkResolution.UnresolvedReference), "Unresolved reference fact");
        var fence = doc.Fences.Single();
        Assert.True(fence.Closed && fence.Content.Text == "x😀\n", "CRLF fence decoding");
        Assert.True(nested.Substring(fence.OpeningMarkerSpan.Start, fence.OpeningMarkerSpan.Length) == "~~~", "Fence opening slice");
        Assert.True(nested.Substring(fence.ClosingMarkerSpan!.Value.Start, fence.ClosingMarkerSpan!.Value.Length) == "~~~", "Fence closing slice");
        Assert.True(fence.Content.Map(new SourceSpan(0, fence.Content.Text!.Length)).Precision == MarkdownMappingPrecision.CoveringTokens, "Fence content mapping");
        doc = Parse("~~~\nx\n");
        Assert.True(doc.Status == MarkdownParseStatus.Complete && !doc.Fences.Single().Closed, "Unclosed valid fence");
        doc = Parse("Title\r\n===\r\nbody\r\n");
        Span(doc.Headings[0].RawSpan, 0, 10);
        Span(doc.Sections[1].DirectBodySpan, 12, 18);
        doc = Parse("# A![ALT](/x)B\n# A![ALT](/x)B\n");
        Assert.True(doc.Headings.Select(h => h.Slug).SequenceEqual(new[] { "ab", "ab-1" }), "Image heading slug and duplicate suffix");

        const string yaml = "title: 😀\r\nnext: Z\r\n";
        doc = Parse("---\r\n" + yaml + "---\r\n# A\r\n");
        Assert.True(doc.Status == MarkdownParseStatus.Complete, "YAML emoji status");
        Span(doc.FrontMatter.Root!.Entries[0].Value.RawSpan, 12, 14);
        foreach (var (input, reason) in new[] { ("a: 1\na: 2\n", "duplicateKey"), ("a: &x value\n", "alias"), ("[one, two]\n", "invalidRoot"), ("null: x\n", "invalidKey"), ("a: [\n", "syntax"), ("a: 1\n--- \nb: 2\n", "multipleDocument"), ("a: 1\n---\nb: 2\n", "delimiterBody") })
        {
            doc = Parse("---\n" + input + "---\n# A\n");
            if (reason == "delimiterBody")
            {
                Assert.True(doc.FrontMatter.State == MarkdownFrontMatterState.Parsed, "Strict first closing delimiter");
                continue;
            }
            Assert.True(doc.Status == MarkdownParseStatus.Partial && doc.Headings.Count == 1 && doc.Diagnostics.Any(d => d.Id == "LMD005" && d.Reason == reason), "Invalid YAML reason " + reason);
        }
        doc = Parse("---\n\n---\n# A\n");
        Assert.True(doc.Status == MarkdownParseStatus.Complete && doc.FrontMatter.State == MarkdownFrontMatterState.Empty, "Empty optional FM");
        doc = Parse("---\ntitle: X\n# Body\n");
        Assert.True(doc.Status == MarkdownParseStatus.Partial && doc.BodySpan is null && doc.Headings.Count == 0, "Unterminated FM is not parsed as Markdown");
        doc = Parse("---\ntitle: >\n  folded\n  text\n---\n# A\n");
        Assert.True(doc.Status == MarkdownParseStatus.Complete && doc.Coverage.DecodedMapping == MarkdownCoverageState.Partial && doc.Diagnostics.Any(d => d.Id == "LMD006"), "Folded scalar Unknown mapping");
        doc = Parse("<Widget>{value}</Widget>\n");
        Assert.True(doc.Status == MarkdownParseStatus.Complete && doc.Coverage.UnprojectedRegions.Count == 2 && doc.Coverage.UnprojectedRegions.All(region => region.Content.Text is null), "Recognized inline HTML remains unprojected");

        doc = Parse("---\na: b\n---\n# A\n", new MarkdownParseOptions(maxOutputItems: 2, profileId: MarkdownProfile.Documentation));
        Assert.True(doc.Status == MarkdownParseStatus.Partial && doc.FrontMatter.State == MarkdownFrontMatterState.Unknown
            && doc.BodySpan is null && doc.Diagnostics.Any(d => d.Id == "LMD003"), "Unfinished YAML is not confirmed Absent");
        doc = Parse(new string(new[] { (char)55296 }));
        Assert.True(doc.Status == MarkdownParseStatus.Failed && doc.TextHash is null && doc.FrontMatter.State == MarkdownFrontMatterState.Unknown && doc.Diagnostics.Single().Id == "LMD001", "Invalid Unicode failure");
        Span(doc.Diagnostics.Single().RawSpan, 0, 1);
        doc = Parse("abc", new MarkdownParseOptions(maxInputUtf16: 2));
        Assert.True(doc.Status == MarkdownParseStatus.Failed && doc.TextHash is null && doc.Diagnostics.Single().Id == "LMD002", "Input limit precedes hashing");
        foreach (var options in new[] { new MarkdownParseOptions(maxScanUnits: 1), new MarkdownParseOptions(maxOutputItems: 2), new MarkdownParseOptions(maxNestingDepth: 1) })
        {
            doc = Parse("> > # Deep\n", options);
            Assert.True(doc.Status == MarkdownParseStatus.Partial && doc.Diagnostics.Any(d => d.Id == "LMD003"), "Resource limit is explicit");
        }
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try
        {
            MarkdownParser.Parse("x", "s", "d", cancellationToken: cancelled.Token);
            throw new InvalidOperationException("Cancellation swallowed");
        }
        catch (OperationCanceledException) { }
        try
        {
            MarkdownParser.Parse("x", "", "d", cancellationToken: TestContext.Current.CancellationToken);
            throw new InvalidOperationException("Empty identifier accepted");
        }
        catch (ArgumentException) { }
        try
        {
            _ = new MarkdownParseOptions(maxScanUnits: 0);
            throw new InvalidOperationException("Bad option accepted");
        }
        catch (ArgumentOutOfRangeException) { }
        doc = Parse("# Same\n");
        Assert.Equal(MarkdownProfile.Documentation, doc.ProfileId);
        Assert.Equal(64, doc.OptionsHash.Length);
        var bound = MarkdownParser.Parse("# Same\n", "different", "different", "2", cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(doc.TextHash == bound.TextHash && doc.ScopeId != bound.ScopeId && doc.SourceId != bound.SourceId && bound.SourceVersion == "2", "Separate immutable binding");
        doc = Parse("a\r\nb\nc\rd");
        Assert.True(doc.GetLinePosition(7) == new MarkdownLinePosition(4, 1), "Derived CRLF/LF/CR line positions");
    }
    private static MarkdownDocument Parse(string text, MarkdownParseOptions? options = null) => MarkdownParser.Parse(text, "scope", "source", "1",
        options ?? new MarkdownParseOptions(profileId: MarkdownProfile.Documentation));
    private static void Span(SourceSpan? span, int start, int end) => Assert.True(span.HasValue && span.Value.Start == start && span.Value.End == end, $"Raw span [{start},{end}) got {span}");
}
