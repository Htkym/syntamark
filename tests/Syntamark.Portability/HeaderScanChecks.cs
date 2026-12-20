using Syntamark;

public sealed class HeaderScanChecks
{
    private const string Header = "\uFEFF---\r\ntitle: 😀\r\n---\r\n";

    [Fact]
    public void HeaderScansIgnoreBodySizeContentsAndEncoding()
    {
        var options = Options(maxInput: Header.Length);
        var reference = MarkdownParser.ScanFrontMatter(Header + "ordinary", options, TestContext.Current.CancellationToken);
        var metadata = MarkdownParser.Analyze("", MarkdownAnalysisParts.None, "header", "input.md", options: options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(reference.State == MarkdownFrontMatterScanState.Closed && reference.Status == MarkdownParseStatus.Complete
            && reference.Diagnostics.Count == 0 && reference.FailureSpan is null && reference.FailureLine is null
            && reference.ContractVersion == "frontmatter-scan/1" && reference.ProfileId == MarkdownProfile.Documentation
            && reference.ParserVersion == metadata.ParserVersion && reference.OptionsHash == metadata.OptionsHash,
            "Header scans must identify their delimiter-only contract and the parser/options that produced it.");
        var bodies = new[]
        {
            "# Heading\n\nOrdinary body.\n",
            new string('>', 240) + " nested body\n",
            "<Component value={{x: 1}}>\n```opaque\n{#literal}\n",
            "[unterminated](\n> broken\n```unclosed\n",
            new string('x', 50000),
            "\uD800invalid body\uDC00",
        };
        foreach (var body in bodies)
        {
            var scan = MarkdownParser.ScanFrontMatter(Header + body, options, TestContext.Current.CancellationToken);
            Assert.Equal(reference.State, scan.State);
            Assert.Equal(reference.Status, scan.Status);
            Assert.Empty(scan.Diagnostics);
            Assert.Equal(new SourceSpan(Header.Length, body.Length), scan.BodySpan);
            Assert.Equal(new SourceSpan(1, 3), scan.OpeningSpan);
            Assert.Equal(new SourceSpan(6, Header.Length - 11), scan.YamlSpan);
            Assert.Equal(new SourceSpan(Header.Length - 5, 3), scan.ClosingSpan);
            Assert.Equal(new SourceSpan(0, Header.Length), scan.HeaderSpan);
        }
        Assert.Throws<ArgumentException>(() => MarkdownParser.ScanFrontMatter(Header, Options(inputKind: MarkdownInputKind.Body), TestContext.Current.CancellationToken));

        foreach (var body in bodies)
        {
            var recognition = MarkdownParser.Analyze(Header + body, MarkdownAnalysisParts.FrontMatter, "header", "input.md", options: new MarkdownParseOptions(maxInputUtf16: Header.Length, maxScanUnits: 256, profileId: MarkdownProfile.Documentation), cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(MarkdownParseStatus.Complete, recognition.Status);
            Assert.Equal(MarkdownFrontMatterState.Parsed, recognition.FrontMatter!.State);
            Assert.Empty(recognition.Diagnostics);
            Assert.Null(recognition.TextHash);
        }
    }

    [Fact]
    public void DelimitersAndAbsence()
    {
        foreach (var header in new[] { "---\n---\n", "---\n[invalid YAML\n---\n", "---\n---\r" })
        {
            var scan = MarkdownParser.ScanFrontMatter(header + "\uD800body", Options(maxInput: header.Length), TestContext.Current.CancellationToken);
            var yamlStart = header.IndexOf('\n') + 1;
            var closing = header.LastIndexOf("---", StringComparison.Ordinal);
            Assert.True(scan.State == MarkdownFrontMatterScanState.Closed && scan.Status == MarkdownParseStatus.Complete
                && scan.Diagnostics.Count == 0 && scan.HeaderSpan == new SourceSpan(0, header.Length)
                && scan.YamlSpan == new SourceSpan(yamlStart, closing - yamlStart)
                && scan.BodySpan == new SourceSpan(header.Length, 5),
                "Closed delimiters must not claim YAML validity or inspect the character after a closing CR/LF.");
        }

        const string crHeader = "---\r---\r";
        foreach (var body in new[] { "", "x", "\uD800" })
        {
            var scan = MarkdownParser.ScanFrontMatter(crHeader + body, Options(maxInput: 8, maxScan: 29), TestContext.Current.CancellationToken);
            Assert.True(scan.State == MarkdownFrontMatterScanState.Closed && scan.Status == MarkdownParseStatus.Complete && scan.Diagnostics.Count == 0
                && scan.HeaderSpan == new SourceSpan(0, 8) && scan.BodySpan == new SourceSpan(8, body.Length),
                "A body character after closing CR must not consume the header scan budget.");
        }

        var longLine = "---x" + new string('x', 50000) + "\uD800";
        foreach (var raw in new[] { longLine, "\uFEFF" + longLine, "\uD800" + longLine })
        {
            var prefix = raw[0] == '\uFEFF' ? 1 : 0;
            var scan = MarkdownParser.ScanFrontMatter(raw, Options(maxInput: 1, maxScan: 16), TestContext.Current.CancellationToken);
            Assert.True(scan.State == MarkdownFrontMatterScanState.Absent && scan.Status == MarkdownParseStatus.Complete && scan.Diagnostics.Count == 0
                && scan.HeaderSpan == new SourceSpan(0, prefix)
                && scan.BodySpan == new SourceSpan(prefix, raw.Length - prefix)
                && scan.OpeningSpan is null && scan.YamlSpan is null && scan.ClosingSpan is null,
                "Non-openings must be decided with a bounded probe without scanning their long first line or Unicode body.");
        }
        var standard = MarkdownParser.ScanFrontMatter(Header + longLine, Options(maxInput: 1, maxScan: 1, profile: MarkdownProfile.CommonMark), TestContext.Current.CancellationToken);
        Assert.True(standard.State == MarkdownFrontMatterScanState.Absent && standard.Status == MarkdownParseStatus.Complete && standard.Diagnostics.Count == 0
            && standard.HeaderSpan == new SourceSpan(0, 0)
            && standard.BodySpan == new SourceSpan(0, Header.Length + longLine.Length),
            "Profiles without front matter must retain their entire input as the body.");
    }

    [Fact]
    public void FailureEvidence()
    {
        const string unclosed = "---\nkey: x";
        foreach (var recovery in new[] { MarkdownFrontMatterRecovery.None, MarkdownFrontMatterRecovery.TreatAsBody })
        {
            var scan = MarkdownParser.ScanFrontMatter(unclosed, Options(maxInput: unclosed.Length, recovery: recovery), TestContext.Current.CancellationToken);
            Assert.True(scan.State == MarkdownFrontMatterScanState.Unterminated && scan.Status == MarkdownParseStatus.Partial
                && scan.OpeningSpan == new SourceSpan(0, 3) && scan.YamlSpan == new SourceSpan(4, 6)
                && scan.ClosingSpan is null && scan.BodySpan is null
                && scan.HeaderSpan == new SourceSpan(0, unclosed.Length)
                && scan.FailureSpan == new SourceSpan(unclosed.Length, 0) && scan.FailureLine == 3
                && scan.Diagnostics.Single().Id == "LMD004",
                "Confirmed unterminated EOF must preserve failure positions without applying body recovery.");
        }
        Unknown(MarkdownParser.ScanFrontMatter(Header + "body", Options(maxInput: Header.Length - 1), TestContext.Current.CancellationToken), "Failed", "LMD002");
        Unknown(MarkdownParser.ScanFrontMatter("---\n" + new string('x', 300), Options(maxScan: 16), TestContext.Current.CancellationToken), "Partial", "LMD003");
        const string invalid = "---\nkey: \uD800\n---\n";
        var invalidScan = MarkdownParser.ScanFrontMatter(invalid, Options(maxInput: invalid.Length), TestContext.Current.CancellationToken);
        Unknown(invalidScan, "Failed", "LMD001");
        Assert.True(invalidScan.Diagnostics.Single().RawSpan == new SourceSpan(invalid.IndexOf('\uD800'), 1),
            "Invalid header Unicode must identify its original UTF-16 unit.");
    }

    private static void Unknown(MarkdownFrontMatterScanResult result, string status, string diagnostic)
    {
        Assert.Equal(MarkdownFrontMatterScanState.Unknown, result.State);
        Assert.Equal(status, result.Status.ToString());
        Assert.Equal(diagnostic, Assert.Single(result.Diagnostics).Id);
        Assert.Null(result.FailureLine);
        Assert.Null(result.OpeningSpan);
        Assert.Null(result.YamlSpan);
        Assert.Null(result.ClosingSpan);
        Assert.Null(result.BodySpan);
        Assert.Null(result.HeaderSpan);
        Assert.Null(result.FailureSpan);
    }

    private static MarkdownParseOptions Options(int maxInput = 1048576, int maxScan = 256,
        MarkdownFrontMatterRecovery recovery = MarkdownFrontMatterRecovery.None, MarkdownInputKind inputKind = MarkdownInputKind.Document,
        string profile = MarkdownProfile.Documentation) =>
        new(inputKind, recovery, maxInput, 1, 1, maxScan, profile);
}
