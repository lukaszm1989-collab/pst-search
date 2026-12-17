namespace PstSearch.App.Services;

/// <summary>Where the index and settings live: %LOCALAPPDATA%\PstSearch.</summary>
public static class AppPaths
{
    public static string Root { get; } = Environment.GetEnvironmentVariable("PSTSEARCH_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PstSearch");

    public static string Index => Path.Combine(Root, "index");
    public static string Sources => Path.Combine(Root, "sources.json");
    public static string Log => Path.Combine(Root, "errors.log");
    public static string Temp => Path.Combine(Path.GetTempPath(), "PstSearch");
}
