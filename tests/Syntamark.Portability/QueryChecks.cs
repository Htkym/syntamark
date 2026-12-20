using System.Text.Json;
using Syntamark;

public sealed class QueryChecks
{
    [Fact]
    public void ConcurrentMapAndLineLookupsMatchSequentialResults()
    {
        var crlf = MarkdownParser.Parse("a\r\nb", "query", "crlf", cancellationToken: TestContext.Current.CancellationToken);
        var expected = new[] { (1, 1), (1, 2), (2, 1), (2, 1), (2, 2) };
        foreach (var offset in Enumerable.Range(0, expected.Length))
            Assert.True(crlf.GetLinePosition(offset) == new MarkdownLinePosition(expected[offset].Item1, expected[offset].Item2),
                "CRLF boundary " + offset);
        var options = new MarkdownParseOptions(profileId: MarkdownProfile.Documentation);
        foreach (var raw in Inputs())
        {
            var fresh = MarkdownParser.Parse(raw, "query", "fixture", options: options, cancellationToken: TestContext.Current.CancellationToken);
            var expectedSnapshot = Snapshot(MarkdownParser.Parse(raw, "query", "fixture", options: options, cancellationToken: TestContext.Current.CancellationToken), raw.Length);
            Parallel.For(0, 16, _ => Assert.True(Snapshot(fresh, raw.Length) == expectedSnapshot, "Concurrent cold query initialization"));
        }
        foreach (var offset in new[] { -1, 5 })
        {
            try
            {
                crlf.GetLinePosition(offset);
                throw new InvalidOperationException("Out-of-range query accepted");
            }
            catch (ArgumentOutOfRangeException exception)
            {
                Assert.NotNull(exception.ParamName);
            }
        }
    }

    private static string Snapshot(MarkdownDocument document, int rawLength)
    {
        var projections = document.Headings.Select(heading => heading.Text)
            .Concat(document.TextRegions.Select(region => region.Content))
            .Concat(document.Links.Select(link => link.Label))
            .Concat(document.Fences.Select(fence => fence.Content));
        var projected = projections.Select(projection => new
        {
            projection.Text,
            queries = projection.Text is null ? new[] { new { start = 100, length = 1, mapped = projection.Map(new SourceSpan(100, 1)) } }
                : Enumerable.Range(0, projection.Text.Length + 1)
                    .SelectMany(start => Enumerable.Range(0, projection.Text.Length - start + 1)
                        .Select(length => new { start, length, mapped = projection.Map(new SourceSpan(start, length)) })).ToArray()
        }).ToArray();
        var positions = Enumerable.Range(0, rawLength + 1).Select(document.GetLinePosition).ToArray();
        Assert.True(positions.SequenceEqual(Enumerable.Range(0, rawLength + 1).Select(document.GetLinePosition)), "Repeated indexed positions");
        return JsonSerializer.Serialize(new { document.Status, projected, positions });
    }

    private static string[] Inputs() => new[]
    {
        "", "a\r\nb\nc\rd", "\r\n\r\r\n\n",
        "\uFEFF# A&amp;\\*😀\r\n\r\n> a\r\n> b\r\n\r\n    code\r\n",
        "| H |\n| - |\n| a\\|b [x]() |\n", "<Widget> body\n", "` one\r\ntwo `\n",
    };
}
