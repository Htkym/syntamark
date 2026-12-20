using Syntamark;

public sealed class CommonMarkInlineChecks
{
    [Fact]
    public void HtmlEntitiesAndUnicodeReferencesRespectCommonMarkPrecedence()
    {
        var options = new MarkdownParseOptions(profileId: MarkdownProfile.CommonMark);
        const string raw = "before <i title=\"[fake](/bad) *\">[Real](/ok)</i> &ngE; &#x1F600; &#0; \\* ~~x~~ $x$ https://example.test <foo+bar@example.test>\r\n";
        var document = MarkdownParser.Parse(raw, "commonmark", "inline-source", options: options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(document.Status == MarkdownParseStatus.Complete, "Standard inline parsing must complete.");
        var links = document.Links.Where(link => link.Resolution == MarkdownLinkResolution.Inline).ToArray();
        Assert.True(links.Length == 2 && links[0].Target == "/ok" && links[1].Target == "mailto:foo+bar@example.test",
            "HTML attributes and bare URLs must not create standard-profile links.");
        Assert.True(Slice(raw, links[0].RawSpan) == "[Real](/ok)" && Slice(raw, links[0].TargetRawSpan!.Value) == "/ok",
            "Inline link positions must identify the original complete token and destination.");
        Assert.True(Slice(raw, links[1].RawSpan) == "<foo+bar@example.test>", "Email autolink position must include its delimiters.");
        var text = document.TextRegions.Single(region => region.Kind == "paragraph").Content;
        Assert.True(text.Text == "before Real ≧̸ 😀 � * ~~x~~ $x$ https://example.test foo+bar@example.test",
            "Raw HTML tokens must be excluded while their Markdown content and literal extensions remain.");
        AssertAtomic(raw, text, "≧̸", "&ngE;");
        AssertAtomic(raw, text, "😀", "&#x1F600;");
        AssertAtomic(raw, text, "�", "&#0;");
        var real = text.Map(new SourceSpan(text.Text!.IndexOf("Real", StringComparison.Ordinal), 4));
        Assert.True(real.Precision == MarkdownMappingPrecision.Exact && Slice(raw, real.RawFragments.Single()) == "Real",
            "Normal Markdown text between HTML tags must retain exact positions.");

        const string referenceRaw = "[ẞ ﬃ ς İ 𐐀]: /docs?a=&ngE; \"T &acE;\"\r\n\r\n[ss FFI σ i̇ 𐐨]\r\n";
        var reference = MarkdownParser.Parse(referenceRaw, "commonmark", "unicode-reference", options: options, cancellationToken: TestContext.Current.CancellationToken).Links;
        var definition = reference.Single(link => link.Kind == MarkdownLinkKind.ReferenceDefinition);
        var use = reference.Single(link => link.Kind == MarkdownLinkKind.ReferenceUse);
        Assert.True(use.Resolution == MarkdownLinkResolution.ResolvedReference && use.Target == "/docs?a=≧̸" && use.Title == "T ∾̳",
            "Full Unicode case folding and HTML5 decoding must apply to reference definitions and uses.");
        Assert.True(Slice(referenceRaw, definition.TargetRawSpan!.Value) == "/docs?a=&ngE;"
            && Slice(referenceRaw, use.RawSpan) == "[ss FFI σ i̇ 𐐨]" && use.TargetRawSpan == definition.TargetRawSpan,
            "Reference use and definition positions must remain distinct.");

        var scalarLabel = string.Concat(Enumerable.Repeat("😀", 999));
        var scalarReference = MarkdownParser.Parse("[" + scalarLabel + "]: /ok\n\n[" + scalarLabel + "]\n", "commonmark", "scalar-reference", options: options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(scalarReference.Links.Any(link => link.Resolution == MarkdownLinkResolution.ResolvedReference),
            "The 999-character reference-label limit must count Unicode characters, not UTF-16 units.");
        var tooLong = new string('a', 1000);
        Assert.True(!MarkdownParser.Parse("[" + tooLong + "]: /bad\n\n[x][" + tooLong + "]\n", "commonmark", "long-reference", options: options, cancellationToken: TestContext.Current.CancellationToken).Links.Any(link => link.Kind == MarkdownLinkKind.ReferenceDefinition || link.Resolution == MarkdownLinkResolution.ResolvedReference),
            "A 1000-character label must not become a reference definition or resolved reference.");

        const string referenceWhitespace = "[a\u00A0b]: /nbsp\n[\u00A0]: /space\n\n[a b] [a\u00A0b] [\u00A0]\n";
        var whitespaceLinks = MarkdownParser.Parse(referenceWhitespace, "commonmark", "label-whitespace", options: options, cancellationToken: TestContext.Current.CancellationToken).Links;
        Assert.True(whitespaceLinks.Count(link => link.Resolution == MarkdownLinkResolution.ResolvedReference) == 2
            && whitespaceLinks.Single(link => link.ReferenceLabel == "a b").Resolution == MarkdownLinkResolution.UnresolvedReference,
            "Reference labels collapse spaces, tabs and line endings while preserving other Unicode whitespace.");

        const string hardBreakRaw = "> a  \r\n> b\n";
        var hardBreak = MarkdownParser.Parse(hardBreakRaw, "commonmark", "hard-break", options: options, cancellationToken: TestContext.Current.CancellationToken);
        var breakText = hardBreak.TextRegions.Single(region => region.Kind == "paragraph").Content;
        Assert.True(breakText.Text == "a\nb" && Slice(hardBreakRaw, breakText.Map(new SourceSpan(1, 1)).RawFragments.Single()) == "  \r\n",
            "Decoded hard break must cover the complete original token inside quote prefixes.");

        var escapedSpace = MarkdownParser.Parse("[x](a\\ b)", "commonmark", "non-escape", options: options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(!escapedSpace.Links.Any(link => link.Resolution == MarkdownLinkResolution.Inline)
            && escapedSpace.TextRegions.Single(region => region.Kind == "paragraph").Content.Text == "[x](a\\ b)",
            "A backslash before a space must not make a bare link destination valid.");
        const string nestedAutolinkRaw = "[outer <https://example.test>](target)";
        var nestedAutolink = MarkdownParser.Parse(nestedAutolinkRaw, "commonmark", "nested-autolink", options: options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(nestedAutolink.Links.Count == 1 && nestedAutolink.Links[0].Target == "https://example.test"
            && nestedAutolink.Links[0].Kind == MarkdownLinkKind.Autolink
            && nestedAutolink.TextRegions.Single(region => region.Kind == "paragraph").Content.Text == "[outer https://example.test](target)",
            "An autolink inside brackets must take precedence over a surrounding link.");
        var flatClosers = string.Concat(Enumerable.Repeat("word* ", 400));
        Assert.True(MarkdownParser.Parse(flatClosers, "commonmark", "flat-delimiters", options: options, cancellationToken: TestContext.Current.CancellationToken).Status == MarkdownParseStatus.Complete,
            "Unmatched closing punctuation must not accumulate artificial nesting depth.");
        var unclosedBracket = MarkdownParser.Parse("*foo [bar* baz", "commonmark", "unclosed-bracket", options: options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(unclosedBracket.TextRegions.Single(region => region.Kind == "paragraph").Content.Text == "foo [bar baz",
            "An unmatched opening bracket must not block emphasis across it.");

        const string extensions = "~~x~~ $x$ https://example.test www.example.test\n";
        var standard = MarkdownParser.Parse(extensions, "commonmark", "standard-extensions", options: options, cancellationToken: TestContext.Current.CancellationToken);
        var docs = MarkdownParser.Parse(extensions, "commonmark", "documentation", options: new MarkdownParseOptions(profileId: MarkdownProfile.Documentation), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(standard.Links.Count == 0 && standard.TextRegions.Single().Content.Text == extensions.TrimEnd('\n'),
            "Standard Markdown must preserve extension syntax literally.");
        Assert.True(docs.Links.Count == 2 && docs.TextRegions.Single().Content.Text == "x x https://example.test www.example.test",
            "The documentation profile enables strikethrough, math and bare-URL behavior.");
    }

    [Fact]
    public void ShortcutFallback()
    {
        var cases = new (string Id, string Raw, string Token, string? Target, string ReferenceLabel, bool Image, string Text, string Literal)[]
        {
            ("unclosed-following-label", "[foo][\n\n[foo]: /u\n", "[foo]", "/u", "foo", false, "foo[", "["),
            ("unclosed-image-label", "![foo][\n\n[foo]: /u\n", "![foo]", "/u", "foo", true, "foo[", "["),
            ("invalid-following-label", "[foo][ ]\n\n[foo]: /u\n", "[foo]", "/u", "foo", false, "foo[ ]", "[ ]"),
            ("full-precedence", "[foo][bar]\n\n[foo]: /shortcut\n[bar]: /full\n", "[foo][bar]", "/full", "bar", false, "foo", ""),
            ("collapsed-precedence", "[foo][][\n\n[foo]: /u\n", "[foo][]", "/u", "foo", false, "foo[", "["),
            ("unresolved-full", "[foo][missing]\n\n[foo]: /shortcut\n", "[foo][missing]", null, "missing", false, "[foo][missing]", ""),
        };
        var options = new MarkdownParseOptions(profileId: MarkdownProfile.CommonMark);
        foreach (var item in cases)
        {
            var document = MarkdownParser.Parse(item.Raw, "review-shortcut", item.Id, options: options, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(document.Status == MarkdownParseStatus.Complete, item.Id + ": parsing must complete.");
            var uses = document.Links.Where(link => link.Kind == MarkdownLinkKind.ReferenceUse).ToArray();
            Assert.True(uses.Length == 1, item.Id + ": exactly one reference use is expected.");
            var use = uses[0];
            Assert.True(use.Target == item.Target && use.ReferenceLabel == item.ReferenceLabel && use.Image == item.Image
                && use.Label.Text == "foo"
                && use.Resolution == (item.Target is null ? MarkdownLinkResolution.UnresolvedReference : MarkdownLinkResolution.ResolvedReference),
                item.Id + ": reference target, label or resolution differs.");
            Assert.True(use.RawSpan == new SourceSpan(0, item.Token.Length) && Slice(item.Raw, use.RawSpan) == item.Token,
                item.Id + ": the reference raw token must exclude trailing literal text.");
            if (item.Target is not null)
            {
                var target = new SourceSpan(item.Raw.LastIndexOf(item.Target, StringComparison.Ordinal), item.Target.Length);
                Assert.True(use.TargetRawSpan == target && Slice(item.Raw, target) == item.Target,
                    item.Id + ": the target must point into its reference definition.");
            }
            else
                Assert.True(use.TargetRawSpan is null, item.Id + ": unresolved full references have no target position.");
            var content = document.TextRegions.Single(region => region.Kind == "paragraph").Content;
            Assert.True(content.Text == item.Text, item.Id + ": trailing literal text changed.");
            if (item.Literal.Length != 0)
            {
                var mapped = content.Map(new SourceSpan(item.Text.Length - item.Literal.Length, item.Literal.Length));
                Assert.True(mapped.Precision == MarkdownMappingPrecision.Exact
                    && string.Concat(mapped.RawFragments.Select(fragment => Slice(item.Raw, fragment))) == item.Literal,
                    item.Id + ": trailing literal source mapping differs.");
                var next = item.Token.Length;
                foreach (var fragment in mapped.RawFragments)
                {
                    Assert.True(fragment.Start == next, item.Id + ": trailing literal raw position differs.");
                    next = fragment.End;
                }
                Assert.True(next == item.Token.Length + item.Literal.Length, item.Id + ": trailing literal extent differs.");
            }
        }
    }

    private static void AssertAtomic(string input, MarkdownTextProjection projection, string decoded, string token)
    {
        var at = projection.Text!.IndexOf(decoded, StringComparison.Ordinal);
        var mapped = projection.Map(new SourceSpan(at, 1));
        Assert.True(mapped.Precision == MarkdownMappingPrecision.CoveringTokens && Slice(input, mapped.RawFragments.Single()) == token,
            "Decoded entity must map to its complete raw token: " + token);
        if (decoded.Length > 1)
            Assert.True(projection.Map(new SourceSpan(at + 1, 0)).Precision == MarkdownMappingPrecision.Unknown,
                "An interior entity boundary must not claim an exact raw position: " + token);
    }

    private static string Slice(string input, SourceSpan span) => input.Substring(span.Start, span.Length);
}
