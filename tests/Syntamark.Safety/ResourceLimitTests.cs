using CsCheck;
using Syntamark;

public sealed class ResourceLimitTests
{
    private const string Document = "# One\n\nparagraph [link](/u)\n\n## Two\n";

    [Theory]
    [InlineData(MarkdownProfile.CommonMark)]
    [InlineData(MarkdownProfile.Documentation)]
    public void LimitsArePositiveAndCountUtf16Units(string profile)
    {
        foreach (var reason in new[] { "input", "output", "depth", "scan" })
            foreach (var invalid in new[] { 0, -1 })
                Assert.Throws<ArgumentOutOfRangeException>(() => Options(profile, reason, invalid));

        const string raw = "# A😀\r\n";
        foreach (var limit in new[] { raw.Length - 1, raw.Length, raw.Length + 1 })
        {
            var facts = Parse(raw, Options(profile, "input", limit));
            if (limit < raw.Length)
            {
                Assert.Equal(MarkdownParseStatus.Failed, facts.Status);
                Assert.Equal("input", Assert.Single(facts.Diagnostics).Reason);
                Assert.Empty(facts.Headings);
                Assert.Null(facts.TextHash);
            }
            else
            {
                Assert.Equal(MarkdownParseStatus.Complete, facts.Status);
                Assert.Equal("A😀", Assert.Single(facts.Headings).Text.Text);
            }
        }
    }

    public static TheoryData<string, MarkdownAnalysisParts, string> ResourceCases =>
        new(from profile in new[] { MarkdownProfile.CommonMark, MarkdownProfile.Documentation }
            from selection in new[] { MarkdownAnalysisParts.AllFacts, MarkdownAnalysisParts.All, MarkdownAnalysisParts.Headings | MarkdownAnalysisParts.Links }
            from reason in new[] { "output", "scan", "depth" }
            select (profile, selection, reason));

    [Theory]
    [MemberData(nameof(ResourceCases))]
    public void LimitBoundaryRetainsOnlyValidFacts(string profile, MarkdownAnalysisParts selection, string reason)
    {
        var (raw, upper) = reason switch
        {
            "depth" => ("> > > nested\n", 200),
            "scan" => (Document, 16_777_216),
            _ => (Document, 1024),
        };
        MarkdownDocument At(int limit) => Parse(raw, Options(profile, reason, limit), selection);
        Assert.Equal(MarkdownParseStatus.Complete, At(upper).Status);
        var low = 1;
        while (low < upper)
        {
            var middle = low + (upper - low) / 2;
            if (At(middle).Status == MarkdownParseStatus.Complete)
                upper = middle;
            else
                low = middle + 1;
        }
        Assert.True(low > 1);
        var stopped = At(low - 1);
        Assert.Equal(MarkdownParseStatus.Partial, stopped.Status);
        Assert.Equal(reason, Assert.Single(stopped.Diagnostics, diagnostic => diagnostic.Origin == "resource").Reason);
        Assert.NotEqual(MarkdownCoverageState.Complete, stopped.Coverage.RawPositions);
        Assert.Contains(reason, stopped.Coverage.Reasons);
        var exact = At(low);
        Assert.Equal(MarkdownParseStatus.Complete, exact.Status);
        Assert.Equal(MarkdownParseStatus.Complete, At(low + 1).Status);
        if (reason == "output")
        {
            Assert.NotEmpty(stopped.Headings);
            Assert.All(stopped.Headings, retained => Assert.Contains(exact.Headings,
                heading => heading.RawSpan == retained.RawSpan && heading.Text.Text == retained.Text.Text));
        }
    }

