using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Gggs.Modules.Crm.Domain;

/// <summary>
/// The small piece of HTML a campaign email may hold, as the email editor writes it: paragraphs, bold,
/// italic, underline, lists, headings, links (a link with <c>class="btn"</c> shows as a button) and
/// images. <see cref="Clean"/> rebuilds whatever it is given from those parts alone - every other tag,
/// attribute, script or style is dropped and stray markup is encoded - so what is stored and sent can
/// only ever be that.
/// </summary>
public static partial class EmailHtml
{
    private static readonly HashSet<string> Plain = new(StringComparer.Ordinal) { "p", "br", "b", "strong", "i", "em", "u", "ul", "ol", "li", "h2", "h3", "blockquote", "div", "span" };
    private static readonly HashSet<string> Dropped = new(StringComparer.Ordinal) { "script", "style", "iframe", "object", "embed", "svg", "math", "head", "title", "template", "noscript", "textarea", "select" };

    /// <summary>The fields a person may write as <c>{{FirstName}}</c>; anything else stays as written.</summary>
    public static readonly IReadOnlyList<string> Fields = ["FirstName", "LastName", "FullName", "Company", "City", "Email", "SenderName"];

    public static string Clean(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var output = new StringBuilder(html.Length);
        int index = 0;
        while (index < html.Length)
        {
            char c = html[index];
            if (c == '<')
            {
                if (string.CompareOrdinal(html, index, "<!--", 0, 4) == 0)
                {
                    int end = html.IndexOf("-->", index + 4, StringComparison.Ordinal);
                    index = end < 0 ? html.Length : end + 3;
                    continue;
                }

                Match tag = TagPattern().Match(html, index);
                if (tag.Success)
                {
                    bool closing = tag.Groups[1].Length > 0;
                    string name = tag.Groups[2].Value.ToLowerInvariant();
                    index += tag.Length;
                    if (!closing && Dropped.Contains(name))
                    {
                        int end = html.IndexOf("</" + name, index, StringComparison.OrdinalIgnoreCase);
                        int close = end < 0 ? -1 : html.IndexOf('>', end);
                        index = close < 0 ? html.Length : close + 1;
                        continue;
                    }

                    output.Append(Tag(name, closing, tag.Groups[3].Value));
                    continue;
                }

                output.Append("&lt;");
                index++;
                continue;
            }

            if (c == '&')
            {
                Match entity = EntityPattern().Match(html, index);
                if (entity.Success)
                {
                    output.Append(entity.Value);
                    index += entity.Length;
                    continue;
                }

                output.Append("&amp;");
                index++;
                continue;
            }

            output.Append(c == '>' ? "&gt;" : c.ToString());
            index++;
        }

        return output.ToString().Trim();
    }

    /// <summary>The plain-text version: line breaks for blocks, bullets for list items, a link's address after its words.</summary>
    public static string Text(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        string text = BlockEnd().Replace(html, "\n");
        text = ListItem().Replace(text, "• ");
        text = Anchor().Replace(text, match =>
        {
            string url = WebUtility.HtmlDecode(match.Groups[1].Value);
            string words = AnyTag().Replace(match.Groups[2].Value, string.Empty).Trim();
            return string.IsNullOrEmpty(words) || WebUtility.HtmlDecode(words) == url ? url : $"{words} ({url})";
        });
        text = WebUtility.HtmlDecode(AnyTag().Replace(text, string.Empty)).Replace(' ', ' ');
        IEnumerable<string> lines = text.Split('\n').Select(line => line.Trim());
        return ExtraLines().Replace(string.Join('\n', lines), "\n\n").Trim();
    }

    /// <summary>Every link's address, in order: what a tracked click is turned back into.</summary>
    public static IReadOnlyList<string> Links(string html)
        => [.. Href().Matches(html ?? string.Empty).Select(match => WebUtility.HtmlDecode(match.Groups[1].Value))];

