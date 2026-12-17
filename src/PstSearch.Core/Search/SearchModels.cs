namespace PstSearch.Core.Search;

public enum SearchSort { DateDescending, DateAscending, Relevance }

/// <summary>
/// Search criteria. Every text field accepts Lucene syntax: "dokładna fraza", OR, NOT, -wyklucz, fakt*.
/// All filled criteria must match (AND).
/// </summary>
public sealed class SearchQuery
{
    /// <summary>Searched in subject, body, people, attachment names and attachment contents.</summary>
    public string? Text { get; set; }
    public string? Subject { get; set; }
    public string? Body { get; set; }
    public string? From { get; set; }
    /// <summary>Searched in To, Cc and Bcc.</summary>
    public string? To { get; set; }
    public string? AttachmentName { get; set; }
    public string? AttachmentContent { get; set; }
    public string? Folder { get; set; }
    public DateTime? DateFrom { get; set; }
    /// <summary>Inclusive: the whole day is included.</summary>
    public DateTime? DateTo { get; set; }
    public bool? HasAttachments { get; set; }
    /// <summary>Limit to these PST files (full paths). Empty = all.</summary>
    public IReadOnlyCollection<string> SourcePaths { get; set; } = Array.Empty<string>();
    public SearchSort Sort { get; set; } = SearchSort.DateDescending;
    public int Skip { get; set; }
    public int Take { get; set; } = 200;

    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Text) && string.IsNullOrWhiteSpace(Subject) && string.IsNullOrWhiteSpace(Body) &&
        string.IsNullOrWhiteSpace(From) && string.IsNullOrWhiteSpace(To) && string.IsNullOrWhiteSpace(AttachmentName) &&
        string.IsNullOrWhiteSpace(AttachmentContent) && string.IsNullOrWhiteSpace(Folder) &&
        DateFrom == null && DateTo == null && HasAttachments == null && SourcePaths.Count == 0;
}

public sealed class SearchResults
{
    public int TotalHits { get; init; }
    public IReadOnlyList<SearchHit> Hits { get; init; } = Array.Empty<SearchHit>();
    public TimeSpan Elapsed { get; init; }
}

public sealed class SearchHit
{
    public required string Id { get; init; }
    public required string SourcePath { get; init; }
    public string Folder { get; init; } = "";
    public string Subject { get; init; } = "";
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    public DateTime? Date { get; init; }
    public bool HasAttachments { get; init; }
    public IReadOnlyList<string> AttachmentNames { get; init; } = Array.Empty<string>();
    /// <summary>Fragment around the matches. Matches are wrapped in <see cref="Highlight.Start"/>/<see cref="Highlight.End"/>.</summary>
    public string Snippet { get; init; } = "";
    public float Score { get; init; }
}

public sealed class MessageDetails
{
    public required string Id { get; init; }
    public required string SourcePath { get; init; }
    public string Folder { get; init; } = "";
    public string Subject { get; init; } = "";
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    public string Cc { get; init; } = "";
    public string Bcc { get; init; } = "";
    public DateTime? Date { get; init; }
    public string Body { get; init; } = "";
    public IReadOnlyList<AttachmentInfo> Attachments { get; init; } = Array.Empty<AttachmentInfo>();
}

/// <summary><see cref="Index"/> is the position in the PST message (-1 for files inside embedded e-mails, which cannot be saved directly).</summary>
public sealed record AttachmentInfo(int Index, string FileName, long Size);

public static class Highlight
{
    public const string Start = "\u0001";
    public const string End = "\u0002";

    /// <summary>Splits highlighted text into (text, isMatch) segments.</summary>
    public static IEnumerable<(string Text, bool IsMatch)> Segments(string highlighted)
    {
        int pos = 0;
        while (pos < highlighted.Length)
        {
            var s = highlighted.IndexOf(Start, pos, StringComparison.Ordinal);
            if (s < 0) { yield return (highlighted[pos..], false); yield break; }
            if (s > pos) yield return (highlighted[pos..s], false);
            var e = highlighted.IndexOf(End, s + 1, StringComparison.Ordinal);
            if (e < 0) { yield return (highlighted[(s + 1)..], true); yield break; }
            yield return (highlighted[(s + 1)..e], true);
            pos = e + 1;
        }
    }
}
