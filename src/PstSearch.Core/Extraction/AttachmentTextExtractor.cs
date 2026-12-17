using System.IO.Compression;
using System.Text;

namespace PstSearch.Core.Extraction;

/// <summary>
/// Extracts plain text from attachment bytes, based on the file extension.
/// Unknown formats can be handled by an optional fallback (on Windows: system IFilters).
/// </summary>
public sealed class AttachmentTextExtractor
{
    /// <summary>Extracted text is cut to this many characters per attachment.</summary>
    public int MaxChars { get; init; } = 2_000_000;

    /// <summary>Optional extractor for formats not handled here: (bytes, extension) → text or null.</summary>
    public Func<byte[], string, string?>? Fallback { get; init; }

    private const int MaxZipDepth = 2;

    private static readonly HashSet<string> PlainTextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".csv", ".tsv", ".log", ".xml", ".json", ".md", ".ini", ".cfg", ".sql", ".ics", ".vcf", ".yaml", ".yml",
    };

    private static readonly HashSet<string> NoTextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".ico", ".emf", ".wmf", ".heic", ".webp",
        ".mp3", ".wav", ".mp4", ".avi", ".mov", ".wmv", ".exe", ".dll", ".p7s", ".p7m", ".iso",
    };

    public string? Extract(string fileName, byte[] data) => Extract(fileName, data, 0);

    private string? Extract(string fileName, byte[] data, int depth)
    {
        if (data.Length == 0) return null;
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (NoTextExtensions.Contains(ext)) return null;

        string? text = ext switch
        {
            ".pdf" => PdfExtractor.Extract(data),
            ".docx" or ".docm" or ".dotx" => OfficeOpenXmlExtractor.Word(data),
            ".xlsx" or ".xlsm" => OfficeOpenXmlExtractor.Excel(data),
            ".pptx" or ".pptm" => OfficeOpenXmlExtractor.PowerPoint(data),
            ".xls" => LegacyOfficeExtractor.Excel(data),
            ".doc" or ".dot" => LegacyOfficeExtractor.Word(data),
            ".htm" or ".html" or ".mht" => HtmlText.ToPlainText(HtmlText.Decode(data, null)),
            ".rtf" => RtfText.ToPlainText(TextDecoding.Decode(data)),
            ".eml" => EmlExtractor.Extract(data),
            ".odt" or ".ods" or ".odp" => OpenDocumentExtractor.Extract(data),
            ".zip" when depth < MaxZipDepth => Zip(data, depth),
            _ when PlainTextExtensions.Contains(ext) => TextDecoding.Decode(data),
            _ => null,
        };

        if (text == null && Fallback != null)
        {
            try { text = Fallback(data, ext); } catch { text = null; }
        }

        if (text != null && text.Length > MaxChars) text = text[..MaxChars];
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>Like <see cref="Extract(string, byte[])"/> but never throws.</summary>
    public string? TryExtract(string fileName, byte[] data, out Exception? error)
    {
        error = null;
        try { return Extract(fileName, data); }
        catch (Exception ex) { error = ex; return null; }
    }

    private string? Zip(byte[] data, int depth)
    {
        using var archive = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
        var sb = new StringBuilder();
        foreach (var entry in archive.Entries)
        {
            if (entry.Length == 0 || entry.Length > 100L * 1024 * 1024) continue;
            sb.AppendLine(entry.FullName);
            try
            {
                using var s = entry.Open();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                var inner = Extract(entry.Name, ms.ToArray(), depth + 1);
                if (inner != null) sb.AppendLine(inner);
            }
            catch { /* skip broken / encrypted entries */ }
            if (sb.Length > MaxChars) break;
        }
        return sb.ToString();
    }
}
