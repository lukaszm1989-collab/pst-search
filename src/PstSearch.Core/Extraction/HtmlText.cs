using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace PstSearch.Core.Extraction;

public static partial class HtmlText
{
    public static string Decode(byte[] bytes, Encoding? encoding)
    {
        TextDecoding.EnsureCodePages();
        // Honour a charset declared in the HTML itself.
        var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 4096));
        var m = CharsetRegex().Match(head);
        if (m.Success)
        {
            try { return Encoding.GetEncoding(m.Groups[1].Value).GetString(bytes); } catch { }
        }
        return encoding != null ? encoding.GetString(bytes) : TextDecoding.Decode(bytes);
    }

    public static string ToPlainText(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        foreach (var node in doc.DocumentNode.SelectNodes("//script|//style|//head") ?? Enumerable.Empty<HtmlNode>())
            node.Remove();

        var sb = new StringBuilder();
        Walk(doc.DocumentNode, sb);
        return WhitespaceRegex().Replace(sb.ToString(), m => m.Value.Contains('\n') ? "\n" : " ").Trim();
    }

    private static readonly HashSet<string> BlockTags = new(StringComparer.OrdinalIgnoreCase)
    { "p", "div", "br", "tr", "li", "h1", "h2", "h3", "h4", "h5", "h6", "table", "blockquote", "hr" };

    private static void Walk(HtmlNode node, StringBuilder sb)
    {
        if (node.NodeType == HtmlNodeType.Text)
        {
            sb.Append(WebUtility.HtmlDecode(node.InnerText));
            return;
        }
        if (node.NodeType == HtmlNodeType.Comment) return;
        foreach (var child in node.ChildNodes) Walk(child, sb);
        if (BlockTags.Contains(node.Name)) sb.Append('\n');
        else if (node.Name is "td" or "th") sb.Append('\t');
    }

    [GeneratedRegex("charset\\s*=\\s*[\"']?([A-Za-z0-9_\\-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex CharsetRegex();

    [GeneratedRegex("\\s+")]
    private static partial Regex WhitespaceRegex();
}
