using System;
using System.Collections.Generic;

namespace Syntamark;

public static class MarkdownSlug
{
    public static string Slugify(string text)
    {
        if (text is null)
            throw new ArgumentNullException(nameof(text));
        var lower = text.Trim();
        for (var i = 0; i < lower.Length; i++)
        {
            if (!char.IsUpper(lower[i]) && !char.IsHighSurrogate(lower[i])
                && char.GetUnicodeCategory(lower[i]) != System.Globalization.UnicodeCategory.TitlecaseLetter)
                continue;
            lower = lower.ToLowerInvariant();
            break;
        }
        System.Text.StringBuilder? builder = null;
        for (var i = 0; i < lower.Length; i++)
        {
            var c = lower[i];
            var width = char.IsSurrogatePair(lower, i) ? 2 : 1;
            if (c is '-' or '_' || char.IsLetterOrDigit(lower, i)
                || char.GetUnicodeCategory(lower, i) is System.Globalization.UnicodeCategory.NonSpacingMark
                    or System.Globalization.UnicodeCategory.SpacingCombiningMark or System.Globalization.UnicodeCategory.ConnectorPunctuation)
                builder?.Append(lower, i, width);
            else
            {
                builder ??= new System.Text.StringBuilder(lower, 0, i, lower.Length);
                if (c == ' ')
                    builder.Append('-');
            }
            i += width - 1;
        }
        return builder?.ToString() ?? lower;
    }

    /// <summary>Assigns unique slugs across a document, suffixing duplicates with -1, -2, ....</summary>
    public static IReadOnlyList<string> Assign(IReadOnlyList<string> texts)
    {
        if (texts is null)
            throw new ArgumentNullException(nameof(texts));
        var allocator = new AnchorIds();
        var result = new string[texts.Count];
        for (var index = 0; index < texts.Count; index++)
            result[index] = allocator.Next(Slugify(texts[index]));

        return result;
    }

}

internal sealed class AnchorIds(ParseContext? context = null)
{
    private readonly HashSet<string> used = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> nextSuffix = new(StringComparer.Ordinal);
    internal string Next(string basis)
    {
        context?.Scan((long)basis.Length * 2);
        if (used.Add(basis))
            return basis;
        var suffix = nextSuffix.TryGetValue(basis, out var next) ? next : 1;
        while (true)
        {
            context?.Scan(((long)basis.Length + 11) * 2);
            var candidate = basis + "-" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
            suffix = checked(suffix + 1);
            if (!used.Add(candidate))
                continue;
            nextSuffix[basis] = suffix;
            return candidate;
        }
    }
}
