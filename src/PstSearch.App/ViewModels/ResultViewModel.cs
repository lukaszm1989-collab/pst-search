using PstSearch.Core.Search;

namespace PstSearch.App.ViewModels;

public sealed class ResultViewModel
{
    public ResultViewModel(SearchHit hit) => Hit = hit;
    public SearchHit Hit { get; }
    public string Id => Hit.Id;
    public DateTime? Date => Hit.Date;
    public string From => Hit.From;
    public string To => Hit.To;
    public string Subject => string.IsNullOrWhiteSpace(Hit.Subject) ? "(bez tematu)" : Hit.Subject;
    public string Folder => Hit.Folder;
    public string FileName => Path.GetFileName(Hit.SourcePath);
    public string AttachmentIcon => Hit.HasAttachments ? "📎" : "";
    public string AttachmentNames => string.Join(", ", Hit.AttachmentNames);
    public string Snippet => Hit.Snippet;
}

public sealed class AttachmentViewModel
{
    public AttachmentViewModel(AttachmentInfo info) => Info = info;
    public AttachmentInfo Info { get; }
    public string FileName => Info.FileName;
    public string Size => SourceViewModel.FormatSize(Info.Size);
    /// <summary>Files inside embedded e-mails cannot be fetched directly from the PST.</summary>
    public bool CanSave => Info.Index >= 0;
}
