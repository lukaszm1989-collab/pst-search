using System.IO.Compression;
using System.Text;
using System.Xml;

namespace PstSearch.Core.Extraction;

/// <summary>OpenDocument (LibreOffice) files: text of content.xml.</summary>
public static class OpenDocumentExtractor
{
    public static string? Extract(byte[] data)
    {
        using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
        var entry = zip.GetEntry("content.xml");
        if (entry == null) return null;
        using var reader = XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
        var sb = new StringBuilder();
        while (reader.Read())
        {
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace) sb.Append(reader.Value);
            else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName is "p" or "h") sb.AppendLine();
            else if (reader.NodeType == XmlNodeType.Element && reader.LocalName is "s" or "tab") sb.Append(' ');
        }
        return sb.ToString();
    }
}
