using System.Text;
using System.Text.RegularExpressions;
using CsCheck;
using Syntamark;

public sealed class CoordinateTests
{
    [Fact]
    public void UnicodeBoundariesRoundTrip()
    {
        var scalar = Gen.Int[0, 0x10ffff].Where(Rune.IsValid).Select(char.ConvertFromUtf32);
        var common = Gen.OneOf<string>("\uFEFF", "\r", "\n", "\r\n", "a", "文", "😀", "e\u0301", "👩‍💻");
        Gen.OneOf<string>(scalar, common).Array[0, 24].Sample(parts =>
        {
            var raw = string.Concat(parts);
            Verify(raw, false);
            Verify(raw, true);
        }, iter: 10_000);
    }

    private static void Verify(string raw, bool normalize)
    {
        var index = new TextCoordinateIndex(raw, normalize);
        var start = normalize && raw.StartsWith('\uFEFF') ? 1 : 0;
        var display = raw[start..];
        var expected = normalize ? display.Replace("\r\n", "\n").Replace('\r', '\n') : display;
        Assert.Equal(expected, index.Text);
        Assert.Equal(expected.EnumerateRunes().Count(), index.UnicodeScalarLength);
        Assert.Equal(Encoding.UTF8.GetByteCount(expected), index.Utf8ByteLength);

        var lines = Regex.Split(display, "\r\n?|\n");
        Assert.Equal(lines.Length, index.LineCount);
        var origin = start;
        for (var line = 1; line <= lines.Length; line++)
        {
            var text = lines[line - 1];
            Assert.Equal(new SourceSpan(origin, text.Length), index.ToRawLine(line));
            var end = origin + text.Length;
            var crlf = raw.AsSpan(end).StartsWith("\r\n");
            var last = !normalize && crlf ? end + 1 : end;
            for (var i = origin; i <= last; i++)
            {
                var position = new MarkdownLinePosition(line, i - origin + 1);
                Assert.Equal(position, index.GetLinePosition(i));
                Assert.Equal(i, index.GetUtf16Offset(position));
                if (i < raw.Length && char.IsLowSurrogate(raw[i]))
                    continue;
                var prefix = raw[start..i];
                if (normalize)
                    prefix = prefix.Replace("\r\n", "\n").Replace('\r', '\n');
                var scalars = prefix.EnumerateRunes().Count();
                var bytes = Encoding.UTF8.GetByteCount(prefix);
                Assert.Equal(bytes, index.ToUtf8ByteOffset(i));
                Assert.Equal(i, index.FromUtf8ByteOffset(bytes));
                Assert.Equal(scalars, index.ToUnicodeScalarOffset(i));
                Assert.Equal(i, index.ToUtf16Offset(scalars));
                Assert.Equal(new SourceSpan(start, i - start), index.ToRaw(0, scalars));
            }
            origin = end + (crlf ? 2 : 1);
        }
    }

    [Fact]
    public void InvalidBoundariesCannotSelectPartOfAScalarOrNormalizedTerminator()
    {
        var index = new TextCoordinateIndex("\uFEFF😀\r\nあ", normalize: true);
        Assert.ThrowsAny<ArgumentException>(() => index.ToUnicodeScalarOffset(0));
        Assert.ThrowsAny<ArgumentException>(() => index.ToUtf8ByteOffset(2));
        Assert.ThrowsAny<ArgumentException>(() => index.ToUnicodeScalarOffset(4));
        foreach (var offset in new[] { 1, 2, 3, 6, 7 })
            Assert.ThrowsAny<ArgumentException>(() => index.FromUtf8ByteOffset(offset));
        Assert.Throws<ArgumentOutOfRangeException>(() => index.ToRaw(1, int.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => index.GetUtf16Offset(new(2, 3)));
        Assert.Throws<ArgumentOutOfRangeException>(() => index.ToRawLine(0));

        const string invalid = "a\r\n\uD800";
        Assert.Throws<ArgumentException>(() => new TextCoordinateIndex(invalid, normalize: true));
        var diagnosticIndex = new TextCoordinateIndex(invalid);
        Assert.Equal(new MarkdownLinePosition(2, 1), diagnosticIndex.GetLinePosition(3));
        Assert.Throws<InvalidOperationException>(() => diagnosticIndex.ToUtf16Offset(0));
    }

    [Fact]
    public void ProseFiltersProtectLabelsAndCodeInsideTableCells()
    {
        const string raw = "---\ntitle: hidden\n---\n# Heading\n\nA[visible](/secret)B\n\n| Title |\n| --- |\n| 左`secret`右![hidden](url)末 |\n";
        var token = TestContext.Current.CancellationToken;
        var doc = MarkdownParser.Parse(raw, "prose", "table", options: new MarkdownParseOptions(profileId: MarkdownProfile.Documentation), cancellationToken: token);
        var prose = doc.ExtractProseSegments(cancellationToken: token);
        Assert.Equal(["Heading", "AvisibleB", "Title", "左", "右", "末"], prose.Select(segment => segment.Text));
        var last = prose[^1].Map(new SourceSpan(0, 1));
        Assert.Equal(new SourceSpan(raw.IndexOf('末'), 1), Assert.Single(last.RawFragments));
        var paragraphs = doc.ExtractProseSegments(new() { IncludeHeadings = false, IncludeLinkLabels = false, IncludeTableCells = false }, token);
        Assert.Equal(["A", "B"], paragraphs.Select(segment => segment.Text));
        var withoutParagraphs = doc.ExtractProseSegments(new() { IncludeParagraphs = false }, token);
        Assert.Equal(["Heading", "Title", "左", "右", "末"], withoutParagraphs.Select(segment => segment.Text));
    }
}
