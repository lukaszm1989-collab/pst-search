using System.Reflection;
using System.Text;
using PstSearch.Core.Extraction;
using PstSearch.Core.Model;
using XstReader;
using XstReader.ElementProperties;

namespace PstSearch.Core.Pst;

/// <summary>
/// Reads messages from a PST/OST file with XstReader.Api. The file is opened read only and read
/// node by node, so files of tens of GB are processed without loading them into memory.
/// </summary>
public sealed class PstMailSource : IMailSource
{
    /// <summary>Attachments bigger than this are indexed by name only.</summary>
    public long MaxAttachmentBytes { get; init; } = 100L * 1024 * 1024;

    /// <summary>How deep embedded e-mails (e-mail attached to an e-mail) are followed.</summary>
    public int MaxEmbeddedDepth { get; init; } = 3;

    private readonly XstFile _file;

    public PstMailSource(string pstPath)
    {
        TextDecoding.EnsureCodePages();
        SourcePath = Path.GetFullPath(pstPath);
        _file = new XstFile(SourcePath);
    }

    public string SourcePath { get; }

    /// <summary>Folder currently being read (for progress display).</summary>
    public string CurrentFolder { get; private set; } = "";

    public long EstimateMessageCount()
    {
        long total = 0;
        foreach (var (folder, _) in EnumerateFolders(_file.RootFolder, ""))
        {
            try { total += folder.ContentCount; } catch { /* broken folder: ignore in estimate */ }
        }
        return total;
    }

    public IEnumerable<MailItem> ReadMessages(
        Func<string, bool> shouldLoad,
        Action<string> onSkipped,
        Action<string, Exception> onError,
        CancellationToken cancellationToken)
    {
        var sourceKey = SourceKey.For(SourcePath);

        foreach (var (folder, folderPath) in EnumerateFolders(_file.RootFolder, ""))
        {
            cancellationToken.ThrowIfCancellationRequested();
            CurrentFolder = folderPath;

            List<XstMessage> messages;
            try
            {
                messages = folder.Messages.ToList();
            }
            catch (Exception ex)
            {
                onError($"{folderPath}", ex);
                continue;
            }

            var folderNid = NidOf(folder);
            foreach (var message in messages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var id = MessageId.Format(sourceKey, folderNid, NidOf(message));

                if (!shouldLoad(id))
                {
                    onSkipped(id);
                    continue;
                }

                MailItem? item = null;
                try
                {
                    item = ReadMessage(message, id, folderPath);
                }
                catch (Exception ex)
                {
                    onError($"{folderPath} / {SafeSubject(message)}", ex);
                }
                finally
                {
                    // XstReader caches properties per element; release them to keep memory flat.
                    try { message.ClearContents(); } catch { }
                }

                if (item != null)
                    yield return item;
            }

            try { folder.ClearContents(); } catch { }
        }
    }

    private MailItem ReadMessage(XstMessage message, string id, string folderPath)
    {
        var attachments = new List<MailAttachment>();
        CollectAttachments(message, attachments, depth: 0, namePrefix: "");

        return new MailItem
        {
            Id = id,
            SourcePath = SourcePath,
            FolderPath = folderPath,
            Subject = message.Subject ?? "",
            FromName = message.From ?? "",
            FromAddress = SenderAddress(message),
            To = message.To ?? "",
            Cc = message.Cc ?? "",
            Bcc = StringProp(message, PropertyCanonicalName.PidTagDisplayBcc),
            Date = message.Date,
            Body = BodyText(message),
            Attachments = attachments,
        };
    }

