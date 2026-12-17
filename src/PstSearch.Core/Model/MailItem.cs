namespace PstSearch.Core.Model;

/// <summary>
/// One e-mail message read from a mail source (PST file), ready to be indexed.
/// </summary>
public sealed class MailItem
{
    /// <summary>Unique id of the message in the index: "{sourceKey}/{folderNid:x8}/{messageNid:x8}".</summary>
    public required string Id { get; init; }

    /// <summary>Full path of the PST file the message comes from.</summary>
    public required string SourcePath { get; init; }

    /// <summary>Human readable folder path inside the PST, e.g. "Skrzynka odbiorcza/Faktury".</summary>
    public string FolderPath { get; init; } = "";

    public string Subject { get; init; } = "";
    public string FromName { get; init; } = "";
    public string FromAddress { get; init; } = "";
    public string To { get; init; } = "";
    public string Cc { get; init; } = "";
    public string Bcc { get; init; } = "";
    public DateTime? Date { get; init; }
    public string Body { get; init; } = "";

    public List<MailAttachment> Attachments { get; init; } = new();
}

/// <summary>
/// Attachment of a message. <see cref="Content"/> holds the raw bytes until the text is extracted,
/// after which it can be released.
/// </summary>
public sealed class MailAttachment
{
    /// <summary>Position of the attachment within the message's attachment list (used to save it later).</summary>
    public int Index { get; init; }
    public required string FileName { get; init; }
    public long Size { get; init; }

    /// <summary>Raw content (null when the attachment is too large or could not be read).</summary>
    public byte[]? Content { get; set; }

    /// <summary>Text already known for the attachment (e.g. an embedded e-mail), or the extracted text.</summary>
    public string? Text { get; set; }
}
