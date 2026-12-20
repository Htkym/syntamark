using Syntamark;

public sealed class CommonMarkBlockChecks
{
    private static readonly MarkdownParseOptions Standard = new(profileId: MarkdownProfile.CommonMark);

    [Fact]
    public void HtmlReferencesAndIndentationPreserveBlockSemantics()
    {
        var htmlCases = new[]
        {
            ("<ScRiPt>\r\n# false\r\n[bad](/wrong)\r\n</sTyLe>\r\n", ""),
            (" <!-- comment\r\n# false [bad](/wrong)\r\n--> tail\r\n", ""),
            ("<?processing\r\n# false [bad](/wrong)\r\n?>\r\n", ""),
            ("<!DOCTYPE\r\n# false [bad](/wrong)>\r\n", ""),
            ("<![CDATA[\r\n# false [bad](/wrong)\r\n]]>\r\n", ""),
            ("  <DIV invalid attribute\r\n# false [bad](/wrong)\r\n</div>\r\n", "\r\n"),
            ("<custom data-value='x'>\r\n# false [bad](/wrong)\r\n</custom>\r\n", "\r\n"),
        };
        foreach (var (rawHtml, gap) in htmlCases)
        {
            var input = rawHtml + gap + "# real\r\n[good](/ok)\r\n";
            var document = Parse(input);
            Assert.True(document.Status == MarkdownParseStatus.Complete, "Recognized HTML changed parser termination status.");
            Assert.True(document.Headings.Count == 1 && document.Headings[0].Text.Text == "real", "HTML emitted a false heading.");
            Assert.True(document.Links.Count == 1 && document.Links[0].Target == "/ok", "HTML emitted a false link.");
            var opaque = document.Coverage.UnprojectedRegions.Single(r => r.Kind == "rawHtmlBlock");
            Assert.True(opaque.RawSpan is { } span && Slice(input, span) == rawHtml, "HTML opaque range did not retain the exact original lines.");
            Assert.True(document.Coverage.DecodedMapping == MarkdownCoverageState.Partial, "Unprojected HTML claimed complete prose coverage.");
            var block = Tree(input).Children.First();
            Assert.Equal(MarkdownSyntaxKind.HtmlBlock, block.Kind);
            Assert.Equal(rawHtml.Replace("\r\n", "\n"), block.Text);
        }

        const string inline = "paragraph\r\n<custom>\r\n[good](/ok)\r\n";
        var inlineDocument = Parse(inline);
        Assert.True(inlineDocument.Links.Count == 1 && inlineDocument.Links[0].Target == "/ok"
            && inlineDocument.Coverage.UnprojectedRegions.All(r => r.Kind != "rawHtmlBlock"), "Type 7 HTML interrupted a paragraph.");
        const string code = "```\r\n<div>\r\n# false\r\n[bad](/wrong)\r\n```\r\n";
        var codeDocument = Parse(code);
        Assert.True(codeDocument.Links.Count == 0 && codeDocument.Headings.Count == 0
            && codeDocument.Coverage.UnprojectedRegions.All(r => r.Kind != "rawHtmlBlock"), "Code content was reinterpreted as HTML or Markdown.");

        const string reference = "[\r\n Foo\r\n]:\r\n  <my url>\r\n  'title\r\nline'\r\n\r\n[Foo]\r\n";
        var referenceDocument = Parse(reference);
        var definition = referenceDocument.Links.Single(l => l.Kind == MarkdownLinkKind.ReferenceDefinition);
        Assert.True(definition.Target == "my url" && definition.Title == "title\nline"
            && definition.TargetRawSpan is { } target && Slice(reference, target) == "my url", "Multiline definition target/title or target position changed.");
        Assert.True(Slice(reference, definition.RawSpan) == "[\r\n Foo\r\n]:\r\n  <my url>\r\n  'title\r\nline'", "Definition raw range consumed neighboring prose.");
        Assert.True(referenceDocument.Links.Single(l => l.Kind == MarkdownLinkKind.ReferenceUse).Target == "my url", "Multiline label did not resolve.");
        const string empty = "[e]: <>\r\n\r\n[e]\r\n";
        var emptyDefinition = Parse(empty).Links.Single(l => l.Kind == MarkdownLinkKind.ReferenceDefinition);
        Assert.True(emptyDefinition.TargetRawSpan == new SourceSpan(empty.IndexOf("<>", StringComparison.Ordinal) + 1, 0), "Empty definition target lost its known boundary.");

        const string tabFence = "> \t~~~lang\r\n> \t x\r\n> \t~~~\r\n";
        var fence = Parse(tabFence).Fences.Single();
        Assert.True(Slice(tabFence, fence.OpeningMarkerSpan) == "~~~" && fence.ClosingMarkerSpan is { } close
            && Slice(tabFence, close) == "~~~" && fence.InfoSpan is { } info && Slice(tabFence, info) == "lang", "Tab container moved fence delimiters or info positions.");
        Assert.True(fence.Content.Text == " x\n" && fence.Content.Map(new SourceSpan(0, 1)).Precision == MarkdownMappingPrecision.CoveringTokens,
            "A partially removed tab must retain content spaces and covering mapping.");
        Assert.True(Parse("# \u00A0heading\u00A0\n").Headings.Single().Text.Text == "\u00A0heading\u00A0",
            "ATX syntax stripped non-ASCII content whitespace.");
        Assert.True(Parse("foo\n---\u00A0\n").Headings.Count == 0 && !Parse("~~~\nx\n~~~\u00A0\n").Fences.Single().Closed,
            "Non-ASCII whitespace was accepted after a setext underline or closing fence.");
        foreach (var input in new[] { "- foo\n\n\t\tbar\n", ">\t\tfoo\n", "-\t\tfoo\n" })
        {
            var codeNode = Tree(input).DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.IndentedCodeBlock);
            Assert.True(codeNode.Text is "  bar\n" or "  foo\n", "Partial indentation tab lost its remaining columns.");
        }
        var nestedTabs = new[]
        {
            ("> >\t\tfoo\n", "foo\n"),
            ("- >\t\tfoo\n", "foo\n"),
            (">\t>\t\tfoo\n", "  foo\n"),
            ("> -\t\tfoo\n", "foo\n"),
            ("1. >\t\tfoo\n", "   foo\n"),
            ("\t\tfoo\n", "\tfoo\n"),
        };
        foreach (var (input, expectedCode) in nestedTabs)
        {
            Assert.True(Parse(input).TextRegions.Single(region => region.Kind == "indentedCode").Content.Text == expectedCode,
                "Nested container tab stops lost their original visual column.");
            Assert.Equal(expectedCode, Tree(input).DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.IndentedCodeBlock).Text);
        }
        const string nestedTabFence = "> >\t~~~lang\r\n> >\t\tx\r\n> >\t~~~\r\n";
        var nestedFence = Parse(nestedTabFence).Fences.Single();
        Assert.True(nestedFence.Content.Text == "\tx\n" && Slice(nestedTabFence, nestedFence.OpeningMarkerSpan) == "~~~"
            && nestedFence.ClosingMarkerSpan is { } nestedClose && Slice(nestedTabFence, nestedClose) == "~~~"
            && nestedFence.InfoSpan is { } nestedInfo && Slice(nestedTabFence, nestedInfo) == "lang",
            "Nested container tab stops moved fenced code or its syntax tokens.");
        var mappedTab = nestedFence.Content.Map(new SourceSpan(0, 1));
        Assert.True(mappedTab.Precision == MarkdownMappingPrecision.CoveringTokens
            && mappedTab.RawFragments.Single() == new SourceSpan(nestedTabFence.IndexOf("\t\tx", StringComparison.Ordinal) + 1, 1)
            && Slice(nestedTabFence, mappedTab.RawFragments.Single()) == "\t",
            "Expanded nested-container indentation must map back to the exact original tab.");
        foreach (var input in new[] { "-\n  foo\n", "-   \n  foo\n", "- foo\n-   \n- bar\n" })
            Assert.True(Tree(input).Children.Single().IsTightList);
        Assert.False(Tree("- a\n- b\n\n  [ref]: /url\n- d\n").Children.Single().IsTightList);
        foreach (var input in new[] { "> [r]: /u\n> foo\nbar\n", "- > [r]: /u\n  > foo\nbar\n" })
            foreach (var parseOptions in new[] { new MarkdownParseOptions(profileId: MarkdownProfile.Documentation), Standard })
            {
                var links = MarkdownParser.Parse(input, "block-checks", "probe.md", options: parseOptions, cancellationToken: TestContext.Current.CancellationToken).Links
                    .Where(l => l.Kind == MarkdownLinkKind.ReferenceDefinition).ToArray();
                Assert.True(links.Length == 1 && links[0].RawSpan == new SourceSpan(input.StartsWith('>') ? 2 : 4, 7)
                    && Slice(input, links[0].RawSpan) == "[r]: /u",
                    "A structural lazy-continuation probe duplicated or moved the original reference definition.");
            }
        var longItem = "- start\n" + string.Concat(Enumerable.Repeat("continuation\n", 1600));
        Assert.True(Parse(longItem).Status == MarkdownParseStatus.Complete,
            "Lazy list continuation exhausted the default scan budget through repeated structural probes.");
    }

    [Fact]
    public void ReferenceRanges()
    {
        var cases = new[]
        {
            ("quote-tab-eof", ">\t[r]: /u", "[r]: /u", "r", "/u"),
            ("quote-tab-use", ">\t[r]: /u\n>\t[r]\n", "[r]: /u", "r", "/u"),
            ("nested-quote-tab", ">>\t[r]: /u\r\n>>\t[r]\r\n", "[r]: /u", "r", "/u"),
            ("list-quote-tab", "1. >\t[r]: /u\n   >\t[r]\n", "[r]: /u", "r", "/u"),
            ("continued-target", ">\t[r]:\n>\t /u\n>\t[r]\n", "[r]:\n>\t /u", "r", "/u"),
            ("continued-label", "> [r\n>\tmore]: /u\n>\n> [r more]\n", "[r\n>\tmore]: /u", "r\n  more", "/u"),
            ("empty-target", ">\t[r]: <>\r\n>\t[r]\r\n", "[r]: <>", "r", ""),
            ("space-control", "  [r]: /u\n\n[r]\n", "  [r]: /u", "r", "/u"),
        };
        foreach (var (name, input, expectedDefinition, expectedLabel, expectedTarget) in cases)
        {
            var facts = Parse(input);
            Assert.Equal(MarkdownParseStatus.Complete, facts.Status);
            var definition = Assert.Single(facts.Links, link => link.Kind == MarkdownLinkKind.ReferenceDefinition);
            Assert.Equal(new SourceSpan(input.IndexOf(expectedDefinition, StringComparison.Ordinal), expectedDefinition.Length), definition.RawSpan);
            Assert.Equal(expectedTarget, definition.Target);
            var start = expectedTarget.Length == 0 ? input.IndexOf("<>", StringComparison.Ordinal) + 1
                : input.IndexOf(expectedTarget, StringComparison.Ordinal);
            Assert.Equal(new SourceSpan(start, expectedTarget.Length), definition.TargetRawSpan);
            Assert.Equal(expectedLabel, definition.Label.Text);
            var segments = definition.Label.SourceSegments;
            Assert.NotEmpty(segments);
            Assert.Equal(input.IndexOf("[r", StringComparison.Ordinal) + 1, segments[0].RawSpan!.Value.Start);
            var cursor = 0;
            foreach (var segment in segments)
            {
                Assert.True(segment.Kind is MarkdownSegmentKind.Linear or MarkdownSegmentKind.Atomic);
                Assert.Equal(cursor, segment.DecodedSpan.Start);
                cursor = segment.DecodedSpan.End;
                var actual = Slice(input, segment.RawSpan!.Value);
                if (segment.Kind == MarkdownSegmentKind.Linear)
                    Assert.Equal(Slice(expectedLabel, segment.DecodedSpan), actual);
            }
            Assert.Equal(expectedLabel.Length, cursor);
            if (name == "continued-label")
            {
                var padding = Assert.Single(segments, segment => segment.Kind == MarkdownSegmentKind.Atomic);
                Assert.Equal("\t", Slice(input, padding.RawSpan!.Value));
                Assert.Equal("  ", Slice(expectedLabel, padding.DecodedSpan));
            }
            var uses = facts.Links.Where(link => link.Kind == MarkdownLinkKind.ReferenceUse).ToArray();
            Assert.Equal(name == "quote-tab-eof" ? 0 : 1, uses.Length);
            foreach (var use in uses)
            {
                Assert.InRange(use.RawSpan.End, use.RawSpan.Start, input.Length);
                Assert.Equal(MarkdownLinkResolution.ResolvedReference, use.Resolution);
                Assert.Equal(expectedTarget, use.Target);
            }
        }
    }

    [Fact]
    public void HtmlTabs()
    {
        var cases = new[]
        {
            ("quoted-whole-tab", "> <pre>\n> \tx\n> </pre>\n", "<pre>\n\tx\n</pre>\n", "<pre>\n> \tx\n> </pre>\n"),
            ("root-tab-control", "<pre>\n\tx\n</pre>\n", "<pre>\n\tx\n</pre>\n", "<pre>\n\tx\n</pre>\n"),
            ("nested-quote-tab", "> > <pre>\r\n> > \tx\r\n> > </pre>\r\n", "<pre>\n\tx\n</pre>\n", "<pre>\r\n> > \tx\r\n> > </pre>\r\n"),
            ("list-tab", "- <pre>\n  \tx\n  </pre>\n", "<pre>\n\tx\n</pre>\n", "<pre>\n  \tx\n  </pre>\n"),
            ("list-quote-tab", "1. > <pre>\n   > \tx\n   > </pre>\n", "<pre>\n\tx\n</pre>\n", "<pre>\n   > \tx\n   > </pre>\n"),
            ("partly-consumed-tab-control", ">\t<pre>\n>\tx\n>\t</pre>\n", "  <pre>\n  x\n  </pre>\n", "\t<pre>\n>\tx\n>\t</pre>\n"),
        };
        foreach (var (_, input, expected, expectedRaw) in cases)
        {
            var tree = Tree(input);
            var html = Assert.Single(tree.DescendantsAndSelf(TestContext.Current.CancellationToken), node => node.Kind == MarkdownSyntaxKind.HtmlBlock);
            Assert.Equal(expected, html.Text);
            Assert.Equal(expectedRaw, html.GetRawText());
            var facts = Parse(input);
            Assert.Equal(MarkdownParseStatus.Complete, facts.Status);
            var opaque = Assert.Single(facts.Coverage.UnprojectedRegions, region => region.Kind == "rawHtmlBlock");
            Assert.Equal(expectedRaw, Slice(input, opaque.RawSpan!.Value));
        }
    }

    private static MarkdownDocument Parse(string raw) => MarkdownParser.Parse(raw, "block-checks", "input.md", options: Standard);
    private static MarkdownSyntaxNode Tree(string raw) => MarkdownParser.ParseWithSyntax(raw, "block-checks", "input.md", options: Standard).Root!;
    private static string Slice(string raw, SourceSpan span) => raw.Substring(span.Start, span.Length);
}
