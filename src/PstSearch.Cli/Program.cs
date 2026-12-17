using PstSearch.Core.Extraction;
using PstSearch.Core.Indexing;
using PstSearch.Core.Pst;
using PstSearch.Core.Search;

// Command line companion of the desktop app (same index format).
//   pstsearch index  <katalog-indeksu> <plik.pst> [<plik2.pst> ...]
//   pstsearch search <katalog-indeksu> <zapytanie>
//   pstsearch dump   <plik.pst>              (lista wiadomości, bez indeksowania)

Console.OutputEncoding = System.Text.Encoding.UTF8;
if (args.Length < 2) return Usage();

switch (args[0])
{
    case "index" when args.Length >= 3:
    {
        using var index = new MailIndex(args[1]);
        var service = new IndexingService(index, new AttachmentTextExtractor());
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); Console.WriteLine("Przerywam (postęp zostanie zapisany)..."); };
        foreach (var pst in args.Skip(2))
        {
            using var source = new PstMailSource(pst);
            var progress = new Progress<IndexProgress>(p =>
                Console.Write($"\r{p.Processed}/{p.EstimatedTotal}  nowe: {p.Added}  pominięte: {p.Skipped}  błędy: {p.Errors}   "));
            var r = await service.IndexAsync(source, progress, cts.Token);
            Console.WriteLine();
            Console.WriteLine($"{pst}: dodano {r.Added}, pominięto {r.Skipped}, usunięto {r.Deleted}, {(r.Completed ? "zakończono" : "przerwano")} w {r.Elapsed:hh\\:mm\\:ss}");
            foreach (var e in r.Errors.Take(20)) Console.WriteLine("  ! " + e);
        }
        return 0;
    }
    case "search" when args.Length >= 3:
    {
        using var index = new MailIndex(args[1]);
        var results = index.Search(new SearchQuery { Text = string.Join(' ', args.Skip(2)), Take = 50 });
        Console.WriteLine($"Znaleziono: {results.TotalHits} ({results.Elapsed.TotalMilliseconds:0} ms)");
        foreach (var h in results.Hits)
        {
            Console.WriteLine($"{h.Date:yyyy-MM-dd HH:mm}  {h.From}  |  {h.Subject}  [{h.Folder}]");
            if (h.Snippet.Length > 0)
                Console.WriteLine("    " + h.Snippet.Replace(Highlight.Start, "[").Replace(Highlight.End, "]"));
        }
        return 0;
    }
    case "dump":
    {
        using var source = new PstMailSource(args[1]);
        Console.WriteLine($"Szacowana liczba wiadomości: {source.EstimateMessageCount()}");
        foreach (var m in source.ReadMessages(_ => true, _ => { }, (w, e) => Console.WriteLine($"! {w}: {e.Message}"), CancellationToken.None))
        {
            Console.WriteLine($"{m.Date:yyyy-MM-dd HH:mm}  {m.FromName} <{m.FromAddress}>  |  {m.Subject}  [{m.FolderPath}]  zał.: {string.Join(", ", m.Attachments.Select(a => a.FileName))}");
        }
        return 0;
    }
}
return Usage();

static int Usage()
{
    Console.WriteLine("""
        Użycie:
          pstsearch index  <katalog-indeksu> <plik.pst> [<plik2.pst> ...]
          pstsearch search <katalog-indeksu> <zapytanie>
          pstsearch dump   <plik.pst>
        """);
    return 1;
}