    /// <summary>The fields a text uses, as written between double braces.</summary>
    public static IReadOnlySet<string> FieldsIn(string? text)
        => new HashSet<string>(MergeField().Matches(text ?? string.Empty).Select(match => match.Groups[1].Value), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Fills in <c>{{Field}}</c> with what <paramref name="value"/> gives; a field it cannot fill stays
    /// as written. Values are encoded for HTML when <paramref name="html"/> is set.
    /// </summary>
    public static string Merge(string text, Func<string, string?> value, bool html)
    {
        ArgumentNullException.ThrowIfNull(value);
        return MergeField().Replace(text ?? string.Empty, match => value(match.Groups[1].Value) is { } filled
            ? (html ? WebUtility.HtmlEncode(filled) : filled)
            : match.Value);
    }

    private static string Tag(string name, bool closing, string attributes)
    {
        if (Plain.Contains(name))
        {
            return name == "br" ? (closing ? string.Empty : "<br>") : closing ? $"</{name}>" : $"<{name}>";
        }

        if (name == "a")
        {
            if (closing)
            {
                return "</a>";
            }

            Dictionary<string, string> values = Attributes(attributes);
            string? href = SafeUrl(values.GetValueOrDefault("href"), mailto: true);
            bool button = values.GetValueOrDefault("class")?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("btn", StringComparer.Ordinal) == true;
            return href is null ? "<a>" : $"<a href=\"{WebUtility.HtmlEncode(href)}\"{(button ? " class=\"btn\"" : string.Empty)}>";
        }

        if (name == "img" && !closing)
        {
            Dictionary<string, string> values = Attributes(attributes);
            string? src = SafeUrl(values.GetValueOrDefault("src"), mailto: false);
            return src is null ? string.Empty : $"<img src=\"{WebUtility.HtmlEncode(src)}\" alt=\"{WebUtility.HtmlEncode(values.GetValueOrDefault("alt") ?? string.Empty)}\">";
        }

        return string.Empty;
    }

    private static Dictionary<string, string> Attributes(string text)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Attribute().Matches(text))
        {
            string value = match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Success ? match.Groups[3].Value : match.Groups[4].Value;
            values.TryAdd(match.Groups[1].Value, WebUtility.HtmlDecode(value));
        }

        return values;
    }

    private static string? SafeUrl(string? value, bool mailto)
    {
        string url = (value ?? string.Empty).Trim();
        if (url.Length is 0 or > 2000 || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            return null;
        }

        return uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp || (mailto && uri.Scheme == Uri.UriSchemeMailto) ? url : null;
    }

    [GeneratedRegex("""\G<(/?)([a-zA-Z][a-zA-Z0-9]*)((?:\s+[a-zA-Z_:][-a-zA-Z0-9_:.]*(?:\s*=\s*(?:"[^"]*"|'[^']*'|[^\s"'=<>`]+))?)*)\s*/?>""")]
    private static partial Regex TagPattern();

    [GeneratedRegex("""([a-zA-Z_:][-a-zA-Z0-9_:.]*)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'=<>`]+)))?""")]
    private static partial Regex Attribute();

    [GeneratedRegex(@"\G&(?:#[0-9]{1,7}|#[xX][0-9a-fA-F]{1,6}|[a-zA-Z][a-zA-Z0-9]{1,31});")]
    private static partial Regex EntityPattern();

    [GeneratedRegex(@"</(?:p|div|h2|h3|li|blockquote|ul|ol)>|<br>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();

    [GeneratedRegex("<li>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItem();

    [GeneratedRegex("""<a href="([^"]*)"[^>]*>(.*?)</a>""", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Anchor();

    [GeneratedRegex("<a href=\"([^\"]*)\"")]
    private static partial Regex Href();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ExtraLines();

    [GeneratedRegex(@"\{\{\s*([A-Za-z]+)\s*\}\}")]
    private static partial Regex MergeField();
}
