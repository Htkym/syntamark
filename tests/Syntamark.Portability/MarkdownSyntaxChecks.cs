using System.Text.Json;
using Syntamark;

public sealed class MarkdownSyntaxChecks
{
    [Fact]
    public void PublicSyntaxHasRawHierarchyAndTracksSemanticReferences()
    {
        const string input = "\uFEFFintro\r\n\r\n# A &amp; 😀\r\n\r\n> paragraph [Guide](/docs)\r\n\r\n3. item\r\n\r\n   ```cs\r\n   x\r\n   ```\r\n\r\n[use][r]\r\n\r\n[r]: /ref\r\n";
        foreach (var profile in new[] { MarkdownProfile.Documentation, MarkdownProfile.CommonMark })
        {
            var options = new MarkdownParseOptions(profileId: profile);
            var syntax = MarkdownParser.ParseWithSyntax(input, "syntax", "three-cases", options: options, cancellationToken: TestContext.Current.CancellationToken);
            var oldEntry = MarkdownParser.Parse(input, "syntax", "three-cases", options: options, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(JsonSerializer.Serialize(syntax.Facts) == JsonSerializer.Serialize(oldEntry), profile + ": facts from the same parse contract");
            var root = syntax.Root ?? throw new InvalidOperationException("Expected a syntax root.");
            Assert.True(root.Kind == MarkdownSyntaxKind.Document && root.RawSpan == new SourceSpan(0, input.Length)
                && root.GetRawText() == input, profile + ": owned full-input root");
            var heading = root.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.Heading);
            Assert.True(heading.HeadingLevel == 1 && heading.RawSpan == syntax.Facts.Headings.Single().RawSpan
                && heading.GetRawText() == "# A &amp; 😀", profile + ": heading markers and facts position");
            Assert.True(heading.Children.Single(node => node.Text == "&").GetRawText() == "&amp;", profile + ": entity raw envelope uses token units");
            var quote = root.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.BlockQuote);
            var link = quote.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.Link);
            Assert.True(link.GetRawText() == "[Guide](/docs)" && link.Target == "/docs"
                && link.RawSpan == syntax.Facts.Links.Single(fact => fact.Target == "/docs").RawSpan,
                profile + ": quote/link exploration");
            var list = root.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.OrderedList);
            var code = list.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.FencedCodeBlock);
            Assert.True(list.OrderedListStart == 3 && list.IsTightList == false && code.CodeInfo == "cs"
                && code.Text == "x\n" && code.RawSpan == syntax.Facts.Fences.Single().RawSpan,
                profile + ": list/code details");
            var reference = root.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.Link && node.ReferenceLabel == "r");
            var referenceFact = syntax.Facts.Links.Single(fact => fact.Kind == MarkdownLinkKind.ReferenceUse);
            Assert.True(reference.TargetRawSpan == referenceFact.TargetRawSpan && reference.TargetRawSpan!.Value.Start > reference.RawSpan!.Value.End
                && reference.Children.All(child => child.RawSpan!.Value.End <= reference.RawSpan.Value.End),
                profile + ": definition is a semantic edge outside syntax children");
            Assert.True(root.DescendantsAndSelf(TestContext.Current.CancellationToken).Count(node => node.Kind == MarkdownSyntaxKind.Link) == 2,
                profile + ": reference definition is separate facts");
            Invariants(root, input);

            var expected = root.DescendantsAndSelf(TestContext.Current.CancellationToken).Select(node => (node.Kind, node.RawSpan)).ToArray();
            Parallel.For(0, 8, _ => Assert.True(expected.SequenceEqual(root.DescendantsAndSelf().Select(node => (node.Kind, node.RawSpan))),
                profile + ": concurrent immutable traversal"));
            using var canceled = new CancellationTokenSource();
            using var traversal = root.DescendantsAndSelf(canceled.Token).GetEnumerator();
            Assert.True(traversal.MoveNext(), "Root is visible before cancellation");
            canceled.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => traversal.MoveNext());
            Assert.ThrowsAny<OperationCanceledException>(() => MarkdownParser.ParseWithSyntax(input, "syntax", "cancel", cancellationToken: canceled.Token));
            foreach (var newline in new[] { "\n", "\r\n" })
                foreach (var marker in new[] { "  ", "   ", "\\" })
                {
                    var breakInput = "> a" + marker + newline + "> b" + newline;
                    var breaks = MarkdownParser.ParseWithSyntax(breakInput, "syntax", "hard-break", options: options, cancellationToken: TestContext.Current.CancellationToken);
                    var hard = breaks.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.HardLineBreak);
                    Assert.True(hard.Text == "\n" && hard.GetRawText() == marker + newline,
                        profile + ": hard break envelope includes raw marker and source line ending");
                    Invariants(breaks.Root, breakInput);
                }
        }

        var standard = new MarkdownParseOptions(profileId: MarkdownProfile.CommonMark);
        var unmatchedBracket = MarkdownParser.ParseWithSyntax("*foo [bar* baz", "syntax", "unmatched-bracket", options: standard, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(unmatchedBracket.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.Emphasis).GetRawText() == "*foo [bar*",
            "An unmatched bracket does not block the source envelope of emphasis.");
        var innerAutolink = MarkdownParser.ParseWithSyntax("[outer <https://example.test>](target)", "syntax", "inner-autolink", options: standard, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(innerAutolink.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).Count(node => node.Kind == MarkdownSyntaxKind.Autolink) == 1
            && !innerAutolink.Root.DescendantsAndSelf(TestContext.Current.CancellationToken).Any(node => node.Kind == MarkdownSyntaxKind.Link),
            "An inner autolink prevents a containing link syntax node.");
        foreach (var prefix in new[] { "", "> " })
        {
            var markerInput = prefix + "***x***\r\n";
            var nested = MarkdownParser.ParseWithSyntax(markerInput, "syntax", "nested-emphasis", options: standard, cancellationToken: TestContext.Current.CancellationToken);
            var emphasis = nested.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.Emphasis);
            var strong = emphasis.Children.Single(node => node.Kind == MarkdownSyntaxKind.StrongEmphasis);
            Assert.True(emphasis.RawSpan == new SourceSpan(prefix.Length, 7) && strong.RawSpan == new SourceSpan(prefix.Length + 1, 5)
                && emphasis.GetRawText() == "***x***" && strong.GetRawText() == "**x**",
                "CommonMark nested marker ranges include exactly their own delimiter tokens");
            Invariants(nested.Root, markerInput);
        }
        foreach (var markerInput in new[] { "**x*", "*x**" })
        {
            var literal = MarkdownParser.ParseWithSyntax(markerInput, "syntax", "literal-delimiter", options: standard, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(literal.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.Text && node.Text == "*")
                .GetRawText() == "*", "CommonMark unmatched delimiter retains its original single marker position");
            Invariants(literal.Root, markerInput);
        }
        foreach (var inputWithDelimiters in new[] { "*foo **bar***\n", "**foo*\n", "foo******bar*********baz\n" })
            foreach (var profile in new[] { MarkdownProfile.CommonMark, MarkdownProfile.Documentation })
            {
                var parsed = MarkdownParser.ParseWithSyntax(inputWithDelimiters, "syntax", "emphasis", options: new MarkdownParseOptions(profileId: profile), cancellationToken: TestContext.Current.CancellationToken);
                Assert.All(parsed.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken), node => Assert.NotNull(node.RawSpan));
                Invariants(parsed.Root, inputWithDelimiters);
            }

        var html = MarkdownParser.ParseWithSyntax("<div>\n# hidden\n</div>\n\na <span>**b** [x](/u)</span>\n", "syntax", "html", options: new MarkdownParseOptions(profileId: MarkdownProfile.CommonMark), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(html.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).Count(node => node.Kind == MarkdownSyntaxKind.HtmlBlock) == 1
            && html.Root.DescendantsAndSelf(TestContext.Current.CancellationToken).Count(node => node.Kind == MarkdownSyntaxKind.HtmlInline) == 2
            && !html.Root.DescendantsAndSelf(TestContext.Current.CancellationToken).Any(node => node.Kind == MarkdownSyntaxKind.Heading)
            && html.Root.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(node => node.Kind == MarkdownSyntaxKind.StrongEmphasis).GetRawText() == "**b**",
            "Native HTML block/inline keeps Markdown between inline tags");
        Invariants(html.Root, html.Root.GetRawText()!);

        var early = MarkdownParser.ParseWithSyntax("# A", "syntax", "scan", options: new MarkdownParseOptions(maxScanUnits: 1), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(early.Root is null && early.Facts.Status == MarkdownParseStatus.Partial
            && early.Facts.Diagnostics.Any(diagnostic => diagnostic.Id == "LMD003"), "Early resource stop is not an empty successful tree");
        var failed = MarkdownParser.ParseWithSyntax("# A", "syntax", "input", options: new MarkdownParseOptions(maxInputUtf16: 1), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(failed.Root is null && failed.Facts.Status == MarkdownParseStatus.Failed, "Rejected input has no fabricated root");
        var limited = MarkdownParser.ParseWithSyntax("plain", "syntax", "output", options: new MarkdownParseOptions(maxOutputItems: 1), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Null(limited.Root);
        Assert.Equal(MarkdownParseStatus.Partial, limited.Facts.Status);
        Assert.Contains(limited.Facts.Diagnostics, diagnostic => diagnostic.Id == "LMD003" && diagnostic.Reason == "output");
        var deep = MarkdownParser.ParseWithSyntax(new string('>', 80) + " # Deep\n", "syntax", "deep", cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(deep.Root is not null && deep.Root.DescendantsAndSelf(TestContext.Current.CancellationToken).Count(node => node.Kind == MarkdownSyntaxKind.BlockQuote) == 80,
            "Deep syntax construction and traversal use explicit stacks");
    }

    [Theory]
    [InlineData("a ~~~~x~~~~")]
    [InlineData("a ~~~x~~")]
    [InlineData("a ~~x~~")]
    [InlineData("a ~x~")]
    public void StrikethroughRanges(string raw)
    {
        var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
        var parsed = MarkdownParser.ParseWithSyntax(raw, "syntax-review", "strikethrough", options: options, cancellationToken: TestContext.Current.CancellationToken);
        var ordinary = MarkdownParser.Parse(raw, "syntax-review", "strikethrough", options: options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(JsonSerializer.Serialize(ordinary), JsonSerializer.Serialize(parsed.Facts));
        var root = parsed.Root!;
        Invariants(root, raw);
        var strikes = root.DescendantsAndSelf(TestContext.Current.CancellationToken).Where(node => node.Kind == MarkdownSyntaxKind.Strikethrough).ToArray();
        if (raw == "a ~~x~~")
        {
            Assert.Equal("~~x~~", Assert.Single(strikes).GetRawText());
            Assert.Equal("a x", Assert.Single(parsed.Facts.TextRegions).Content.Text);
        }
        foreach (var strike in strikes)
        {
            Assert.StartsWith("~~", strike.GetRawText());
            Assert.EndsWith("~~", strike.GetRawText());
        }
        var standard = MarkdownParser.ParseWithSyntax(raw, "syntax-review", "no-strikethrough", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(raw, Assert.Single(standard.Facts.TextRegions).Content.Text);
        Assert.DoesNotContain(standard.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken), node => node.Kind == MarkdownSyntaxKind.Strikethrough);
    }

    private static void Invariants(MarkdownSyntaxNode root, string raw)
    {
        foreach (var node in root.DescendantsAndSelf())
        {
            var parent = Assert.IsType<SourceSpan>(node.RawSpan);
            Assert.True(parent.End <= raw.Length && node.GetRawText() == raw.Substring(parent.Start, parent.Length), "Syntax raw slice");
            var previous = parent.Start;
            foreach (var child in node.Children)
            {
                var span = Assert.IsType<SourceSpan>(child.RawSpan);
                Assert.True(span.Start >= previous && span.Start >= parent.Start && span.End <= parent.End,
                    "Ordered contained child: " + node.Kind + " " + parent + " / " + child.Kind + " " + span);
                previous = span.End;
            }
        }
    }
}
