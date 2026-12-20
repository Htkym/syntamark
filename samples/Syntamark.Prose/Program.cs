using System.Text.Json;
using Syntamark;
using Syntamark.Prose.Sample;

// Independent synthetic fixture: no Yomiyasu input or personal document is copied here.
var raw = string.Join("\r\n", new[]
{
    "# 見出し &amp; 絵😀", "", "段落の\\*印と[案内](/docs)。", "",
    "> 引用の文。", "> 次の行。", "", "- 項目の文。", "",
    "前 `機密` 後 ![画像の代替](img.png) 続 <https://example.test> 終。", "",
    "文<span>中</span>末。", "", "```txt", "隠すコード", "```", "",
    "    隠す字下げ", "", "<div>", "隠すHTML", "</div>", "", "[参照][r]。", "", "[r]: /target", "",
});
var documentation = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
if (args.Length is 3 or 4 && args[0] == "--yomiyasu")
{
    var python = args[1];
    var lintScript = args[2];
    var sourceId = args.Length == 4 ? args[3] : "synthetic.md";
    if (args.Length == 4)
        raw = new System.Text.UTF8Encoding(false, true).GetString(File.ReadAllBytes(sourceId));
    var sourceVersion = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)));
    var document = MarkdownParser.Parse(raw, "prose-sample", sourceId, sourceVersion, documentation);
    var selected = document.ExtractProseSegments();
    var diagnostics = await YomiyasuBridge.RunAsync(selected, python, lintScript, CancellationToken.None);
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        sourceId,
        sourceVersion,
        document.Status,
        document.Coverage,
        checkedSegments = selected.Count,
        selected.Exclusions,
        diagnostics,
        automaticEdits = false,
    }));
    return;
}
if (args.Length != 0)
    throw new ArgumentException("Use --yomiyasu <python-executable> <yomiyasu_lint.py> [input.md], or no arguments for self-checks.");
var facts = MarkdownParser.Parse(raw, "prose-sample", "japanese.md");
var selection = facts.ExtractProseSegments();
string[] expected = ["見出し & 絵😀", "段落の*印と案内。", "引用の文。\n次の行。", "項目の文。",
    "前 ", " 後 ", " 続 ", " 終。", "文", "中", "末。", "参照。"];
Check(selection.HasSyntax && selection.Select(segment => segment.Text).SequenceEqual(expected),
    "Expected prose includes labels, headings, quote/list text and preserves gaps around excluded content.");
Check(selection.Exclusions.Count(item => item.Reason == "code-block") == 2
    && selection.Exclusions.Count(item => item.Reason == "inline-code") == 1
    && selection.Exclusions.Count(item => item.Reason == "image-alt") == 1
    && selection.Exclusions.Count(item => item.Reason == "autolink") == 1
    && selection.Exclusions.Count(item => item.Reason == "html-block") == 1
    && selection.Exclusions.Count(item => item.Reason == "html-token") == 2
    && selection.Exclusions.Count(item => item.Reason == "reference-definition") == 1,
    "Excluded ranges report their individual caller-policy reasons.");
Check(facts.Status == MarkdownParseStatus.Complete
    && facts.Coverage.DecodedMapping == MarkdownCoverageState.Partial,
    "Selection retains the parser's separate status and HTML projection coverage.");

var heading = selection[0];
CheckMap(heading, new SourceSpan(4, 1), new SourceSpan(6, 5), "&amp;", 1, 7, MarkdownMappingPrecision.CoveringTokens);
CheckMap(heading, new SourceSpan(7, 2), new SourceSpan(13, 2), "😀", 1, 14, MarkdownMappingPrecision.Exact);
CheckMap(selection[1], new SourceSpan(3, 1), new SourceSpan(22, 2), "\\*", 3, 4, MarkdownMappingPrecision.CoveringTokens);
var quote = selection.Single(segment => segment.Text.StartsWith("引用", StringComparison.Ordinal));
CheckMap(quote, new SourceSpan(6, 1), new SourceSpan(raw.IndexOf("次の行。", StringComparison.Ordinal), 1),
    "次", 6, 3, MarkdownMappingPrecision.Exact);
var crossLine = quote.Map(new SourceSpan(3, 5));
Check(crossLine.RawFragments.Count == 2 && string.Concat(crossLine.RawFragments.Select(Slice)) == "文。\r\n次の"
    && crossLine.Precision == MarkdownMappingPrecision.CoveringTokens, "A quote-prefix gap stays multiple diagnostic fragments.");
var afterCode = selection.Single(segment => segment.Text == " 後 ");
CheckMap(afterCode, new SourceSpan(1, 1), new SourceSpan(raw.IndexOf("後", StringComparison.Ordinal), 1),
    "後", 10, 8, MarkdownMappingPrecision.Exact);
Throws<ArgumentOutOfRangeException>(() => afterCode.Map(new SourceSpan(afterCode.Text.Length, 1)));

const string frontMatter = "---\r\ntitle: hidden\r\n---\r\n# 本文\r\n";
var docsFrontMatter = MarkdownParser.Parse(frontMatter, "prose-sample", "frontmatter.md", options: documentation).ExtractProseSegments();
Check(docsFrontMatter.Single().Text == "本文"
    && docsFrontMatter.Exclusions.Single().Reason == "frontmatter", "Parsed documentation front matter is excluded explicitly.");
