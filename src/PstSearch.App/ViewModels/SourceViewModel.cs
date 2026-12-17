using CommunityToolkit.Mvvm.ComponentModel;
using PstSearch.Core.Indexing;

namespace PstSearch.App.ViewModels;

public partial class SourceViewModel : ObservableObject
{
    public SourceViewModel(SourceInfo info)
    {
        Info = info;
        Refresh();
    }

    public SourceInfo Info { get; }
    public string Path => Info.Path;
    public string FileName => System.IO.Path.GetFileName(Info.Path);

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _details = "";
    [ObservableProperty] private bool _isIndexing;

    public void Refresh()
    {
        var fi = new FileInfo(Info.Path);
        var size = fi.Exists ? FormatSize(fi.Length) : "brak pliku";
        Details = $"{size} · {Info.Path}";
        if (IsIndexing) return;
        Status = !fi.Exists ? "Plik niedostępny"
            : Info.LastError != null ? $"Błąd: {Info.LastError}"
            : Info.IndexComplete && !Info.NeedsIndexing() ? $"Zindeksowano {Info.MessageCount:N0} wiad. ({Info.LastIndexedUtc?.ToLocalTime():g})"
            : Info.IndexComplete ? "Plik zmieniony – wymaga aktualizacji"
            : "Oczekuje na indeksowanie";
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        >= 1L << 10 => $"{bytes / 1024.0:0} kB",
        _ => $"{bytes} B",
    };
}
