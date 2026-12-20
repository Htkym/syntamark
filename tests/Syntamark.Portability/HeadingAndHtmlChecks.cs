using Syntamark;

public sealed class HeadingAndHtmlChecks
{
    [Fact]
    public void HtmlAttributesStayOpaqueWhileSurroundingMarkdownIsParsed()
    {
        var tick = ((char)96).ToString();
        foreach (var protectedText in new[] { tick + "<Widget>" + tick, @"\<Widget>", "&lt;Widget&gt;", "[Target](<Widget>)" })
        {
            var doc = Parse(protectedText + " [Guide](/docs)\n");
            Assert.True(doc.Status == MarkdownParseStatus.Complete && doc.Coverage.UnprojectedRegions.Count == 0,
                "Code/escape/entity/destination must not be opaque: " + protectedText);
            Guide(doc);
        }

        const string attributed = "<Widget title=\"[fake](/fake) >\"> [Guide](/docs)\n";
        var opaque = Parse(attributed);
        Guide(opaque);
        Assert.Equal(MarkdownParseStatus.Complete, opaque.Status);
        Assert.DoesNotContain(opaque.Links, link => link.Target == "/fake");
        var tag = Assert.Single(opaque.Coverage.UnprojectedRegions);
        Assert.Equal(attributed[..attributed.IndexOf(" [Guide]", StringComparison.Ordinal)], Slice(attributed, tag.RawSpan));
        var paragraph = opaque.TextRegions.First(region => region.Kind == "paragraph").Content;
        var guideAt = paragraph.Text!.IndexOf("Guide", StringComparison.Ordinal);
        var guideMap = paragraph.Map(new SourceSpan(guideAt, 5));
        Assert.True(guideMap.Precision == MarkdownMappingPrecision.Exact && guideMap.RawFragments.Count == 1
            && Slice(attributed, guideMap.RawFragments[0]) == "Guide", "Text outside opaque tokens remains exact");
        Assert.DoesNotContain("Widget", paragraph.Text);

        foreach (var source in new[] { "# <Widget> [Guide](/docs)\n", "| Cell |\n| --- |\n| <Widget> [Guide](/docs) |\n" })
        {
            var doc = Parse(source);
            Guide(doc);
            Assert.Equal(MarkdownParseStatus.Complete, doc.Status);
            Assert.Single(doc.Coverage.UnprojectedRegions);
            var text = doc.Headings.Count != 0 ? doc.Headings[0].Text
                : doc.TextRegions.Last(region => region.Kind == "tableCell").Content;
            Assert.DoesNotContain("Widget", text.Text);
        }
        foreach (var prose in new[] { "import the guide", "export useful features" })
        {
            var doc = Parse(prose + " [Guide](/docs)\n");
            Guide(doc);
            Assert.True(doc.Status == MarkdownParseStatus.Complete && doc.Coverage.UnprojectedRegions.Count == 0,
                "Ordinary import/export prose must not hide a Markdown link");
        }
    }

    [Fact]
    public void DuplicateSlugsRespectLiteralSuffixes()
    {
        Assert.Equal(new[] { "a", "a-1", "a-2", "a-3" }, Parse("# A\n# A-1\n# A\n# A\n").Headings.Select(heading => heading.Slug));
        Assert.Equal(new[] { "a", "a-1", "a-1-1", "a-2" }, Parse("# A\n# A\n# A-1\n# A\n").Headings.Select(heading => heading.Slug));
        var repeated = Parse(string.Concat(Enumerable.Repeat("# A\n", 256)));
        Assert.Equal(Enumerable.Range(0, 256).Select(index => index == 0 ? "a" : "a-" + index),
            repeated.Headings.Select(heading => heading.Slug));
    }

    private static MarkdownDocument Parse(string source) => MarkdownParser.Parse(source, "scope", "source",
        options: new MarkdownParseOptions(profileId: MarkdownProfile.Documentation));
    private static string Slice(string source, SourceSpan? span) => span.HasValue ? source.Substring(span.Value.Start, span.Value.Length) : "";
    private static void Guide(MarkdownDocument doc) => Assert.True(doc.Links.Any(link => link.Target == "/docs" && link.Label.Text == "Guide"), "Outside Guide link lost");
}
