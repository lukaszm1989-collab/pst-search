using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace PstSearch.Core.Extraction;

public static class PdfExtractor
{
    public static string Extract(byte[] data)
    {
        using var doc = PdfDocument.Open(data, new ParsingOptions { UseLenientParsing = true });
        var sb = new StringBuilder();
        foreach (var page in doc.GetPages())
        {
            string text;
            try { text = ContentOrderTextExtractor.GetText(page); }
            catch { text = page.Text; }
            sb.AppendLine(text);
        }
        return sb.ToString();
    }
}
