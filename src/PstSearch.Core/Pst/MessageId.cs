using System.Security.Cryptography;
using System.Text;

namespace PstSearch.Core.Pst;

/// <summary>Short, stable key of a source file, derived from its full path (case insensitive).</summary>
public static class SourceKey
{
    public static string For(string path)
    {
        var normalized = Path.GetFullPath(path).ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash, 0, 6).ToLowerInvariant();
    }
}

/// <summary>Message ids have the form "{sourceKey}/{folderNid:x8}/{messageNid:x8}".</summary>
public static class MessageId
{
    public static string Format(string sourceKey, uint folderNid, uint messageNid)
        => $"{sourceKey}/{folderNid:x8}/{messageNid:x8}";

    public static bool TryParse(string id, out string sourceKey, out uint folderNid, out uint messageNid)
    {
        sourceKey = ""; folderNid = 0; messageNid = 0;
        var parts = id.Split('/');
        if (parts.Length != 3) return false;
        sourceKey = parts[0];
        return uint.TryParse(parts[1], System.Globalization.NumberStyles.HexNumber, null, out folderNid)
            && uint.TryParse(parts[2], System.Globalization.NumberStyles.HexNumber, null, out messageNid);
    }

    /// <summary>Prefix shared by all messages of one source.</summary>
    public static string SourcePrefix(string sourceKey) => sourceKey + "/";
}
