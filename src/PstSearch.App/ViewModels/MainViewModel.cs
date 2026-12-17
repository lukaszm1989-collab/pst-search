using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using PstSearch.App.Services;
using PstSearch.Core.Extraction;
using PstSearch.Core.Indexing;
using PstSearch.Core.Pst;
using PstSearch.Core.Search;

namespace PstSearch.App.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private const int PageSize = 200;

    private readonly MailIndex _index;
    private readonly SourceRegistry _registry;
    private readonly IndexingService _indexer;
    private CancellationTokenSource? _indexingCts;
    private SearchQuery? _lastQuery;

    public MainViewModel()
    {
        Directory.CreateDirectory(AppPaths.Root);
        _index = new MailIndex(AppPaths.Index);
        _registry = new SourceRegistry(AppPaths.Sources);
        _indexer = new IndexingService(_index, new AttachmentTextExtractor { Fallback = IFilterExtractor.Extract });
        foreach (var s in _registry.Sources) Sources.Add(new SourceViewModel(s));
        SourceFilters.Add(AllSources);
        foreach (var s in Sources) SourceFilters.Add(s.FileName);
        UpdateIndexSummary();
    }

    // ------------------------------------------------------------------ sources & indexing

    public ObservableCollection<SourceViewModel> Sources { get; } = new();

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(RemoveSourceCommand), nameof(ReindexSourceCommand))]
    private SourceViewModel? _selectedSource;

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(StartIndexingCommand), nameof(StopIndexingCommand),
        nameof(RemoveSourceCommand), nameof(ReindexSourceCommand), nameof(AddSourcesCommand))]
    private bool _isIndexing;

    [ObservableProperty] private string _indexingStatus = "";
    [ObservableProperty] private double _indexingPercent;
    [ObservableProperty] private bool _indexingPercentKnown;
    [ObservableProperty] private string _indexSummary = "";

    /// <summary>Called when the window is shown: continues indexing that was interrupted or files that changed.</summary>
    public void OnLoaded()
    {
        if (Sources.Any(s => s.Info.NeedsIndexing() && File.Exists(s.Path)))
            _ = StartIndexingAsync();
    }

    [RelayCommand(CanExecute = nameof(CanModifySources))]
    private async Task AddSourcesAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Wybierz pliki PST",
            Filter = "Pliki programu Outlook (*.pst;*.ost)|*.pst;*.ost|Wszystkie pliki (*.*)|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog() != true) return;

        foreach (var file in dialog.FileNames)
        {
            if (Sources.Any(s => string.Equals(s.Path, Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))) continue;
            var vm = new SourceViewModel(_registry.Add(file));
            Sources.Add(vm);
            SourceFilters.Add(vm.FileName);
        }
        await StartIndexingAsync();
    }

    private bool CanModifySources() => !IsIndexing;
    private bool CanModifySelected() => !IsIndexing && SelectedSource != null;

    [RelayCommand(CanExecute = nameof(CanModifySelected))]
    private async Task RemoveSourceAsync()
    {
        var source = SelectedSource!;
        if (MessageBox.Show($"Odłączyć plik {source.FileName} i usunąć jego wiadomości z indeksu?\n\nSam plik PST nie zostanie zmieniony.",
                "Odłącz plik", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        await Task.Run(() => _index.DeleteSource(source.Path));
        _registry.Remove(source.Path);
        Sources.Remove(source);
        SourceFilters.Remove(source.FileName);
        UpdateIndexSummary();
    }

    [RelayCommand(CanExecute = nameof(CanModifySelected))]
    private async Task ReindexSourceAsync()
    {
        var source = SelectedSource!;
        await Task.Run(() => _index.DeleteSource(source.Path));
        source.Info.IndexComplete = false;
        _registry.Save();
        source.Refresh();
        await StartIndexingAsync();
    }

    private bool CanStartIndexing() => !IsIndexing;

    [RelayCommand(CanExecute = nameof(CanStartIndexing))]
    private async Task StartIndexingAsync()
    {
        if (IsIndexing) return;
        var todo = Sources.Where(s => s.Info.NeedsIndexing() && File.Exists(s.Path)).ToList();
        if (todo.Count == 0)
        {
            IndexingStatus = "Wszystkie pliki są aktualne.";
            return;
        }

        IsIndexing = true;
        _indexingCts = new CancellationTokenSource();
        var token = _indexingCts.Token;
        try
        {
            foreach (var source in todo)
            {
                if (token.IsCancellationRequested) break;
                await IndexOneAsync(source, token);
            }
        }
        finally
        {
            IsIndexing = false;
            IndexingPercentKnown = false;
            _indexingCts.Dispose();
            _indexingCts = null;
            UpdateIndexSummary();
        }
    }

    private async Task IndexOneAsync(SourceViewModel source, CancellationToken token)
    {
        source.IsIndexing = true;
        source.Status = "Otwieranie pliku…";
        var progress = new Progress<IndexProgress>(p =>
        {
            var total = Math.Max(p.EstimatedTotal, p.Processed);
            IndexingPercentKnown = total > 0;
            IndexingPercent = total > 0 ? 100.0 * p.Processed / total : 0;
            var rate = p.Elapsed.TotalSeconds > 1 ? p.Added / p.Elapsed.TotalSeconds : 0;
            var eta = rate > 0 && total > p.Processed ? TimeSpan.FromSeconds((total - p.Processed) / rate) : (TimeSpan?)null;
            IndexingStatus = $"{source.FileName}: {p.Processed:N0} z ~{total:N0}" +
                             (rate > 0 ? $" · {rate:0} wiad./s" : "") +
                             (eta is { } e ? $" · pozostało ok. {FormatDuration(e)}" : "") +
                             (p.Errors > 0 ? $" · błędy: {p.Errors}" : "");
            source.Status = $"Indeksowanie… {p.Processed:N0} / ~{total:N0}  {p.CurrentFolder}";
        });

        try
        {
            var result = await Task.Run(async () =>
            {
                using var pst = new PstMailSource(source.Path);
                return await _indexer.IndexAsync(pst, progress, token);
            }, CancellationToken.None);

            LogErrors(source.Path, result.Errors);
            if (result.Completed)
            {
                source.Info.MarkIndexed(result.Added + result.Skipped);
                IndexingStatus = $"{source.FileName}: gotowe – nowe {result.Added:N0}, bez zmian {result.Skipped:N0}" +
                                 (result.Deleted > 0 ? $", usunięte {result.Deleted:N0}" : "") +
                                 (result.Errors.Count > 0 ? $", błędy {result.Errors.Count} (szczegóły w errors.log)" : "") +
                                 $" · {FormatDuration(result.Elapsed)}";
            }
            else
            {
                IndexingStatus = $"{source.FileName}: przerwano – zapisano postęp, wznowienie przy następnym indeksowaniu.";
            }
        }
        catch (Exception ex)
        {
            source.Info.LastError = ex is IOException
                ? "nie można otworzyć pliku (zamknij Outlooka lub odłącz plik w Outlooku)"
                : ex.Message;
            LogErrors(source.Path, new[] { ex.ToString() });
            IndexingStatus = $"{source.FileName}: {source.Info.LastError}";
        }
        finally
        {
            _registry.Save();
            source.IsIndexing = false;
            source.Refresh();
        }
    }

    [RelayCommand(CanExecute = nameof(IsIndexing))]
    private void StopIndexing() => _indexingCts?.Cancel();

    private void UpdateIndexSummary()
    {
        var count = _index.DocumentCount;
        IndexSummary = $"W indeksie: {count:N0} wiadomości z {Sources.Count} plików";
    }

    private static void LogErrors(string source, IEnumerable<string> errors)
    {
        var list = errors.ToList();
        if (list.Count == 0) return;
        try
        {
            File.AppendAllLines(AppPaths.Log, list.Select(e => $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{source}\t{e}"));
        }
        catch { /* logging must never break indexing */ }
    }

    private static string FormatDuration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" :
        t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min {t.Seconds} s" : $"{t.Seconds} s";

    // ------------------------------------------------------------------ search

    public const string AllSources = "Wszystkie pliki";
    public ObservableCollection<string> SourceFilters { get; } = new();
    public string[] AttachmentFilters { get; } = { "Dowolnie", "Tylko z załącznikami", "Bez załączników" };
    public string[] SortOptions { get; } = { "Od najnowszych", "Od najstarszych", "Najlepiej dopasowane" };

    [ObservableProperty] private string? _searchText;
    [ObservableProperty] private string? _subject;
    [ObservableProperty] private string? _from;
    [ObservableProperty] private string? _to;
    [ObservableProperty] private string? _bodyText;
    [ObservableProperty] private string? _attachmentName;
    [ObservableProperty] private string? _attachmentContent;
    [ObservableProperty] private string? _folder;
    [ObservableProperty] private DateTime? _dateFrom;
    [ObservableProperty] private DateTime? _dateTo;
    [ObservableProperty] private string _attachmentFilter = "Dowolnie";
    [ObservableProperty] private string _sourceFilter = AllSources;
    [ObservableProperty] private string _sortOption = "Od najnowszych";
    [ObservableProperty] private bool _showAdvanced;

    public ObservableCollection<ResultViewModel> Results { get; } = new();
    [ObservableProperty] private string _resultsSummary = "Wpisz szukane słowa i naciśnij Enter.";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(LoadMoreCommand))] private bool _hasMoreResults;
    [ObservableProperty] private bool _isSearching;

    private SearchQuery BuildQuery() => new()
    {
        Text = SearchText,
        Subject = Subject,
        From = From,
        To = To,
        Body = BodyText,
        AttachmentName = AttachmentName,
        AttachmentContent = AttachmentContent,
        Folder = Folder,
        DateFrom = DateFrom,
        DateTo = DateTo,
        HasAttachments = AttachmentFilter switch { "Tylko z załącznikami" => true, "Bez załączników" => false, _ => null },
        SourcePaths = SourceFilter == AllSources
            ? Array.Empty<string>()
            : Sources.Where(s => s.FileName == SourceFilter).Select(s => s.Path).ToArray(),
        Sort = SortOption switch
        {
            "Od najstarszych" => SearchSort.DateAscending,
            "Najlepiej dopasowane" => SearchSort.Relevance,
            _ => SearchSort.DateDescending,
        },
        Take = PageSize,
    };

    [RelayCommand]
    private async Task SearchAsync()
    {
        var query = BuildQuery();
        IsSearching = true;
        try
        {
            var results = await Task.Run(() => _index.Search(query));
            _lastQuery = query;
            Results.Clear();
            foreach (var h in results.Hits) Results.Add(new ResultViewModel(h));
            HasMoreResults = results.TotalHits > Results.Count;
            ResultsSummary = $"Znaleziono {results.TotalHits:N0} wiadomości ({results.Elapsed.TotalSeconds:0.00} s)" +
                             (HasMoreResults ? $" – pokazano {Results.Count:N0}" : "");
            SelectedResult = Results.FirstOrDefault();
        }
        finally
        {
            IsSearching = false;
        }
    }

    [RelayCommand(CanExecute = nameof(HasMoreResults))]
    private async Task LoadMoreAsync()
    {
        if (_lastQuery == null) return;
        _lastQuery.Skip = Results.Count;
        var results = await Task.Run(() => _index.Search(_lastQuery));
        foreach (var h in results.Hits) Results.Add(new ResultViewModel(h));
        HasMoreResults = results.TotalHits > Results.Count;
        ResultsSummary = $"Znaleziono {results.TotalHits:N0} wiadomości" + (HasMoreResults ? $" – pokazano {Results.Count:N0}" : "");
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = Subject = From = To = BodyText = AttachmentName = AttachmentContent = Folder = null;
        DateFrom = DateTo = null;
        AttachmentFilter = "Dowolnie";
        SourceFilter = AllSources;
    }

    [RelayCommand]
    private async Task ExportResultsAsync()
    {
        if (_lastQuery == null) return;
        var dialog = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "wyniki.csv" };
        if (dialog.ShowDialog() != true) return;
        var query = BuildQueryCopy(_lastQuery);
        await Task.Run(() =>
        {
            var results = _index.Search(query);
            var sb = new StringBuilder();
            sb.AppendLine("Data;Od;Do;Temat;Folder;Plik PST;Załączniki");
            foreach (var h in results.Hits)
                sb.AppendLine(string.Join(';', new[]
                {
                    h.Date?.ToString("yyyy-MM-dd HH:mm") ?? "", h.From, h.To, h.Subject, h.Folder,
                    h.SourcePath, string.Join(", ", h.AttachmentNames),
                }.Select(Csv)));
            File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
        });
        ResultsSummary += $" · wyeksportowano do {Path.GetFileName(dialog.FileName)}";
    }

    private static SearchQuery BuildQueryCopy(SearchQuery q) => new()
    {
        Text = q.Text, Subject = q.Subject, From = q.From, To = q.To, Body = q.Body,
        AttachmentName = q.AttachmentName, AttachmentContent = q.AttachmentContent, Folder = q.Folder,
        DateFrom = q.DateFrom, DateTo = q.DateTo, HasAttachments = q.HasAttachments,
        SourcePaths = q.SourcePaths, Sort = q.Sort, Skip = 0, Take = 100_000,
    };

    private static string Csv(string? s)
    {
        s ??= "";
        return s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    // ------------------------------------------------------------------ preview

    [ObservableProperty] private ResultViewModel? _selectedResult;
    [ObservableProperty] private MessageDetails? _preview;
    [ObservableProperty] private string? _previewBody;
    public ObservableCollection<AttachmentViewModel> PreviewAttachments { get; } = new();

    partial void OnSelectedResultChanged(ResultViewModel? value) => _ = LoadPreviewAsync(value);

    private async Task LoadPreviewAsync(ResultViewModel? result)
    {
        PreviewAttachments.Clear();
        if (result == null)
        {
            Preview = null;
            PreviewBody = null;
            return;
        }
        var query = _lastQuery;
        var (details, body) = await Task.Run(() =>
        {
            var d = _index.GetMessage(result.Id);
            var b = d == null ? null : query == null ? d.Body : _index.HighlightAll(query, Fields.Body, d.Body);
            return (d, b);
        });
        if (SelectedResult != result) return; // user moved on
        Preview = details;
        PreviewBody = body;
        if (details != null)
            foreach (var a in details.Attachments) PreviewAttachments.Add(new AttachmentViewModel(a));
    }

    [RelayCommand]
    private async Task SaveAttachmentAsync(AttachmentViewModel? attachment)
    {
        if (attachment == null || Preview == null) return;
        if (!attachment.CanSave)
        {
            MessageBox.Show("Ten plik jest wewnątrz załączonej wiadomości e-mail. Zapisz najpierw tę wiadomość.", "Zapisz załącznik");
            return;
        }
        var dialog = new SaveFileDialog { FileName = SafeFileName(attachment.FileName), Filter = "Wszystkie pliki (*.*)|*.*" };
        if (dialog.ShowDialog() != true) return;
        var preview = Preview;
        await Task.Run(() => PstAttachmentSaver.SaveAttachment(preview.SourcePath, preview.Id, attachment.Info.Index, dialog.FileName));
    }

    [RelayCommand]
    private async Task OpenAttachmentAsync(AttachmentViewModel? attachment)
    {
        if (attachment == null || Preview == null || !attachment.CanSave) return;
        var dir = Path.Combine(AppPaths.Temp, Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, SafeFileName(attachment.FileName));
        var preview = Preview;
        await Task.Run(() => PstAttachmentSaver.SaveAttachment(preview.SourcePath, preview.Id, attachment.Info.Index, target));
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    [RelayCommand]
    private void CopyMessagePath()
    {
        if (Preview == null) return;
        Clipboard.SetText($"{Preview.SourcePath} › {Preview.Folder} › {Preview.Subject}");
    }

    private static string SafeFileName(string name)
    {
        var file = Path.GetFileName(name.Replace(" > ", "_"));
        foreach (var c in Path.GetInvalidFileNameChars()) file = file.Replace(c, '_');
        return string.IsNullOrWhiteSpace(file) ? "zalacznik" : file;
    }

    public void Dispose()
    {
        _indexingCts?.Cancel();
        _index.Dispose();
    }
}
