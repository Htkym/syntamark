using System.Globalization;
using System.Text;
using Syntamark;
using static Syntamark.MarkdownSyntaxKind;

internal static class SyntaxHtml
{
    internal static string Render(MarkdownSyntaxNode node) => node.Kind switch
    {
        Document => Children(node),
        Paragraph => "<p>" + Children(node) + "</p>\n",
        Heading => $"<h{node.HeadingLevel}>{Children(node)}</h{node.HeadingLevel}>\n",
        ThematicBreak => "<hr />\n",
        FencedCodeBlock or IndentedCodeBlock => Code(node),
        BlockQuote => "<blockquote>\n" + Children(node) + "</blockquote>\n",
        HtmlBlock or HtmlInline => node.Text!,
        OrderedList or UnorderedList => List(node),
        Text => Escape(node.Text!),
        CodeSpan => "<code>" + Escape(node.Text!) + "</code>",
        HardLineBreak => "<br />\n",
        SoftLineBreak => "\n",
        Emphasis => "<em>" + Children(node) + "</em>",
        StrongEmphasis => "<strong>" + Children(node) + "</strong>",
        Image or Link or Autolink => Anchor(node),
        _ => throw new NotSupportedException("Unexpected CommonMark node " + node.Kind),
    };

    private static string Children(MarkdownSyntaxNode node) => string.Concat(node.Children.Select(Render));

    private static string Code(MarkdownSyntaxNode node)
    {
        var language = node.CodeInfo?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return "<pre><code" + (language is null ? "" : " class=\"language-" + Escape(language) + "\"") + ">"
            + Escape(node.Text!) + "</code></pre>\n";
    }

    private static string List(MarkdownSyntaxNode node)
    {
        var tag = node.Kind == OrderedList ? "ol" : "ul";
        var start = node.OrderedListStart is { } value && value != 1 ? $" start=\"{value.ToString(CultureInfo.InvariantCulture)}\"" : "";
        var output = new StringBuilder($"<{tag}{start}>\n");
        foreach (var item in node.Children)
        {
            if (item.Kind != ListItem || item.TaskChecked.HasValue)
                throw new NotSupportedException("Expected a CommonMark list item.");
            output.Append("<li>");
            for (var i = 0; i < item.Children.Count; i++)
            {
                var child = item.Children[i];
                if (node.IsTightList == true && child.Kind == Paragraph)
                {
                    output.Append(Children(child));
                    if (i + 1 < item.Children.Count)
                        output.Append('\n');
                }
                else
                {
                    if (i == 0)
                        output.Append('\n');
                    output.Append(Render(child));
                }
            }
            output.Append("</li>\n");
        }
        return output.Append("</" + tag + ">\n").ToString();
    }

    private static string Anchor(MarkdownSyntaxNode node)
    {
        var suffix = node.Title is null ? "" : " title=\"" + Escape(node.Title) + "\"";
        var url = Escape(Href(node.Target!));
        if (node.Kind == Image)
            return "<img src=\"" + url + "\" alt=\"" + Escape(Plain(node)) + "\"" + suffix + " />";
        var label = node.Kind == Autolink ? Escape(node.Text!) : Children(node);
        return "<a href=\"" + url + "\"" + suffix + ">" + label + "</a>";
    }

    private static string Plain(MarkdownSyntaxNode node) => string.Concat(node.Children.Select(child => child.Kind switch
    {
        Text or CodeSpan or Autolink => child.Text!,
        SoftLineBreak or HardLineBreak => "\n",
        HtmlInline => "",
        Emphasis or StrongEmphasis or Link or Image => Plain(child),
        _ => throw new NotSupportedException("Unexpected image label node " + child.Kind),
    }));

    private static string Escape(string text) => text.Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal);

    private static string Href(string text)
    {
        var output = new StringBuilder();
        foreach (var value in Encoding.UTF8.GetBytes(text))
            if (value < 128 && (char.IsAsciiLetterOrDigit((char)value) || "!#$%&'()*+,-./:;=?@_~".Contains((char)value)))
                output.Append((char)value);
            else
                output.Append('%').Append(value.ToString("X2", CultureInfo.InvariantCulture));
        return output.ToString();
    }
}
