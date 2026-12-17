using PstSearch.Core.Model;

namespace PstSearch.Core.Pst;

/// <summary>
/// A source of e-mail messages (a PST file, or a fake in tests).
/// </summary>
public interface IMailSource : IDisposable
{
    /// <summary>Full path that identifies the source.</summary>
    string SourcePath { get; }

    /// <summary>Cheap estimate of the number of messages (sum of folder counters).</summary>
    long EstimateMessageCount();

    /// <summary>Folder currently being read (for progress display).</summary>
    string CurrentFolder { get; }

    /// <summary>
    /// Streams messages one by one. <paramref name="shouldLoad"/> is called with the message id before
    /// the message content is read, so already indexed messages can be skipped cheaply.
    /// Messages that are skipped are still reported through <paramref name="onSkipped"/>.
    /// </summary>
    IEnumerable<MailItem> ReadMessages(
        Func<string, bool> shouldLoad,
        Action<string> onSkipped,
        Action<string, Exception> onError,
        CancellationToken cancellationToken);
}