    [Theory]
    [InlineData(MarkdownProfile.CommonMark)]
    [InlineData(MarkdownProfile.Documentation)]
    public void CancelledParseDoesNotAffectSubsequentWork(string profile)
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var options = new MarkdownParseOptions(profileId: profile);
        var exception = Assert.ThrowsAny<OperationCanceledException>(() =>
            MarkdownParser.Parse(Document, "safety", "fixture.md", options: options, cancellationToken: source.Token));
        Assert.Equal(source.Token, exception.CancellationToken);
        using var interrupted = new CancellationTokenSource();
        var duringRead = Assert.ThrowsAny<OperationCanceledException>(() =>
            MarkdownParser.Parse(Document.Length, (offset, buffer, start, count) =>
            {
                interrupted.Token.ThrowIfCancellationRequested();
                Document.CopyTo(offset, buffer, start, count);
                interrupted.Cancel();
            }, "safety", "fixture.md", options: options, cancellationToken: interrupted.Token));
        Assert.Equal(interrupted.Token, duringRead.CancellationToken);
        Assert.Equal(MarkdownParseStatus.Complete, Parse(Document, options).Status);
    }

    [Theory]
    [InlineData(MarkdownProfile.CommonMark)]
    [InlineData(MarkdownProfile.Documentation)]
    public void AdversarialInputsRespectScanLimit(string profile)
    {
        var cases = new Dictionary<string, string>
        {
            ["reference-cr-label"] = "[a\rb]\n",
            ["reference-crlf-label"] = "[a\r\nb]\n",
            ["reference-nul-label"] = "[a\0b]\n",
            ["brackets"] = new string('[', 96) + "x" + new string(']', 96),
            ["destinations"] = string.Concat(Enumerable.Repeat("[a](", 192)),
            ["backticks"] = string.Join(" ", Enumerable.Range(1, 48).Select(n => new string('`', n) + "x")),
            ["html-attribute"] = "a <x " + string.Concat(Enumerable.Repeat("a='", 512)),
            ["html-comment"] = "a <!--" + new string('x', 4096),
            ["containers"] = string.Concat(Enumerable.Repeat("> ", 32)) + "nested\n",
        };
        foreach (var (name, raw) in cases)
        {
            var generous = Parse(raw, new MarkdownParseOptions(profileId: profile));
            Assert.NotEqual(MarkdownParseStatus.Failed, generous.Status);
            Assert.DoesNotContain(generous.Diagnostics, diagnostic => diagnostic.Origin == "resource");
            var limited = Parse(raw, Options(profile, "scan", 64));
            Assert.True(limited.Status == MarkdownParseStatus.Partial, $"{profile}/{name}: expected a scan limit.");
            Assert.Contains(limited.Diagnostics, diagnostic => diagnostic.Origin == "resource" && diagnostic.Reason == "scan");
        }
    }

    [Theory]
    [InlineData(MarkdownProfile.CommonMark)]
    [InlineData(MarkdownProfile.Documentation)]
    public void GeneratedMarkdownPreservesSourceRanges(string profile)
    {
        var options = new MarkdownParseOptions(profileId: profile);
        const string alphabet = "[]()<>`*_&;\\ \r\nab";
        Gen.OneOf<char>(alphabet.ToCharArray()).Array[128].Sample(chars =>
        {
            var raw = new string(chars);
            Assert.NotEqual(MarkdownParseStatus.Failed, Parse(raw, options).Status);
        }, iter: 32, threads: 1);
    }

    private static MarkdownParseOptions Options(string profile, string reason, int limit) => new(
        maxInputUtf16: reason == "input" ? limit : 1_048_576,
        maxOutputItems: reason == "output" ? limit : 131_072,
        maxNestingDepth: reason == "depth" ? limit : 200,
        maxScanUnits: reason == "scan" ? limit : 16_777_216,
        profileId: profile);

    private static MarkdownDocument Parse(string raw, MarkdownParseOptions options, MarkdownAnalysisParts parts = MarkdownAnalysisParts.AllFacts)
    {
        var token = TestContext.Current.CancellationToken;
        var document = parts switch
        {
            MarkdownAnalysisParts.AllFacts => MarkdownParser.Parse(raw, "safety", "fixture.md", options: options, cancellationToken: token),
            MarkdownAnalysisParts.All => MarkdownParser.ParseWithSyntax(raw, "safety", "fixture.md", options: options, cancellationToken: token).Facts,
            _ => MarkdownParser.Analyze(raw, parts, "safety", "fixture.md", options: options, cancellationToken: token).Document,
        };
        SourceAssertions.ValidFacts(document, raw);
        return document;
    }
}
