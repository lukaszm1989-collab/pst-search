namespace PstSearch.Core.Indexing;

/// <summary>Names of the fields in the Lucene index.</summary>
public static class Fields
{
    public const string Id = "id";
    public const string Source = "source";
    public const string SourcePath = "path";
    public const string Folder = "folder";
    public const string Subject = "subject";
    public const string From = "from";
    public const string To = "to";
    public const string Cc = "cc";
    public const string Bcc = "bcc";
    public const string Date = "date";
    public const string DateSort = "date_dv";
    public const string Body = "body";
    public const string HasAttachments = "has_att";
    public const string AttachmentName = "att_name";
    public const string AttachmentInfo = "att_info";
    public const string AttachmentContent = "att_content";
    public const string AttachmentContentStored = "att_text";
}
