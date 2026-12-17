using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using W = DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;

namespace PstSearch.Core.Extraction;

public static class OfficeOpenXmlExtractor
{
    public static string Word(byte[] data)
    {
        using var doc = WordprocessingDocument.Open(new MemoryStream(data), false);
        var sb = new StringBuilder();
        var main = doc.MainDocumentPart;
        if (main?.Document?.Body != null)
            foreach (var p in main.Document.Body.Descendants<W.Paragraph>())
                sb.AppendLine(p.InnerText);
        if (main != null)
        {
            foreach (var h in main.HeaderParts) sb.AppendLine(h.Header?.InnerText);
            foreach (var f in main.FooterParts) sb.AppendLine(f.Footer?.InnerText);
        }
        return sb.ToString();
    }

    public static string Excel(byte[] data)
    {
        using var doc = SpreadsheetDocument.Open(new MemoryStream(data), false);
        var wb = doc.WorkbookPart;
        if (wb == null) return "";
        var shared = wb.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(s => s.InnerText).ToArray()
                     ?? Array.Empty<string>();
        var sb = new StringBuilder();
        var sheets = wb.Workbook?.Sheets?.Elements<Sheet>().ToList() ?? new();
        foreach (var sheet in sheets)
        {
            if (sheet.Id?.Value is not { } rid || wb.GetPartById(rid) is not WorksheetPart part) continue;
            sb.AppendLine(sheet.Name?.Value);
            foreach (var row in part.Worksheet?.Descendants<Row>() ?? Enumerable.Empty<Row>())
            {
                var first = true;
                foreach (var cell in row.Elements<Cell>())
                {
                    string? value;
                    if (cell.DataType?.Value == CellValues.SharedString && int.TryParse(cell.CellValue?.Text, out var idx))
                        value = idx >= 0 && idx < shared.Length ? shared[idx] : null;
                    else if (cell.DataType?.Value == CellValues.InlineString)
                        value = cell.InlineString?.InnerText;
                    else
                        value = cell.CellValue?.Text;
                    if (string.IsNullOrEmpty(value)) continue;
                    if (!first) sb.Append('\t');
                    sb.Append(value);
                    first = false;
                }
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }

    public static string PowerPoint(byte[] data)
    {
        using var doc = PresentationDocument.Open(new MemoryStream(data), false);
        var sb = new StringBuilder();
        var pres = doc.PresentationPart;
        if (pres == null) return "";
        foreach (var slide in pres.SlideParts)
        {
            foreach (var p in slide.Slide?.Descendants<A.Paragraph>() ?? Enumerable.Empty<A.Paragraph>())
                sb.AppendLine(string.Concat(p.Descendants<A.Text>().Select(t => t.Text)));
            if (slide.NotesSlidePart?.NotesSlide is { } notes)
                foreach (var p in notes.Descendants<A.Paragraph>())
                    sb.AppendLine(string.Concat(p.Descendants<A.Text>().Select(t => t.Text)));
        }
        return sb.ToString();
    }
}
