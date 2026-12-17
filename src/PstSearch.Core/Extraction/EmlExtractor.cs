using System.Text;
using MimeKit;

namespace PstSearch.Core.Extraction;

/// <summary>.eml attachments: headers, text body and attachment names.</summary>
public static class EmlExtractor
{
    public static string Extract(byte[] data)
    {
        var msg = MimeMessage.Load(new MemoryStream(data));
        var sb = new StringBuilder();
        sb.AppendLine(msg.Subject);
        sb.AppendLine(msg.From.ToString());
        sb.AppendLine(msg.To.ToString());
        sb.AppendLine(msg.Cc.ToString());
        sb.AppendLine(msg.TextBody ?? (msg.HtmlBody != null ? HtmlText.ToPlainText(msg.HtmlBody) : ""));
        foreach (var a in msg.Attachments)
            if (a is MimePart p && p.FileName != null) sb.AppendLine(p.FileName);
        return sb.ToString();
    }
}