    private void CollectAttachments(XstMessage message, List<MailAttachment> into, int depth, string namePrefix)
    {
        List<XstAttachment> all;
        try { all = message.Attachments.ToList(); }
        catch { return; }

        for (int i = 0; i < all.Count; i++)
        {
            var att = all[i];
            try
            {
                if (att.IsFile)
                {
                    if (att.Hide) continue; // inline images of the HTML body, signatures etc.
                    var name = string.IsNullOrWhiteSpace(att.LongFileName) ? att.DisplayName ?? $"zalacznik{i}" : att.LongFileName;
                    var a = new MailAttachment { Index = depth == 0 ? i : -1, FileName = namePrefix + name, Size = att.Size };
                    if (att.Size <= MaxAttachmentBytes)
                    {
                        using var ms = new MemoryStream(Math.Max(0, att.Size));
                        att.SaveToStream(ms);
                        a.Content = ms.ToArray();
                    }
                    into.Add(a);
                }
                else if (att.IsEmail && depth < MaxEmbeddedDepth)
                {
                    var inner = att.AttachedEmailMessage;
                    if (inner == null) continue;
                    var subject = inner.Subject ?? "";
                    var text = new StringBuilder()
                        .AppendLine(subject)
                        .AppendLine(inner.From)
                        .AppendLine(inner.To)
                        .AppendLine(BodyText(inner))
                        .ToString();
                    into.Add(new MailAttachment
                    {
                        Index = depth == 0 ? i : -1,
                        FileName = namePrefix + (string.IsNullOrWhiteSpace(att.DisplayName) ? subject + ".msg" : att.DisplayName),
                        Size = att.Size,
                        Text = text,
                    });
                    CollectAttachments(inner, into, depth + 1, namePrefix + subject + " > ");
                }
            }
            catch
            {
                // One broken attachment must not lose the whole message.
            }
        }
    }

    /// <summary>
    /// Plain text of the body. Prefers the stored plain text (cheap), then HTML converted to text,
    /// then RTF converted to text.
    /// </summary>
    private static string BodyText(XstMessage message)
    {
        var plain = StringProp(message, PropertyCanonicalName.PidTagBody);
        if (!string.IsNullOrWhiteSpace(plain)) return plain;

        try
        {
            var htmlValue = message.Properties[PropertyCanonicalName.PidTagHtml]?.Value;
            if (htmlValue is string hs && hs.Length > 0) return HtmlText.ToPlainText(hs);
            if (htmlValue is byte[] hb && hb.Length > 0) return HtmlText.ToPlainText(HtmlText.Decode(hb, message.Encoding));
        }
        catch { }

        try
        {
            var body = message.Body;
            if (body?.Text != null)
            {
                return body.Format switch
                {
                    XstMessageBodyFormat.Html => HtmlText.ToPlainText(body.Text),
                    XstMessageBodyFormat.Rtf => RtfText.ToPlainText(body.Text),
                    _ => body.Text,
                };
            }
        }
        catch { }
        return "";
    }

    private static string SenderAddress(XstMessage m)
        => FirstNonEmpty(
            StringProp(m, PropertyCanonicalName.PidTagSenderSmtpAddress),
            StringProp(m, PropertyCanonicalName.PidTagSentRepresentingSmtpAddress),
            StringProp(m, PropertyCanonicalName.PidTagSenderEmailAddress));

    private static string StringProp(XstElement e, PropertyCanonicalName tag)
    {
        try { return e.Properties[tag]?.Value as string ?? ""; }
        catch { return ""; }
    }

    private static string FirstNonEmpty(params string[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    private static string SafeSubject(XstMessage m)
    {
        try { return m.Subject ?? ""; } catch { return ""; }
    }

    internal static IEnumerable<(XstFolder Folder, string Path)> EnumerateFolders(XstFolder root, string path)
    {
        List<XstFolder> children;
        try { children = root.Folders.ToList(); }
        catch { yield break; }

        foreach (var child in children)
        {
            var childPath = path.Length == 0 ? child.DisplayName ?? "" : $"{path}/{child.DisplayName}";
            yield return (child, childPath);
            foreach (var nested in EnumerateFolders(child, childPath))
                yield return nested;
        }
    }

    // XstReader keeps the node id (NID) internal. It is the only stable identifier of a message
    // inside a PST, so it is read by reflection once per element type.
    private static readonly PropertyInfo NidProperty =
        typeof(XstElement).GetProperty("Nid", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("XstReader.Api: brak właściwości Nid (zmieniona wersja biblioteki?)");

    private static FieldInfo? _dwValueField;

    internal static uint NidOf(XstElement element)
    {
        var nid = NidProperty.GetValue(element)!;
        _dwValueField ??= nid.GetType().GetField("dwValue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        return (uint)_dwValueField.GetValue(nid)!;
    }

    public void Dispose() => _file.Dispose();
}
