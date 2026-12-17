using System.Text;
using NPOI.HSSF.Extractor;
using NPOI.HSSF.UserModel;
using NPOI.POIFS.FileSystem;

namespace PstSearch.Core.Extraction;

/// <summary>Binary Office 97-2003 formats (.xls via NPOI, .doc via its piece table).</summary>
public static class LegacyOfficeExtractor
{
    public static string Excel(byte[] data)
    {
        using var wb = new HSSFWorkbook(new MemoryStream(data));
        var extractor = new ExcelExtractor(wb) { IncludeSheetNames = true, FormulasNotResults = false };
        return extractor.Text;
    }

    /// <summary>
    /// Reads the text of a Word 97-2003 document from its piece table ([MS-DOC] 2.4.1).
    /// </summary>
    public static string? Word(byte[] data)
    {
        TextDecoding.EnsureCodePages();
        var fs = new POIFSFileSystem(new MemoryStream(data));
        var wordDoc = ReadStream(fs, "WordDocument");
        if (wordDoc == null || wordDoc.Length < 0x01AA) return null;

        var flags = BitConverter.ToUInt16(wordDoc, 0x000A);
        if ((flags & 0x0100) != 0) return null; // fEncrypted
        var tableName = (flags & 0x0200) != 0 ? "1Table" : "0Table";
        var table = ReadStream(fs, tableName);
        if (table == null) return null;

        var fcClx = BitConverter.ToInt32(wordDoc, 0x01A2);
        var lcbClx = BitConverter.ToInt32(wordDoc, 0x01A6);
        if (fcClx < 0 || lcbClx <= 0 || fcClx + lcbClx > table.Length) return null;

        int pos = fcClx;
        int end = fcClx + lcbClx;
        // Skip Prc entries (clxt == 0x01)
        while (pos < end && table[pos] == 0x01)
        {
            var cb = BitConverter.ToInt16(table, pos + 1);
            pos += 3 + cb;
        }
        if (pos >= end || table[pos] != 0x02) return null;
        var lcb = BitConverter.ToInt32(table, pos + 1);
        var plc = pos + 5;
        var n = (lcb - 4) / 12; // (n+1)*4 CPs + n*8 PCDs
        if (n <= 0) return null;

        var cp1252 = Encoding.GetEncoding(1252);
        var sb = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            var cpStart = BitConverter.ToInt32(table, plc + i * 4);
            var cpEnd = BitConverter.ToInt32(table, plc + (i + 1) * 4);
            var pcd = plc + (n + 1) * 4 + i * 8;
            var fcRaw = BitConverter.ToUInt32(table, pcd + 2);
            var compressed = (fcRaw & 0x40000000) != 0;
            var fc = (int)(fcRaw & 0x3FFFFFFF);
            var count = cpEnd - cpStart;
            if (count <= 0) continue;
            if (compressed)
            {
                var offset = fc / 2;
                if (offset + count > wordDoc.Length) continue;
                sb.Append(cp1252.GetString(wordDoc, offset, count));
            }
            else
            {
                if (fc + count * 2 > wordDoc.Length) continue;
                sb.Append(Encoding.Unicode.GetString(wordDoc, fc, count * 2));
            }
        }

        // Word uses \r for paragraphs, \x07 for table cells, and field markers \x13 \x14 \x15.
        var text = sb.ToString()
            .Replace('\r', '\n').Replace('\x07', '\t').Replace('\x0B', '\n').Replace('\x0C', '\n');
        return new string(text.Where(c => c >= ' ' || c is '\n' or '\t').ToArray());
    }

    private static byte[]? ReadStream(POIFSFileSystem fs, string name)
    {
        if (!fs.Root.HasEntry(name)) return null;
        using var s = fs.CreateDocumentInputStream(name);
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }
}
