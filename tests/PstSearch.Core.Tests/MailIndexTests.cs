using Lucene.Net.Store;
using PstSearch.Core.Extraction;
using PstSearch.Core.Indexing;
using PstSearch.Core.Model;
using PstSearch.Core.Search;

namespace PstSearch.Core.Tests;

public class MailIndexTests : IDisposable
{
    private readonly MailIndex _index = new(new RAMDirectory());
    private readonly FakeMailSource _source = new("C:/poczta/archiwum.pst");

    public MailIndexTests()
    {
        _source.Add(1, 1, "Faktura za styczeń", "W załączeniu przesyłam fakturę za usługi.", "Jan Kowalski", "jan.kowalski@firma.pl",
            "Anna Nowak", new DateTime(2023, 1, 15, 10, 0, 0),
            new MailAttachment { Index = 0, FileName = "FV_2023_01.txt", Size = 10, Content = "Kwota do zapłaty: 1230 zł, numer umowy ABC-77"u8.ToArray() });
        _source.Add(1, 2, "Spotkanie zarządu", "Proszę o potwierdzenie obecności na spotkaniu.", "Anna Nowak", "anna@firma.pl",
            "Zarząd", new DateTime(2023, 3, 2, 9, 0, 0));
        _source.Add(2, 3, "Re: oferta", "Dziękuję za ofertę, odezwiemy się wkrótce.", "Piotr Wiśniewski", "piotr@klient.com",
            "Jan Kowalski", new DateTime(2024, 6, 30, 12, 0, 0));
    }

    private async Task<IndexRunResult> IndexAll()
    {
        var service = new IndexingService(_index, new AttachmentTextExtractor()) { WorkerCount = 2 };
        return await service.IndexAsync(_source, null, CancellationToken.None);
    }

    private SearchResults Search(SearchQuery q) => _index.Search(q);

    [Fact]
    public async Task Indexes_all_messages()
    {
        var result = await IndexAll();
        Assert.True(result.Completed);
        Assert.Equal(3, result.Added);
        Assert.Equal(3, _index.DocumentCount);
    }

    [Fact]
    public async Task Polish_stemming_finds_inflected_forms()
    {
        await IndexAll();
        // "faktura" in the subject, "fakturę" in the body
        var hits = Search(new SearchQuery { Text = "faktury" }).Hits;
        Assert.Single(hits);
        Assert.Equal("Faktura za styczeń", hits[0].Subject);

        Assert.Single(Search(new SearchQuery { Text = "spotkanie" }).Hits);
    }

    [Fact]
    public async Task Searches_sender_by_part_of_address_and_name_without_diacritics()
    {
        await IndexAll();
        Assert.Single(Search(new SearchQuery { From = "kowalski" }).Hits);
        Assert.Single(Search(new SearchQuery { From = "klient" }).Hits);
        Assert.Single(Search(new SearchQuery { From = "wisniewski" }).Hits);
        Assert.Single(Search(new SearchQuery { To = "kowalski" }).Hits);
    }

    [Fact]
    public async Task Searches_attachment_name_and_content()
    {
        await IndexAll();
        Assert.Single(Search(new SearchQuery { AttachmentName = "FV" }).Hits);
        var byContent = Search(new SearchQuery { AttachmentContent = "ABC-77" }).Hits;
        Assert.Single(byContent);
        Assert.Contains(Highlight.Start, byContent[0].Snippet);
        Assert.Single(Search(new SearchQuery { Text = "umowy" }).Hits); // free text includes attachment content
        Assert.Single(Search(new SearchQuery { HasAttachments = true }).Hits);
        Assert.Equal(2, Search(new SearchQuery { HasAttachments = false }).TotalHits);
    }

    [Fact]
    public async Task Filters_by_date_and_sorts_newest_first()
    {
        await IndexAll();
        var in2023 = Search(new SearchQuery { DateFrom = new DateTime(2023, 1, 1), DateTo = new DateTime(2023, 12, 31) });
        Assert.Equal(2, in2023.TotalHits);
        Assert.Equal("Spotkanie zarządu", in2023.Hits[0].Subject);

        var sameDay = Search(new SearchQuery { DateFrom = new DateTime(2024, 6, 30), DateTo = new DateTime(2024, 6, 30) });
        Assert.Single(sameDay.Hits);
    }

    [Fact]
    public async Task Supports_phrases_boolean_operators_and_invalid_syntax()
    {
        await IndexAll();
        Assert.Single(Search(new SearchQuery { Text = "\"potwierdzenie obecności\"" }).Hits);
        Assert.Equal(2, Search(new SearchQuery { Text = "oferta OR spotkanie" }).TotalHits);
        Assert.Equal(0, Search(new SearchQuery { Text = "faktura -styczeń" }).TotalHits);
        Search(new SearchQuery { Text = "\"niezamknięty cudzysłów" }); // must not throw
    }

    [Fact]
    public async Task Second_run_is_incremental_and_removes_deleted_messages()
    {
        await IndexAll();
        _source.Messages.RemoveAt(1);
        _source.Add(3, 4, "Nowa wiadomość", "treść");
        var loadedBefore = _source.LoadedCount;

        var result = await IndexAll();

        Assert.Equal(1, result.Added);
        Assert.Equal(2, result.Skipped);
        Assert.Equal(1, result.Deleted);
        Assert.Equal(1, _source.LoadedCount - loadedBefore);
        Assert.Equal(3, _index.DocumentCount);
        Assert.Equal(0, Search(new SearchQuery { Subject = "zarządu" }).TotalHits);
    }

    [Fact]
    public async Task Returns_message_details_with_attachments_and_full_highlight()
    {
        await IndexAll();
        var hit = Search(new SearchQuery { Subject = "faktura" }).Hits.Single();
        var details = _index.GetMessage(hit.Id)!;
        Assert.Equal("Jan Kowalski <jan.kowalski@firma.pl>", details.From);
        Assert.Equal(new AttachmentInfo(0, "FV_2023_01.txt", 10), details.Attachments.Single());

        var marked = _index.HighlightAll(new SearchQuery { Text = "faktura" }, Fields.Body, details.Body);
        var matches = Highlight.Segments(marked).Where(s => s.IsMatch).Select(s => s.Text).ToList();
        Assert.Equal(new[] { "fakturę" }, matches);
    }

    [Fact]
    public async Task Removing_a_source_deletes_its_messages()
    {
        await IndexAll();
        _index.DeleteSource(_source.SourcePath);
        Assert.Equal(0, _index.DocumentCount);
    }

    public void Dispose() => _index.Dispose();
}
