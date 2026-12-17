using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using PstSearch.Core.Extraction;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace PstSearch.Core.Tests;

public class ExtractorTests
{
    private readonly AttachmentTextExtractor _extractor = new();

    [Fact]
    public void Extracts_docx()
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new W.Document(new W.Body(
                new W.Paragraph(new W.Run(new W.Text("Umowa najmu lokalu"))),
                new W.Paragraph(new W.Run(new W.Text("Czynsz: 2500 zł")))));
        }
        var text = _extractor.Extract("umowa.docx", ms.ToArray());
        Assert.Contains("Umowa najmu lokalu", text);
        Assert.Contains("Czynsz: 2500 zł", text);
    }

    [Fact]
    public void Extracts_xlsx_with_shared_strings()
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new Workbook();
            var sst = wb.AddNewPart<SharedStringTablePart>();
            sst.SharedStringTable = new SharedStringTable(new SharedStringItem(new Text("Zażółć gęślą jaźń")));
            var ws = wb.AddNewPart<WorksheetPart>();
            ws.Worksheet = new Worksheet(new SheetData(new Row(
                new Cell { DataType = CellValues.SharedString, CellValue = new CellValue("0") },
                new Cell { CellValue = new CellValue("42") })));
            wb.Workbook.AppendChild(new Sheets(new Sheet { Id = wb.GetIdOfPart(ws), SheetId = 1, Name = "Arkusz1" }));
        }
        var text = _extractor.Extract("dane.xlsx", ms.ToArray());
        Assert.Contains("Zażółć gęślą jaźń", text);
        Assert.Contains("42", text);
        Assert.Contains("Arkusz1", text);
    }

    [Fact]
    public void Extracts_pdf()
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        page.AddText("Protokol odbioru nr 15", 12, new UglyToad.PdfPig.Core.PdfPoint(50, 700), font);
        var text = _extractor.Extract("protokol.pdf", builder.Build());
        Assert.Contains("Protokol odbioru nr 15", text);
    }

    [Fact]
    public void Extracts_rtf_with_polish_code_page()
    {
        var rtf = @"{\rtf1\ansi\ansicpg1250{\fonttbl{\f0 Arial;}}\f0 Zam\'f3wienie \'b3\'b9cznie\par Druga linia \u380?\'f3\par}";
        var text = _extractor.Extract("doc.rtf", Encoding.ASCII.GetBytes(rtf))!;
        Assert.Contains("Zamówienie łącznie", text);
        Assert.Contains("Druga linia żó", text);
        Assert.DoesNotContain("Arial", text);
    }

    [Fact]
    public void Extracts_html_and_text_in_windows_1250()
    {
        var html = "<html><head><style>p{}</style></head><body><p>Witaj&nbsp;świecie</p><script>x()</script></body></html>";
        Assert.Equal("Witaj świecie", _extractor.Extract("a.html", Encoding.UTF8.GetBytes(html))!.Trim());

        TextDecoding.EnsureCodePages();
        var cp1250 = Encoding.GetEncoding(1250).GetBytes("Łódź, ul. Piękna");
        Assert.Equal("Łódź, ul. Piękna", _extractor.Extract("adres.txt", cp1250));
    }

    [Fact]
    public void Extracts_files_inside_zip()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var w = new StreamWriter(zip.CreateEntry("notatki/plan.txt").Open());
            w.Write("Plan budżetu na 2025");
        }
        var text = _extractor.Extract("paczka.zip", ms.ToArray());
        Assert.Contains("notatki/plan.txt", text);
        Assert.Contains("Plan budżetu na 2025", text);
    }

    [Fact]
    public void Skips_images_and_uses_fallback_for_unknown_types()
    {
        Assert.Null(_extractor.Extract("foto.jpg", new byte[] { 1, 2, 3 }));
        var withFallback = new AttachmentTextExtractor { Fallback = (_, ext) => ext == ".xyz" ? "z filtra" : null };
        Assert.Equal("z filtra", withFallback.Extract("plik.xyz", new byte[] { 1 }));
    }

    [Fact]
    public void Broken_file_reports_error_instead_of_throwing()
    {
        var text = _extractor.TryExtract("zly.pdf", Encoding.ASCII.GetBytes("to nie jest pdf"), out var error);
        Assert.Null(text);
        Assert.NotNull(error);
    }
}
