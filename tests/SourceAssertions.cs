using System.Collections;
using System.Reflection;
using Syntamark;

internal static class SourceAssertions
{
    internal static void ValidFacts(MarkdownDocument document, string raw)
    {
        var pending = new Stack<object>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        pending.Push(document);
        while (pending.TryPop(out var value))
        {
            if (value is SourceSpan range)
            {
                Assert.InRange(range.Start, 0, raw.Length);
                Assert.InRange(range.End, range.Start, raw.Length);
            }
            else if (value is MarkdownTextProjection projection)
                ValidProjection(projection, raw);
            else if (value is not string && seen.Add(value))
            {
                if (value is IEnumerable items)
                {
                    foreach (var item in items)
                        if (item is not null)
                            pending.Push(item);
                }
                else if (value.GetType().Namespace == nameof(Syntamark))
                {
                    foreach (var property in value.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
                        if (property.GetIndexParameters().Length == 0 && property.GetValue(value) is { } child)
                            pending.Push(child);
                }
            }
        }
    }

    private static void ValidProjection(MarkdownTextProjection projection, string raw)
    {
        var text = projection.Text;
        var position = 0;
        foreach (var segment in projection.SourceSegments)
        {
            Assert.NotNull(text);
            Assert.Equal(position, segment.DecodedSpan.Start);
            Assert.InRange(segment.DecodedSpan.End, position + 1, text.Length);
            if (segment.RawSpan is { } range)
            {
                Assert.InRange(range.End, range.Start, raw.Length);
                if (segment.Kind == MarkdownSegmentKind.Linear)
                    Assert.Equal(raw.Substring(range.Start, range.Length), text.Substring(position, segment.DecodedSpan.Length));
            }
            else
                Assert.Equal(MarkdownSegmentKind.Unknown, segment.Kind);
            position = segment.DecodedSpan.End;
        }
        Assert.Equal(text?.Length ?? 0, position);
    }
}
