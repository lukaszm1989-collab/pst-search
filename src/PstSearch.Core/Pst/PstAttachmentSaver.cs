using XstReader;

namespace PstSearch.Core.Pst;

/// <summary>
/// Re-opens a PST file to fetch a single message's attachment (for "Zapisz załącznik").
/// </summary>
public static class PstAttachmentSaver
{
    public static void SaveAttachment(string pstPath, string messageId, int attachmentIndex, string targetFile)
    {
        if (!MessageId.TryParse(messageId, out _, out var folderNid, out var messageNid))
            throw new ArgumentException("Nieprawidłowy identyfikator wiadomości", nameof(messageId));

        using var file = new XstFile(pstPath);
        var folder = PstMailSource.EnumerateFolders(file.RootFolder, "")
            .Select(f => f.Folder)
            .FirstOrDefault(f => PstMailSource.NidOf(f) == folderNid)
            ?? throw new InvalidOperationException("Nie znaleziono folderu wiadomości w pliku PST (plik się zmienił?)");

        var message = folder.Messages.FirstOrDefault(m => PstMailSource.NidOf(m) == messageNid)
            ?? throw new InvalidOperationException("Nie znaleziono wiadomości w pliku PST (plik się zmienił?)");

        var attachment = message.Attachments.ElementAtOrDefault(attachmentIndex)
            ?? throw new InvalidOperationException("Nie znaleziono załącznika");

        if (attachment.IsEmail && attachment.AttachedEmailMessage is { } inner)
        {
            // Embedded e-mail: save as .eml-like text is not trivial; export as a .msg is not supported
            // by XstReader, so save its plain text representation.
            File.WriteAllText(targetFile, $"{inner.Subject}\r\nOd: {inner.From}\r\nDo: {inner.To}\r\n\r\n{inner.Body?.Text}");
            return;
        }

        attachment.SaveToFile(targetFile, message.Date);
    }
}
