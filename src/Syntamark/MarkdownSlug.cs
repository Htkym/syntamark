using System;
using System.Collections.Generic;
using System.Globalization;

namespace Syntamark;

public static class MarkdownSlug
{
    public static string Slugify(string text)
    {
        if (text is null)
            throw new ArgumentNullException(nameof(text));
        var title = text.Trim();
        var uppercase = false;
        var spaces = false;
        System.Text.StringBuilder? builder = null;
        for (var i = 0; i < title.Length; i++)
        {
            var c = title[i];
            if (c == ' ')
            {
                spaces = true;
                builder?.Append('-');
                continue;
            }
            var category = char.GetUnicodeCategory(title, i);
            var width = char.IsSurrogatePair(title, i) ? 2 : 1;
            uppercase |= category is UnicodeCategory.UppercaseLetter or UnicodeCategory.TitlecaseLetter;
            if (c == '-' || category is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
                or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
                or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.ConnectorPunctuation)
                builder?.Append(title, i, width);
            else
            {
                builder ??= new System.Text.StringBuilder(title, 0, i, title.Length).Replace(' ', '-');
            }
            i += width - 1;
        }
        var slug = builder?.ToString() ?? (spaces ? title.Replace(' ', '-') : title);
        return uppercase ? slug.ToLowerInvariant() : slug;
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
    private Dictionary<string, int>? nextSuffix;
    internal string Next(string basis)
    {
        context?.Scan((long)basis.Length * 2);
        if (used.Add(basis))
            return basis;
        nextSuffix ??= new(StringComparer.Ordinal);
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
