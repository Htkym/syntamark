using System.Text.Json;
using Syntamark;

public sealed class OwnedSliceChecks
{
    [Fact]
    public void JoinedTextAndCodeSpansMapBackToOriginalTokens()
    {
        var joined = new (string Id, string Input, string Expected)[]
        {
            ("single", "b \t", "b"),
            ("multi", "a\nb  \t", "a\nb"),
            ("crlf", "a\r\nb \t\r\n", "a\nb"),
            ("quote", "> a\r\n> b \t\r\n", "a\nb"),
            ("list", "- a\n  b \t\n", "a\nb"),
            ("nbsp", "a\nb \u00A0", "a\nb \u00A0"),
        };
        var codeSpans = new (string Id, string Input, string Token, string RawContent, string Expected)[]
        {
            ("plain", "`alpha`", "`alpha`", "alpha", "alpha"),
            ("trim", "` alpha `", "` alpha `", " alpha ", "alpha"),
            ("spaces", "`   `", "`   `", "   ", "   "),
            ("tabs", "` \t `", "` \t `", " \t ", " \t "),
            ("nbsp", "` \u00A0 `", "` \u00A0 `", " \u00A0 ", " \u00A0 "),
            ("unicode-content", "` \u00A0x\u00A0 `", "` \u00A0x\u00A0 `", " \u00A0x\u00A0 ", "\u00A0x\u00A0"),
            ("emoji", "` 😀 `", "` 😀 `", " 😀 ", "😀"),
            ("nul", "` a\0b `", "` a\0b `", " a\0b ", "a\uFFFDb"),
            ("crlf", "` a\r\nb `", "` a\r\nb `", " a\r\nb ", "a b"),
            ("cr", "` a\rb `", "` a\rb `", " a\rb ", "a b"),
            ("lf", "` a\nb `", "` a\nb `", " a\nb ", "a b"),
            ("backticks", "`` `alpha` ``", "`` `alpha` ``", " `alpha` ", "`alpha`"),
            ("quote", "> ` alpha `\r\n", "` alpha `", " alpha ", "alpha"),
        };
        foreach (var profile in new[] { MarkdownProfile.Documentation, MarkdownProfile.CommonMark })
        {
            var options = new MarkdownParseOptions(profileId: profile);
            foreach (var item in joined)
            {
                var syntax = MarkdownParser.ParseWithSyntax(item.Input, "slices", "join-" + item.Id, options: options, cancellationToken: TestContext.Current.CancellationToken);
                var projection = syntax.Facts.TextRegions.Single(region => region.Kind == "paragraph").Content;
                Assert.True(syntax.Facts.Status == MarkdownParseStatus.Complete && projection.Text == item.Expected,
                    profile + ": joined text " + item.Id);
                var decoded = projection.Text!.IndexOf('b');
                var raw = projection.Map(new SourceSpan(decoded, 1));
                Assert.True(raw.Precision == MarkdownMappingPrecision.Exact
                    && raw.RawFragments.Single() == new SourceSpan(item.Input.IndexOf('b'), 1),
                    profile + ": final-line raw position " + item.Id);
                Assert.True(JsonSerializer.Serialize(syntax.Facts) == JsonSerializer.Serialize(
                    MarkdownParser.Parse(item.Input, "slices", "join-" + item.Id, options: options, cancellationToken: TestContext.Current.CancellationToken)),
                    profile + ": joined facts/syntax entry " + item.Id);
            }
            foreach (var item in codeSpans)
            {
                var syntax = MarkdownParser.ParseWithSyntax(item.Input, "slices", "code-" + item.Id, options: options, cancellationToken: TestContext.Current.CancellationToken);
                var node = syntax.Root!.DescendantsAndSelf(TestContext.Current.CancellationToken).Single(value => value.Kind == MarkdownSyntaxKind.CodeSpan);
                var projection = syntax.Facts.TextRegions.Single(region => region.Kind == "paragraph").Content;
                Assert.True(syntax.Facts.Status == MarkdownParseStatus.Complete
                    && node.Text == item.Expected && node.GetRawText() == item.Token && projection.Text == item.Expected,
                    profile + ": code text/token " + item.Id);
                var mapped = projection.Map(new SourceSpan(0, 1));
                var fragment = mapped.RawFragments.Single();
                Assert.True(mapped.Precision == MarkdownMappingPrecision.CoveringTokens
                    && item.Input.Substring(fragment.Start, fragment.Length) == item.RawContent,
                    profile + ": code atomic source content " + item.Id);
                Assert.True(JsonSerializer.Serialize(syntax.Facts) == JsonSerializer.Serialize(
                    MarkdownParser.Parse(item.Input, "slices", "code-" + item.Id, options: options, cancellationToken: TestContext.Current.CancellationToken)),
                    profile + ": code facts/syntax entry " + item.Id);
            }
        }
    }
}
