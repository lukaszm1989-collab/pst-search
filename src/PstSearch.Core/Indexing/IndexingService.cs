using System.Diagnostics;
using System.Threading.Channels;
using PstSearch.Core.Extraction;
using PstSearch.Core.Model;
using PstSearch.Core.Pst;

namespace PstSearch.Core.Indexing;

public sealed record IndexProgress(
    string SourcePath,
    string CurrentFolder,
    long Processed,
    long Added,
    long Skipped,
    long EstimatedTotal,
    int Errors,
    TimeSpan Elapsed);

public sealed record IndexRunResult(
    string SourcePath,
    long Added,
    long Skipped,
    long Deleted,
    bool Completed,
    IReadOnlyList<string> Errors,
    TimeSpan Elapsed);

/// <summary>
/// Indexes one mail source into a <see cref="MailIndex"/>:
/// a single reader thread streams messages from the PST (already indexed ones are skipped without
/// reading their content), several worker threads extract attachment text and add documents.
/// Commits regularly, so an interrupted run resumes where it stopped.
/// </summary>
public sealed class IndexingService
{
    private readonly MailIndex _index;
    private readonly AttachmentTextExtractor _extractor;

    public int WorkerCount { get; init; } = Math.Clamp(Environment.ProcessorCount - 1, 1, 8);
    public TimeSpan CommitInterval { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>At most this many errors are kept in the result (all are counted).</summary>
    public int MaxErrorsKept { get; init; } = 500;

    public IndexingService(MailIndex index, AttachmentTextExtractor extractor)
    {
        _index = index;
        _extractor = extractor;
    }

    public async Task<IndexRunResult> IndexAsync(
        IMailSource source,
        IProgress<IndexProgress>? progress,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var existing = _index.GetIndexedMessageKeys(source.SourcePath);
        var seen = new HashSet<ulong>();
        var errors = new List<string>();
        int errorCount = 0;
        bool sourceErrors = false;
        long added = 0, skipped = 0, processed = 0;
        long estimate = await Task.Run(source.EstimateMessageCount, cancellationToken).ConfigureAwait(false);

        void AddError(string where, Exception ex, bool isSourceError)
        {
            lock (errors)
            {
                errorCount++;
                if (isSourceError) sourceErrors = true;
                if (errors.Count < MaxErrorsKept) errors.Add($"{where}: {ex.Message}");
            }
        }

        bool ShouldLoad(string id)
        {
            if (!MessageId.TryParse(id, out _, out var f, out var m)) return true;
            var key = MailIndex.Pack(f, m);
            lock (seen) seen.Add(key);
            return !existing.Contains(key);
        }

        var channel = Channel.CreateBounded<MailItem>(new BoundedChannelOptions(WorkerCount * 4)
        {
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = linked.Token;

        var producer = Task.Run(async () =>
        {
            try
            {
                foreach (var item in source.ReadMessages(ShouldLoad,
                             _ => { Interlocked.Increment(ref skipped); Interlocked.Increment(ref processed); },
                             (where, ex) => AddError(where, ex, isSourceError: true),
                             token))
                {
                    await channel.Writer.WriteAsync(item, token).ConfigureAwait(false);
                }
            }
            finally
            {
                channel.Writer.TryComplete();
            }
        }, token);

        var workers = Enumerable.Range(0, WorkerCount).Select(_ => Task.Run(async () =>
        {
            await foreach (var item in channel.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                try
                {
                    ExtractAttachments(item, AddError);
                    _index.AddOrUpdate(item);
                    Interlocked.Increment(ref added);
                }
                catch (Exception ex)
                {
                    AddError($"{item.FolderPath} / {item.Subject}", ex, isSourceError: false);
                }
                Interlocked.Increment(ref processed);
            }
        }, token)).ToArray();

        var all = Task.WhenAll(workers.Append(producer));
        var lastCommit = Stopwatch.StartNew();
        bool completed = false;
        try
        {
            while (!all.IsCompleted)
            {
                await Task.WhenAny(all, Task.Delay(250, CancellationToken.None)).ConfigureAwait(false);
                progress?.Report(new IndexProgress(source.SourcePath, source.CurrentFolder,
                    Interlocked.Read(ref processed), Interlocked.Read(ref added), Interlocked.Read(ref skipped),
                    estimate, errorCount, sw.Elapsed));
                if (lastCommit.Elapsed > CommitInterval)
                {
                    _index.Commit();
                    lastCommit.Restart();
                }
            }
            await all.ConfigureAwait(false);
            completed = true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            linked.Cancel();
            try { await all.ConfigureAwait(false); } catch { /* already cancelling */ }
        }
        catch
        {
            linked.Cancel();
            try { await all.ConfigureAwait(false); } catch { }
            _index.Commit();
            throw;
        }

        long deleted = 0;
        if (completed && !sourceErrors)
        {
            // Messages that disappeared from the PST since the last run.
            foreach (var key in existing)
            {
                if (seen.Contains(key)) continue;
                _index.Delete(MessageId.Format(SourceKey.For(source.SourcePath), (uint)(key >> 32), (uint)key));
                deleted++;
            }
        }

        _index.Commit();
        progress?.Report(new IndexProgress(source.SourcePath, "", processed, added, skipped, Math.Max(estimate, processed), errorCount, sw.Elapsed));
        return new IndexRunResult(source.SourcePath, added, skipped, deleted, completed, errors, sw.Elapsed);
    }

    private void ExtractAttachments(MailItem item, Action<string, Exception, bool> onError)
    {
        foreach (var a in item.Attachments)
        {
            if (a.Content != null && a.Text == null)
            {
                a.Text = _extractor.TryExtract(a.FileName, a.Content, out var error);
                if (error != null) onError($"{item.FolderPath} / {item.Subject} / {a.FileName}", error, false);
            }
            a.Content = null; // release memory as soon as possible
        }
    }
}
