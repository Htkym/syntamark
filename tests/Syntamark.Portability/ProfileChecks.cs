using Syntamark;

public sealed class ProfileChecks
{
    [Fact]
    public void DefaultProfileIsStrictCommonMarkAndRejectsUnknownOptions()
    {
        var defaultDocument = MarkdownParser.Parse("# H", "profile", "default.md", cancellationToken: TestContext.Current.CancellationToken);
        var standard = new MarkdownParseOptions(profileId: MarkdownProfile.CommonMark);
        var standardDocument = MarkdownParser.Parse("# H", "profile", "standard.md", options: standard, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(MarkdownProfile.CommonMark, defaultDocument.ProfileId);
        Assert.Equal("4.0", standardDocument.ContractVersion);
        Assert.Equal(standardDocument.OptionsHash, defaultDocument.OptionsHash);
        Assert.Equal(SyntamarkInfo.ParserVersion, defaultDocument.ParserVersion);
        Assert.Throws<ArgumentException>(() => new MarkdownParseOptions(profileId: "commonmark/latest"));
        Assert.Throws<ArgumentException>(() => new MarkdownParseOptions(optionsSchemaVersion: 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MarkdownParseOptions(maxScanUnits: 0));

        const string frontMatter = "---\ntitle: value\n---\n# After\n";
        Assert.True(MarkdownParser.Parse(frontMatter, "profile", "documentation.md", options: new MarkdownParseOptions(profileId: MarkdownProfile.Documentation), cancellationToken: TestContext.Current.CancellationToken).FrontMatter.State == MarkdownFrontMatterState.Parsed,
            "Documentation profile did not parse YAML.");
        var withoutYaml = MarkdownParser.Parse(frontMatter, "profile", "plain.md", options: standard, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(withoutYaml.FrontMatter.State == MarkdownFrontMatterState.Absent
            && withoutYaml.BodySpan == new SourceSpan(0, frontMatter.Length), "CommonMark consumed front matter.");
        const string bom = "\uFEFF# H\r\n";
        Assert.True(MarkdownParser.Parse(bom, "profile", "bom.md", options: standard, cancellationToken: TestContext.Current.CancellationToken).BodySpan == new SourceSpan(0, bom.Length),
            "The CommonMark snapshot must retain BOM offsets.");

        var extensions = new[]
        {
            "| H |\n| - |\n| x |\n", "- [x] task\n", "~~strike~~\n", "https://example.com\n",
            "$$\nx\n$$\n", "$x$\n", ":::note\ntext\n:::\n", "import x from 'x';\n\n{value}\n",
        };
        foreach (var input in extensions)
        {
            var facts = MarkdownParser.Parse(input, "profile", "extension.md", options: standard, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(facts.FrontMatter.State == MarkdownFrontMatterState.Absent
                && !facts.Links.Any(link => link.Resolution != MarkdownLinkResolution.UnresolvedReference),
                "A non-CommonMark extension leaked links or front matter into the standard profile.");
            Assert.True(!facts.TextRegions.Any(r => r.Kind is "tableCell" or "blockMath" or "rawHtmlOrMdx"),
                "An extension leaked special projection into the standard profile.");
            var syntax = MarkdownParser.ParseWithSyntax(input, "profile", "strict.md", cancellationToken: TestContext.Current.CancellationToken);
            Assert.DoesNotContain(syntax.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken), node => node.Kind is MarkdownSyntaxKind.Table
                or MarkdownSyntaxKind.Strikethrough or MarkdownSyntaxKind.MathBlock or MarkdownSyntaxKind.MathInline
                or MarkdownSyntaxKind.Directive or MarkdownSyntaxKind.Admonition || node.TaskChecked.HasValue);
        }

        const string inlineHtml = "a <span data-x='[bad](/wrong)'>**b** [x](/u)</span>\n";
        var inline = MarkdownParser.Parse(inlineHtml, "profile", "inline.md", options: standard, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(inline.Links.Count == 1 && inline.Links[0].Target == "/u", "Inline HTML hid Markdown children or exposed an attribute as a link.");
        Assert.True(inline.Coverage.UnprojectedRegions.Count(r => r.Kind == "rawHtmlInline") == 2,
            "Inline HTML must expose only its two tag-token ranges as unprojected.");
        Assert.True(inline.Status == MarkdownParseStatus.Complete && inline.Coverage.DecodedMapping == MarkdownCoverageState.Partial,
            "Recognized HTML projection limits must not become parser termination failures.");
        Assert.True(inline.Coverage.UnprojectedRegions.Select(r => r.RawSpan is { } span ? inlineHtml.Substring(span.Start, span.Length) : null)
            .SequenceEqual(new[] { "<span data-x='[bad](/wrong)'>", "</span>" }), "Inline HTML opaque positions include normal Markdown content.");
        const string blockHtml = "<div>\n# false\n[bad](/wrong)\n</div>\n\n# real\n";
        var block = MarkdownParser.Parse(blockHtml, "profile", "block.md", options: standard, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(block.Headings.Count == 1 && block.Headings[0].Text.Text == "real" && block.Links.Count == 0,
            "HTML block content generated false Markdown facts.");
        var opaque = block.Coverage.UnprojectedRegions.Single(r => r.Kind == "rawHtmlBlock");
        Assert.True(opaque.RawSpan is { } range && blockHtml.Substring(range.Start, range.Length).Contains("[bad](/wrong)", StringComparison.Ordinal),
            "HTML block raw range lost its content.");
    }
}
