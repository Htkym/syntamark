using Syntamark;

public sealed class MappingRegressionChecks
{
    [Fact]
    public void EscapedPipesEmptyDestinationsAndNormalizedReferencesHaveExactEnvelopes()
    {
        var cases = new (string Id, string Input)[]
        {
            ("escaped-pipe", "| H |\n| - |\n| a\\|b [Guide](/docs) |\n"),
            ("repeated-empty-cells", "| H | H | H |\n| - | - | - |\n| a\\|b [Guide](/docs) | | a\\|b [Guide](/docs) |\n"),
            ("multiple-escaped-pipes", "| H |\n| - |\n| a😀\\|b\\|c [Guide](/docs) |\n"),
            ("quote-table-crlf", "> | H |\r\n> | - |\r\n> | a\\|b [Guide](/docs) |\r\n"),
            ("list-table", "- | H |\n  | - |\n  | a\\|b [Guide](/docs) |\n"),
            ("bom-frontmatter-table", "\uFEFF---\r\ntitle: X\r\n---\r\n| H |\r\n| - |\r\n| a\\|b [Guide](/docs) |\r\n"),
            ("empty-destination", "before [x]() [y](<>)\n"),
            ("table-empty-destination", "| H |\n| - |\n| a\\|b [x]() [y](<>) |\n"),
            ("quote-empty-destination", "> before [x]() [y](<>)\r\n"),
            ("list-empty-destination", "- before [x]() [y](<>)\n"),
            ("bom-frontmatter-empty-destination", "\uFEFF---\ntitle: X\n---\nbefore [x]() [y](<>)\n"),
        };
        var documentation = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
        var failures = new List<string>();
        foreach (var (id, input) in cases)
        {
            var doc = MarkdownParser.Parse(input, "mapping", id, options: documentation, cancellationToken: TestContext.Current.CancellationToken);
            var expectedAt = 0;
            foreach (var link in doc.Links.Where(link => link.Kind == MarkdownLinkKind.Inline))
            {
                var token = link.Target == "/docs" ? "[Guide](/docs)" : link.Label.Text == "x" ? "[x]()" : "[y](<>)";
                var expected = input.IndexOf(token, expectedAt, StringComparison.Ordinal);
                Assert.True(expected >= 0, id + ": expected link token");
                expectedAt = expected + token.Length;
                var targetAt = expected + (token == "[y](<>)" ? 5 : token == "[x]()" ? 4 : 8);
                if (link.RawSpan != new SourceSpan(expected, token.Length)
                    || link.TargetRawSpan != new SourceSpan(targetAt, link.Target!.Length))
                {
                    failures.Add(id + ": " + token + " raw=" + link.RawSpan + " target=" + link.TargetRawSpan
                        + " expected=" + expected + "/" + targetAt);
                }
                else
                {
                    Assert.True(Slice(input, link.RawSpan) == token && Slice(input, link.TargetRawSpan!.Value) == link.Target,
                        id + ": link/destination raw slices");
                }
            }
            var expectedLinks = input.Contains("[Guide]", StringComparison.Ordinal)
                ? input.Split("[Guide]", StringSplitOptions.None).Length - 1 : 2;
            Assert.True(doc.Status == MarkdownParseStatus.Complete && doc.Links.Count == expectedLinks, id + ": expected complete links");
        }
        if (failures.Count != 0)
            throw new InvalidOperationException(string.Join(Environment.NewLine, failures));

        const string transformed = "| H |\n| - |\n| a\\|b `c\\|d` \\| [Guide](/docs) |\n";
        var table = MarkdownParser.Parse(transformed, "mapping", "transformed-table", options: documentation, cancellationToken: TestContext.Current.CancellationToken);
        var text = table.TextRegions.Last(region => region.Kind == "tableCell").Content;
        Assert.True(text.Text == "a|b c|d | Guide", "Table predecoding grammar remains unchanged");
        var escapedPipe = text.Map(new SourceSpan(1, 1));
        Assert.True(escapedPipe.Precision == MarkdownMappingPrecision.CoveringTokens
            && Slice(transformed, escapedPipe.RawFragments.Single()) == "\\|", "Escaped table pipe maps to both raw units");
        var codeAt = text.Text!.IndexOf("c|d", StringComparison.Ordinal);
        var code = text.Map(new SourceSpan(codeAt + 1, 1));
        Assert.True(code.Precision == MarkdownMappingPrecision.CoveringTokens
            && Slice(transformed, code.RawFragments.Single()) == "c\\|d", "Table code token maps before predecoding");
        Assert.True(text.Map(new SourceSpan(codeAt + 1, 0)).Precision == MarkdownMappingPrecision.Unknown,
            "Code-normalization interior is not an exact empty position");
        Assert.True(text.Map(new SourceSpan(1, 0)).RawFragments.Single() == new SourceSpan(transformed.IndexOf("\\|", StringComparison.Ordinal), 0),
            "Escaped table pipe opening boundary");
        Assert.True(text.Map(new SourceSpan(2, 0)).RawFragments.Single() == new SourceSpan(transformed.IndexOf("\\|", StringComparison.Ordinal) + 2, 0),
            "Escaped table pipe closing boundary");
        const string transformedLink = "| H |\n| - |\n| [a\\|b](/a\\|b) |\n";
        var linkWithPipe = MarkdownParser.Parse(transformedLink, "mapping", "transformed-link", options: documentation, cancellationToken: TestContext.Current.CancellationToken).Links.Single();
        Assert.True(Slice(transformedLink, linkWithPipe.RawSpan) == "[a\\|b](/a\\|b)"
            && Slice(transformedLink, linkWithPipe.TargetRawSpan!.Value) == "/a\\|b"
            && linkWithPipe.Target == "/a|b", "Escapes inside link label/destination preserve complete raw tokens");
        Assert.True(linkWithPipe.Label.Map(new SourceSpan(1, 1)).Precision == MarkdownMappingPrecision.CoveringTokens
            && Slice(transformedLink, linkWithPipe.Label.Map(new SourceSpan(1, 1)).RawFragments.Single()) == "\\|",
            "Escaped link label projection uses table source positions");
        foreach (var raw in new[] { "\\|", "\\\\|", "`\\|`" })
        {
            var source = "| H |\n| - |\n| " + raw + " |\n";
            var content = MarkdownParser.Parse(source, "mapping", "terminal-pipe", options: documentation, cancellationToken: TestContext.Current.CancellationToken).TextRegions.Last().Content;
            var projected = content.Map(new SourceSpan(0, content.Text!.Length));
            Assert.True(content.Text == "|" && projected.Precision == MarkdownMappingPrecision.CoveringTokens
                && Slice(source, projected.RawFragments.Single()) == raw.Trim('`'), "Terminal table token/raw width: " + raw);
        }
        Assert.True(table.TextRegions.Where(region => region.Kind == "tableCell").Select(region => region.RawSpan).Distinct().Count() == 1,
            "Existing tableCell range contract");
        var nul = MarkdownParser.Parse("A\0B", "mapping", "nul", options: documentation, cancellationToken: TestContext.Current.CancellationToken).TextRegions.Single().Content;
        Assert.True(nul.Text == "A\uFFFDB" && nul.Map(new SourceSpan(1, 1)).Precision == MarkdownMappingPrecision.CoveringTokens
            && nul.Map(new SourceSpan(1, 1)).RawFragments.Single() == new SourceSpan(0, 3), "NUL replacement retains a covering raw token");
        foreach (var profile in new[] { MarkdownProfile.Documentation, MarkdownProfile.CommonMark })
        {
            var options = new MarkdownParseOptions(profileId: profile);
            foreach (var normalized in new[] { "\r", "\r\n", "\0" })
            {
                var raw = "prefix\n\n[a" + normalized + "b]\n";
                var label = MarkdownParser.Parse(raw, "mapping", "unresolved-normalization", options: options, cancellationToken: TestContext.Current.CancellationToken).Links
                    .Single(link => link.Resolution == MarkdownLinkResolution.UnresolvedReference).Label;
                Assert.True(label.Text == (normalized == "\0" ? "a\uFFFDb" : "a\nb"), profile + ": unresolved label decoding");
                var mapped = label.Map(new SourceSpan(1, 1));
                var expectedToken = normalized == "\0" ? "a\0b" : normalized;
                Assert.True(mapped.Precision == MarkdownMappingPrecision.CoveringTokens
                    && Slice(raw, mapped.RawFragments.Single()) == expectedToken, profile + ": unresolved label raw token");
                foreach (var segment in label.SourceSegments.Where(segment => segment.Kind == MarkdownSegmentKind.Linear))
                    Assert.True(Slice(raw, segment.RawSpan!.Value) == label.Text!.Substring(segment.DecodedSpan.Start, segment.DecodedSpan.Length),
                        profile + ": Linear label mapping retains identical text");
            }
            const string definitionRaw = "[a\0b]: /target\n";
            var definition = MarkdownParser.Parse(definitionRaw, "mapping", "definition-normalization", options: options, cancellationToken: TestContext.Current.CancellationToken).Links
                .Single(link => link.Kind == MarkdownLinkKind.ReferenceDefinition).Label;
            Assert.True(definition.Text == "a\uFFFDb" && definition.Map(new SourceSpan(1, 1)).Precision == MarkdownMappingPrecision.CoveringTokens
                && Slice(definitionRaw, definition.Map(new SourceSpan(1, 1)).RawFragments.Single()) == "a\0b", profile + ": definition label raw token");
        }
    }

    private static string Slice(string input, SourceSpan span) => input.Substring(span.Start, span.Length);
}
