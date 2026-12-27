using Syntamark;

public sealed class V4Tests
{
    private static readonly MarkdownParseOptions Docs = new(profileId: MarkdownProfile.Documentation);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void SpansAndDepthRejectUnrepresentableBounds()
    {
        var last = new SourceSpan(int.MaxValue - 1, 1);
        Assert.Equal(int.MaxValue, last.End);
        Assert.Throws<ArgumentOutOfRangeException>(() => new SourceSpan(int.MaxValue, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => last.Shift(1));
        Assert.Throws<OverflowException>(() => new SourceSpan(int.MaxValue, 0).Shift(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => last.Shift(int.MinValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MarkdownParseOptions(maxNestingDepth: 201));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MarkdownParseOptions(features: (MarkdownFeatures)1024));
    }

    [Fact]
    public void FactsOwnOriginalOffsetsAcrossNestedSectionsAndReferences()
    {
        const string raw = "\uFEFF---\r\ntitle: 表示\r\n---\r\n`init`\r\n\r\n# 表示 A!\r\n\r\n[詳細][id]\r\n\r\n" +
            "## 表示 A!\r\n\r\n:::note\r\n> [`` a`b ``](#表示-a)\r\n:::\r\n\r\n```cs\r\n`skip`\r\n```\r\n\r\n[id]: /detail\r\n";
        var result = MarkdownParser.Analyze(raw, MarkdownAnalysisParts.AllFacts, "docs", "guide", options: Docs, cancellationToken: Token);
        var doc = result.Document;
        Assert.Equal(MarkdownParseStatus.Complete, doc.Status);
        Assert.Null(result.Root);
        Assert.Null(result.Blocks);
        Assert.Equal(new[] { "表示-a", "表示-a-1" }, doc.Headings.Select(h => h.Slug));
        Assert.Same(doc.Headings[1], doc.ResolveAnchor("#%E8%A1%A8%E7%A4%BA-a-1"));
        Assert.Null(doc.ResolveAnchor("other.md#表示-a"));
        var first = doc.Sections[1].LocalKey;
        var child = doc.Sections[2].LocalKey;
        Assert.Equal(first, doc.Sections[2].ParentLocalKey);
        Assert.Equal(first, doc.Headings[0].SectionLocalKey);
        Assert.Equal(new[] { first, child, child }, doc.Links.Select(l => l.SectionLocalKey));
        Assert.Equal(child, Assert.Single(doc.Fences).SectionLocalKey);
        Assert.Equal(child, Assert.Single(doc.Directives).SectionLocalKey);
        Assert.Equal(doc.Sections[0].LocalKey, doc.TextRegions[0].SectionLocalKey);
        Assert.Equal(new[] { "init", "a`b" }, doc.CodeSpans.Select(c => c.Code));
        var nested = doc.CodeSpans[1];
        Assert.Equal(child, nested.SectionLocalKey);
        Assert.Equal("`` a`b ``", raw.Substring(nested.RawSpan.Start, nested.RawSpan.Length));
        Assert.Equal(" a`b ", raw.Substring(nested.ContentSpan.Start, nested.ContentSpan.Length));
        Assert.Equal(doc.CodeSpans, MarkdownParser.Analyze(raw, MarkdownAnalysisParts.CodeSpans, "docs", "guide",
            options: Docs, cancellationToken: Token).CodeSpans);
        Assert.Same(doc.FrontMatter.Root, doc.FrontMatter.YamlSyntax!.Root);
        Assert.Equal(new SourceSpan(raw.IndexOf("表示", StringComparison.Ordinal), 2),
            Assert.Single(doc.FrontMatter.Root!.Entries).Value.RawSpan);
    }

    [Fact]
    public void IndependentExtensionsPreserveCommonMarkCore()
    {
        const string raw = "---\ntitle: Example\n---\n\n# Title\n\n| a | b |\n| - | - |\n| x | y |\n\n" +
            "- [x] done\n\n~~removed~~\n\nwww.example.org\n\n> [!NOTE]\n> details\n\n[^n]\n\n[^n]: source\n\n" +
            ":::panel\nbody\n:::\n\n$x$\n\n<div>\n**literal**\n</div>\n";
        for (var flags = 0; flags <= (int)MarkdownFeatures.All; flags++)
        {
            var enabled = (MarkdownFeatures)flags;
            var options = new MarkdownParseOptions(features: enabled);
            var result = MarkdownParser.ParseWithSyntax(raw, "docs", "flags", options: options, cancellationToken: Token);
            Assert.Equal(MarkdownParseStatus.Complete, result.Facts.Status);
            var nodes = result.Root!.DescendantsAndSelf(Token).ToArray();
            foreach (var node in nodes)
                if (node.RawSpan is { } span)
                    Assert.Equal(raw.Substring(span.Start, span.Length), node.GetRawText());
            bool Has(MarkdownSyntaxKind kind) => nodes.Any(n => n.Kind == kind);
            Assert.True(Has(MarkdownSyntaxKind.HtmlBlock));
            Assert.Equal(enabled.HasFlag(MarkdownFeatures.Tables), Has(MarkdownSyntaxKind.Table));
            Assert.Equal(enabled.HasFlag(MarkdownFeatures.TaskLists), nodes.Any(n => n.TaskChecked == true));
            Assert.Equal(enabled.HasFlag(MarkdownFeatures.Strikethrough), Has(MarkdownSyntaxKind.Strikethrough));
            Assert.Equal(enabled.HasFlag(MarkdownFeatures.Autolinks), Has(MarkdownSyntaxKind.Autolink));
            Assert.Equal(enabled.HasFlag(MarkdownFeatures.GitHubAlerts), Has(MarkdownSyntaxKind.Admonition));
            Assert.Equal(enabled.HasFlag(MarkdownFeatures.Footnotes), Has(MarkdownSyntaxKind.FootnoteReference));
            Assert.Equal(enabled.HasFlag(MarkdownFeatures.Directives), Has(MarkdownSyntaxKind.Directive));
            Assert.Equal(enabled.HasFlag(MarkdownFeatures.Math), Has(MarkdownSyntaxKind.MathInline));
            Assert.Equal(enabled.HasFlag(MarkdownFeatures.FrontMatter), result.Facts.FrontMatter.Root != null);
        }
    }

    [Theory]
    [InlineData("[!WARNING] Deprecated", "warning", "Deprecated")]
    [InlineData("[!NOTE]+ Title", "note", "Title")]
    [InlineData("  [!Info]-\t A &amp; B\\!  ", "info", "A & B!")]
    [InlineData("[!TIP]", "tip", "tip")]
    [InlineData("[!DANGER]-", "danger", "danger")]
    public void AlertHeadersArePlainTitles(string header, string name, string title)
    {
        var raw = $"> {header}\n> [body](guide.md)\n";
        var result = MarkdownParser.ParseWithSyntax(raw, "docs", "alert", options: Docs, cancellationToken: Token);
        var alert = Assert.IsType<MarkdownAdmonitionNode>(Assert.Single(result.Root!.Children));
        Assert.Equal(name, alert.Name);
        Assert.Equal(title, alert.Title);
        Assert.Equal("guide.md", Assert.Single(result.Facts.Links).Target);
        var standard = MarkdownParser.ParseWithSyntax(raw, "docs", "quote", cancellationToken: Token);
        Assert.IsType<MarkdownQuoteNode>(Assert.Single(standard.Root!.Children));
    }

    [Theory]
    [InlineData("[!WARNING]x")]
    [InlineData("[!TIP]++ Title")]
    [InlineData("[!OTHER] Title")]
    [InlineData("body\n> [!NOTE] Title")]
    public void OrdinaryQuotesKeepTheirContents(string header)
    {
        var result = MarkdownParser.ParseWithSyntax($"> {header}\n", "docs", "quote", options: Docs, cancellationToken: Token);
        Assert.IsType<MarkdownQuoteNode>(Assert.Single(result.Root!.Children));
    }

    [Fact]
    public void SyntaxAndSelectedAnalysisAgreeOnNormalizedContent()
    {
        const string raw = "# ![alt](src)\n\n[a\0b](url)\n\n| h |\n| - |\n| a\0b |\n\n# a\0b\n";
        var full = MarkdownParser.ParseWithSyntax(raw, "docs", "example", options: Docs, cancellationToken: Token);
        var syntax = MarkdownParser.Analyze(raw, MarkdownAnalysisParts.Syntax, "docs", "example", options: Docs, cancellationToken: Token);
        Assert.Same(syntax.Blocks, syntax.Root!.Children);
        foreach (var root in new[] { full.Root!, syntax.Root })
        {
            Assert.Equal("", root.Children[0].Content!.Text);
            var link = root.DescendantsAndSelf(Token).Single(node => node.Kind == MarkdownSyntaxKind.Link);
            var cell = root.Children[2].TableCells[1];
            foreach (var projection in new[] { link.Content!, cell.Content, root.Children[3].Content! })
            {
                Assert.Equal("a\uFFFDb", projection.Text);
                Assert.Equal(MarkdownMappingPrecision.CoveringTokens, projection.Map(new SourceSpan(1, 1)).Precision);
            }
        }
        var stopped = MarkdownParser.Analyze(raw, MarkdownAnalysisParts.Syntax, "docs", "example",
            options: new MarkdownParseOptions(maxOutputItems: 4), cancellationToken: Token);
        Assert.Equal(MarkdownAnalysisAvailability.Unavailable, stopped.GetAvailability(MarkdownAnalysisParts.Syntax));
        Assert.Null(stopped.Root);
        Assert.Null(stopped.Blocks);
        Assert.Single(stopped.Diagnostics, d => d.Id == "LMD003");
    }

    [Fact]
    public void IndexedMemoryAndChunkSourcesHaveLocalCoordinates()
    {
        var raw = "# 開始\n\n" + new string('本', 4089) + "😀\r\n\r\n[項目](file.md) `code`\n";
        var padded = ("ignored" + raw + "ignored").ToCharArray();
        var results = new[]
        {
            MarkdownParser.ParseWithSyntax(padded.AsMemory(7, raw.Length), "docs", "memory", cancellationToken: Token),
            MarkdownParser.ParseWithSyntax(raw.Length, i => raw[i], "docs", "index", cancellationToken: Token),
            MarkdownParser.ParseWithSyntax(raw.Length, raw.CopyTo, "docs", "chunks", cancellationToken: Token),
        };
        foreach (var result in results)
        {
            Assert.Equal(raw, result.Root!.GetRawText());
            Assert.Equal(new SourceSpan(raw.IndexOf("file.md", StringComparison.Ordinal), 7), Assert.Single(result.Facts.Links).TargetRawSpan);
            Assert.Equal("code", Assert.Single(result.Facts.CodeSpans).Code);
            Assert.Equal(new SourceSpan(0, 4), Assert.Single(result.Facts.Headings).RawSpan);
        }
        const string header = "---\ntitle: 本\n---\n";
        var selected = MarkdownParser.Analyze(1_500_000, index => header[index], MarkdownAnalysisParts.FrontMatter,
            "docs", "prefix", options: Docs, cancellationToken: Token);
        Assert.Equal(MarkdownFrontMatterState.Parsed, selected.FrontMatter!.State);
        Assert.Null(selected.TextHash);
        var envelope = MarkdownParser.ScanFrontMatter(1_500_000, header.CopyTo, Docs, Token);
        var chunked = MarkdownParser.Analyze(1_500_000, header.CopyTo, MarkdownAnalysisParts.FrontMatter,
            "docs", "chunks", options: Docs, cancellationToken: Token);
        Assert.Equal(header.Length, envelope.BodySpan!.Value.Start);
        Assert.Equal(selected.FrontMatter!.Root!.Entries[0].Value.RawSpan, chunked.FrontMatter!.Root!.Entries[0].Value.RawSpan);
    }

    [Fact]
    public void StructuralSelectionSkipsUnrequestedInlineDepth()
    {
        var raw = "# Safe\n\n" + new string('[', 12) + "text" + new string(']', 12) + "\n\n```cs\nx\n```";
        var options = new MarkdownParseOptions(maxNestingDepth: 3);
        var selected = MarkdownParser.Analyze(raw, MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Sections | MarkdownAnalysisParts.Fences,
            "docs", "structure", options: options, cancellationToken: Token);
        Assert.Equal(MarkdownParseStatus.Complete, selected.Status);
        Assert.Equal("safe", Assert.Single(selected.Headings!).Slug);
        Assert.Equal(selected.Sections![1].LocalKey, Assert.Single(selected.Fences!).SectionLocalKey);
        Assert.Contains(MarkdownParser.Parse(raw, "docs", "all", options: options, cancellationToken: Token).Diagnostics,
            diagnostic => diagnostic.Reason == "depth");
    }
}
