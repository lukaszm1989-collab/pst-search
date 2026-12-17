using PstSearch.Core.Model;
using PstSearch.Core.Pst;

namespace PstSearch.Core.Tests;

/// <summary>In-memory mail source. Messages are keyed by (folderNid, messageNid) like in a PST.</summary>
internal sealed class FakeMailSource : IMailSource
{
    public FakeMailSource(string path) => SourcePath = Path.GetFullPath(path);

    public string SourcePath { get; }
    public string CurrentFolder => "";
    public List<(uint Folder, uint Nid, Func<string, MailItem> Build)> Messages { get; } = new();
    public int LoadedCount { get; private set; }

    public void Add(uint folder, uint nid, string subject, string body = "", string from = "", string fromAddress = "",
        string to = "", DateTime? date = null, params MailAttachment[] attachments)
    {
        Messages.Add((folder, nid, id => new MailItem
        {
            Id = id, SourcePath = SourcePath, FolderPath = "Skrzynka odbiorcza", Subject = subject, Body = body,
            FromName = from, FromAddress = fromAddress, To = to, Date = date, Attachments = attachments.ToList(),
        }));
    }

    public long EstimateMessageCount() => Messages.Count;

    public IEnumerable<MailItem> ReadMessages(Func<string, bool> shouldLoad, Action<string> onSkipped,
        Action<string, Exception> onError, CancellationToken cancellationToken)
    {
        var key = SourceKey.For(SourcePath);
        foreach (var (folder, nid, build) in Messages)
        {
            var id = MessageId.Format(key, folder, nid);
            if (!shouldLoad(id)) { onSkipped(id); continue; }
            LoadedCount++;
            yield return build(id);
        }
    }

    public void Dispose() { }
}
