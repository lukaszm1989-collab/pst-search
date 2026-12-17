using System.Text.Json;

namespace PstSearch.Core.Indexing;

public sealed class SourceInfo
{
    public required string Path { get; set; }
    public DateTime AddedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastIndexedUtc { get; set; }
    /// <summary>Size and modification time of the file at the last complete indexing.</summary>
    public long IndexedFileSize { get; set; }
    public DateTime IndexedFileWriteUtc { get; set; }
    public bool IndexComplete { get; set; }
    public long MessageCount { get; set; }
    public string? LastError { get; set; }

    /// <summary>True when the file changed (or was never fully indexed) since the last complete run.</summary>
    public bool NeedsIndexing()
    {
        if (!IndexComplete) return true;
        var fi = new FileInfo(Path);
        return !fi.Exists || fi.Length != IndexedFileSize || fi.LastWriteTimeUtc != IndexedFileWriteUtc;
    }

    public void MarkIndexed(long messageCount)
    {
        var fi = new FileInfo(Path);
        IndexComplete = true;
        LastIndexedUtc = DateTime.UtcNow;
        IndexedFileSize = fi.Exists ? fi.Length : 0;
        IndexedFileWriteUtc = fi.Exists ? fi.LastWriteTimeUtc : default;
        MessageCount = messageCount;
        LastError = null;
    }
}

/// <summary>The list of attached PST files, saved as JSON next to the index.</summary>
public sealed class SourceRegistry
{
    private readonly string _file;
    private readonly object _lock = new();
    private List<SourceInfo> _sources;

    public SourceRegistry(string file)
    {
        _file = file;
        _sources = File.Exists(file)
            ? JsonSerializer.Deserialize<List<SourceInfo>>(File.ReadAllText(file)) ?? new()
            : new();
    }

    public IReadOnlyList<SourceInfo> Sources { get { lock (_lock) return _sources.ToList(); } }

    public SourceInfo Add(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        lock (_lock)
        {
            var existing = _sources.FirstOrDefault(s => string.Equals(s.Path, full, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;
            var info = new SourceInfo { Path = full };
            _sources.Add(info);
            Save();
            return info;
        }
    }

    public void Remove(string path)
    {
        lock (_lock)
        {
            _sources.RemoveAll(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
            Save();
        }
    }

    public void Save()
    {
        lock (_lock)
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_file)!);
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_sources, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _file, overwrite: true);
        }
    }
}