var standardFrontMatter = MarkdownParser.Parse(frontMatter, "prose-sample", "literal-yaml.md").ExtractProseSegments();
Check(standardFrontMatter.Facts.FrontMatter.State == MarkdownFrontMatterState.Absent
    && standardFrontMatter.Exclusions.All(item => item.Reason != "frontmatter")
    && standardFrontMatter.Any(segment => segment.Text.Contains("title: hidden", StringComparison.Ordinal)),
    "CommonMark treats YAML-looking text as ordinary Markdown; this sample adds no second front-matter parser.");

const string table = "| 見出し |\r\n| --- |\r\n| 本文 |\r\n";
var docsTable = MarkdownParser.Parse(table, "prose-sample", "table.md", options: documentation).ExtractProseSegments();
Check(docsTable.Select(segment => segment.Text).SequenceEqual(new[] { "見出し", "本文" })
    && docsTable.All(segment => segment.Kind == "tableCell"), "GFM table cells remain independently inspectable prose.");
var standardTable = MarkdownParser.Parse(table, "prose-sample", "literal-table.md").ExtractProseSegments();
Check(standardTable.Single().Kind == "paragraph" && standardTable.Single().Text == "| 見出し |\n| --- |\n| 本文 |",
    "CommonMark table-looking text remains a literal paragraph.");
var gaps = MarkdownParser.Parse("A`x`B![](/image)C", "prose-sample", "gaps.md").ExtractProseSegments();
Check(gaps.Select(segment => segment.Text).SequenceEqual(new[] { "A", "B", "C" }), "No fake ABC sentence is joined across excluded or empty-alt gaps.");
var bareUrl = MarkdownParser.Parse("裸URL https://example.test を残す。", "prose-sample", "bare-url.md").ExtractProseSegments();
Check(bareUrl.Single().Text.Contains("https://example.test", StringComparison.Ordinal), "Bare URL detection remains an external editorial policy.");
var rejected = MarkdownParser.Parse("long", "prose-sample", "limit.md", options: new MarkdownParseOptions(maxInputUtf16: 1)).ExtractProseSegments();
Check(!rejected.HasSyntax && rejected.Facts.Status == MarkdownParseStatus.Failed
    && rejected.Exclusions.Single().Reason == "syntax-unavailable", "A missing tree is not a successful empty prose document.");
using var canceled = new CancellationTokenSource();
canceled.Cancel();
Throws<OperationCanceledException>(() => facts.ExtractProseSegments(cancellationToken: canceled.Token));

var coordinates = new TextCoordinateIndex("\uFEFFA😀\r\nB\rC\n", normalize: true);
Check(coordinates.Text == "A😀\nB\nC\n"
    && coordinates.ToRaw(1, 1) == new SourceSpan(2, 2)
    && coordinates.ToRaw(2, 1) == new SourceSpan(4, 2)
    && coordinates.ToUnicodeScalarOffset(2) == 1
    && coordinates.ToUnicodeScalarOffset(6) == 3, "BOM/EOL normalization and Python code-point positions are separate from raw UTF-16.");
Throws<ArgumentException>(() => coordinates.ToUnicodeScalarOffset(3));
Throws<ArgumentException>(() => coordinates.ToUnicodeScalarOffset(5));
Throws<ArgumentException>(() => coordinates.ToUnicodeScalarOffset(0));
Check(coordinates.ToRawLine(1) == new SourceSpan(1, 3)
    && coordinates.ToRawLine(2) == new SourceSpan(6, 1), "A lint line maps through BOM, CRLF and supplementary characters.");
using var lineFinding = JsonDocument.Parse("{\"rule\":\"fixture\",\"severity\":\"info\",\"message\":\"line only\",\"line\":1}");
var mappedLine = YomiyasuBridge.Map(quote, new TextCoordinateIndex(quote.Text, normalize: true), lineFinding.RootElement);
Check(mappedLine.RawFragments.Count != 0 && mappedLine.Precision == MarkdownMappingPrecision.CoveringTokens
    && string.Concat(mappedLine.RawFragments.Select(Slice)) == "引用の文。", "Line-only lint diagnostics retain diagnostic precision and the original quote text.");
Console.WriteLine(JsonSerializer.Serialize(new
{
    status = "PASS",
    profile = facts.ProfileId,
    parserVersion = facts.ParserVersion,
    prose = selection.Select(segment => segment.Text),
    exclusions = selection.Exclusions.Select(item => new { item.Reason, item.RawSpan }),
    checks = "Japanese/CRLF/entity/escape/emoji/quote fragments/code/image/HTML/reference/frontmatter/table/gaps/cancel/Python-coordinate boundaries/lint-line mapping",
    actualYomiyasuAdoption = false,
}));

string Slice(SourceSpan span) => raw.Substring(span.Start, span.Length);
void CheckMap(ProseSegment segment, SourceSpan local, SourceSpan expectedRaw, string expectedSlice, int line, int column, MarkdownMappingPrecision precision)
{
    var result = segment.Map(local);
    Check(result.RawFragments.SequenceEqual(new[] { expectedRaw }) && result.Precision == precision
        && Slice(expectedRaw) == expectedSlice && facts.GetLinePosition(expectedRaw.Start) == new MarkdownLinePosition(line, column),
        "Independent raw diagnostic expectation: " + expectedSlice);
}
static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
static void Throws<T>(Action action) where T : Exception
{
    try
    {
        action();
    }
    catch (T)
    {
        return;
    }
    throw new InvalidOperationException("Expected " + typeof(T).Name);
}
