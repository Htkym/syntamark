using Syntamark;

public sealed class MappingFusionChecks
{
    [Fact]
    public void AtomicTokensMapAsWholeUnitsEvenAfterManySegments()
    {
        const string prefix = "\uFEFF---\r\ntitle: Example\r\n---\r\n# ";
        const string token = "a&#x1F600;";
        var raw = prefix + string.Concat(Enumerable.Repeat(token, 512));
        var document = MarkdownParser.Parse(raw, "mapping", "entities.md",
            options: new MarkdownParseOptions(profileId: MarkdownProfile.Documentation),
            cancellationToken: TestContext.Current.CancellationToken);
        var projection = Assert.Single(document.Headings).Text;
        Assert.Equal(1024, projection.SourceSegments.Count);
        for (var index = 0; index < 512; index++)
        {
            var literal = prefix.Length + token.Length * index;
            var decoded = index * "a😀".Length;
            Assert.Equal(new SourceSpan(literal, 1), Assert.Single(projection.Map(new SourceSpan(decoded, 1)).RawFragments));
            Assert.Equal(new SourceSpan(literal + 1, 0), Assert.Single(projection.Map(new SourceSpan(decoded + 1, 0)).RawFragments));
            Assert.Equal(MarkdownMappingPrecision.Unknown, projection.Map(new SourceSpan(decoded + 2, 0)).Precision);
            var half = projection.Map(new SourceSpan(decoded + 2, 1));
            Assert.Equal(MarkdownMappingPrecision.CoveringTokens, half.Precision);
            Assert.Equal(new SourceSpan(literal + 1, token.Length - 1), Assert.Single(half.RawFragments));
        }
        Assert.Equal(new SourceSpan(raw.Length, 0), Assert.Single(projection.Map(new SourceSpan(projection.Text!.Length, 0)).RawFragments));
    }
}
