using System.Text;

namespace PstSearch.Core.Extraction;

public static class TextDecoding
{
    private static int _registered;

    /// <summary>Registers legacy code pages (Windows-1250 etc.), needed for Polish ANSI text.</summary>
    public static void EnsureCodePages()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>
    /// Decodes text of unknown encoding: BOM first, then strict UTF-8, then Windows-1250
    /// (the usual code page of Polish documents).
    /// </summary>
    public static string Decode(byte[] bytes)
    {
        EnsureCodePages();
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1250).GetString(bytes);
        }
    }
}
