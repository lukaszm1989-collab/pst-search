using System.Diagnostics;
using Lucene.Net.Analysis;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.QueryParsers.Classic;
using Lucene.Net.Search;
using Lucene.Net.Search.Highlight;
using Lucene.Net.Store;
using Lucene.Net.Util;
using PstSearch.Core.Model;
using PstSearch.Core.Pst;
using PstSearch.Core.Search;
using LuceneDirectory = Lucene.Net.Store.Directory;

namespace PstSearch.Core.Indexing;

/// <summary>
/// The full-text index of all messages (Lucene.NET, stored on disk). Thread safe: documents can be
/// added from several threads while searches run.
/// </summary>
public sealed class MailIndex : IDisposable
{
    /// <summary>Stored copy of attachment text (for result snippets) is cut to this length.</summary>
    private const int StoredAttachmentChars = 200_000;

    private readonly LuceneDirectory _directory;
    private readonly Analyzer _analyzer;
    private readonly IndexWriter _writer;
    private readonly SearcherManager _searcherManager;

    public MailIndex(string indexDirectory)
        : this(FSDirectory.Open(System.IO.Directory.CreateDirectory(indexDirectory)))
    {
    }

    /// <summary>For tests: any Lucene directory (e.g. RAMDirectory).</summary>
    public MailIndex(LuceneDirectory directory)
    {
        _directory = directory;
        _analyzer = Analyzers.Create();
        var config = new IndexWriterConfig(Analyzers.Version, _analyzer)
        {
            OpenMode = OpenMode.CREATE_OR_APPEND,
            RAMBufferSizeMB = 256,
        };
        _writer = new IndexWriter(_directory, config);
        _searcherManager = new SearcherManager(_writer, applyAllDeletes: true, searcherFactory: null);
    }

    // ---------------------------------------------------------------- writing

    public void AddOrUpdate(MailItem item)
    {
        _writer.UpdateDocument(new Term(Fields.Id, item.Id), ToDocument(item));
    }

    public void Delete(string id) => _writer.DeleteDocuments(new Term(Fields.Id, id));

    /// <summary>Removes every message of a PST file from the index.</summary>
    public void DeleteSource(string sourcePath)
    {
        _writer.DeleteDocuments(new Term(Fields.Source, SourceKey.For(sourcePath)));
        Commit();
    }

    public void Commit()
    {
        _writer.Commit();
        _searcherManager.MaybeRefresh();
    }

    private static Document ToDocument(MailItem m)
    {
        var doc = new Document
        {
            new StringField(Fields.Id, m.Id, Field.Store.YES),
            new StringField(Fields.Source, SourceKey.For(m.SourcePath), Field.Store.YES),
            new StoredField(Fields.SourcePath, m.SourcePath),
            new TextField(Fields.Folder, m.FolderPath, Field.Store.YES),
            new TextField(Fields.Subject, m.Subject, Field.Store.YES),
            new TextField(Fields.From, FormatPerson(m.FromName, m.FromAddress), Field.Store.YES),
            new TextField(Fields.To, m.To, Field.Store.YES),
            new TextField(Fields.Cc, m.Cc, Field.Store.YES),
            new TextField(Fields.Bcc, m.Bcc, Field.Store.YES),
            new TextField(Fields.Body, m.Body, Field.Store.YES),
            new StringField(Fields.HasAttachments, m.Attachments.Count > 0 ? "1" : "0", Field.Store.YES),
        };

        if (m.Date is { } date)
        {
            var ticks = ToUtcTicks(date);
            doc.Add(new Int64Field(Fields.Date, ticks, Field.Store.YES));
            doc.Add(new NumericDocValuesField(Fields.DateSort, ticks));
        }
        else
        {
            doc.Add(new NumericDocValuesField(Fields.DateSort, 0));
        }

        int storedChars = 0;
        foreach (var a in m.Attachments)
        {
            doc.Add(new TextField(Fields.AttachmentName, a.FileName, Field.Store.YES));
            doc.Add(new StoredField(Fields.AttachmentInfo, $"{a.Index}\t{a.Size}\t{a.FileName}"));
            if (!string.IsNullOrWhiteSpace(a.Text))
            {
                doc.Add(new TextField(Fields.AttachmentContent, a.Text, Field.Store.NO));
                if (storedChars < StoredAttachmentChars)
                {
                    var part = a.Text.Length > StoredAttachmentChars - storedChars ? a.Text[..(StoredAttachmentChars - storedChars)] : a.Text;
                    storedChars += part.Length;
                    doc.Add(new StoredField(Fields.AttachmentContentStored, $"[{a.FileName}] {part}"));
                }
            }
        }
        return doc;
    }

    private static string FormatPerson(string name, string address)
    {
        if (string.IsNullOrWhiteSpace(address) || string.Equals(name, address, StringComparison.OrdinalIgnoreCase)) return name;
        if (string.IsNullOrWhiteSpace(name)) return address;
        return $"{name} <{address}>";
    }

    private static long ToUtcTicks(DateTime d) => (d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : d).Ticks;

    // ---------------------------------------------------------------- incremental indexing support

    /// <summary>
    /// Ids already in the index for a source, packed as (folderNid &lt;&lt; 32 | messageNid).
    /// Read from the term dictionary, so it is fast even for millions of messages.
    /// </summary>
    public HashSet<ulong> GetIndexedMessageKeys(string sourcePath)
    {
        var result = new HashSet<ulong>();
        var prefix = MessageId.SourcePrefix(SourceKey.For(sourcePath));
        _searcherManager.MaybeRefresh();
        var searcher = _searcherManager.Acquire();
        try
        {
            var terms = MultiFields.GetTerms(searcher.IndexReader, Fields.Id);
            if (terms == null) return result;
            var liveDocs = MultiFields.GetLiveDocs(searcher.IndexReader);
            var te = terms.GetEnumerator();
            if (te.SeekCeil(new BytesRef(prefix)) == TermsEnum.SeekStatus.END) return result;
            DocsEnum? docs = null;
            do
            {
                var term = te.Term.Utf8ToString();
                if (!term.StartsWith(prefix, StringComparison.Ordinal)) break;
                docs = te.Docs(liveDocs, docs, DocsFlags.NONE);
                if (docs.NextDoc() == DocIdSetIterator.NO_MORE_DOCS) continue; // deleted
                if (MessageId.TryParse(term, out _, out var f, out var msg)) result.Add(Pack(f, msg));
            } while (te.MoveNext());
        }
        finally
        {
            _searcherManager.Release(searcher);
        }
        return result;
    }

    public static ulong Pack(uint folderNid, uint messageNid) => ((ulong)folderNid << 32) | messageNid;

    public int DocumentCount
    {
        get
        {
            _searcherManager.MaybeRefresh();
            var s = _searcherManager.Acquire();
            try { return s.IndexReader.NumDocs; }
            finally { _searcherManager.Release(s); }
        }
    }

    // ---------------------------------------------------------------- searching

    private static readonly string[] TextFields =
    {
        Fields.Subject, Fields.Body, Fields.From, Fields.To, Fields.Cc, Fields.Bcc,
        Fields.AttachmentName, Fields.AttachmentContent,
    };

    private static readonly Dictionary<string, float> TextFieldBoosts = new()
    {
        [Fields.Subject] = 3f, [Fields.From] = 2f, [Fields.AttachmentName] = 2f,
        [Fields.To] = 1.5f, [Fields.Cc] = 1f, [Fields.Bcc] = 1f, [Fields.Body] = 1f, [Fields.AttachmentContent] = 0.8f,
    };

    public Query BuildQuery(SearchQuery q)
    {
        var root = new BooleanQuery();

        if (!string.IsNullOrWhiteSpace(q.Text))
        {
            var parser = new MultiFieldQueryParser(Analyzers.Version, TextFields, _analyzer, TextFieldBoosts)
            { DefaultOperator = Operator.AND };
            root.Add(Parse(parser, q.Text), Occur.MUST);
        }
        AddField(root, Fields.Subject, q.Subject);
        AddField(root, Fields.Body, q.Body);
        AddField(root, Fields.From, q.From);
        AddField(root, Fields.Folder, q.Folder);
        AddField(root, Fields.AttachmentName, q.AttachmentName);
        AddField(root, Fields.AttachmentContent, q.AttachmentContent);
        if (!string.IsNullOrWhiteSpace(q.To))
        {
            var parser = new MultiFieldQueryParser(Analyzers.Version, new[] { Fields.To, Fields.Cc, Fields.Bcc }, _analyzer)
            { DefaultOperator = Operator.AND };
            root.Add(Parse(parser, q.To), Occur.MUST);
        }

        if (q.DateFrom != null || q.DateTo != null)
        {
            long? min = q.DateFrom is { } df ? ToUtcTicks(df.Date) : null;
            long? max = q.DateTo is { } dt ? ToUtcTicks(dt.Date.AddDays(1)) - 1 : null;
            root.Add(NumericRangeQuery.NewInt64Range(Fields.Date, min, max, true, true), Occur.MUST);
        }

        if (q.HasAttachments is { } has)
            root.Add(new TermQuery(new Term(Fields.HasAttachments, has ? "1" : "0")), Occur.MUST);

        if (q.SourcePaths.Count > 0)
        {
            var sources = new BooleanQuery();
            foreach (var p in q.SourcePaths)
                sources.Add(new TermQuery(new Term(Fields.Source, SourceKey.For(p))), Occur.SHOULD);
            root.Add(sources, Occur.MUST);
        }

        if (root.Clauses.Count == 0 || root.Clauses.All(c => c.Occur == Occur.MUST_NOT))
            root.Add(new MatchAllDocsQuery(), Occur.MUST);
        return root;
    }

    private void AddField(BooleanQuery root, string field, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var parser = new QueryParser(Analyzers.Version, field, _analyzer) { DefaultOperator = Operator.AND };
        root.Add(Parse(parser, text), Occur.MUST);
    }

    /// <summary>Parses Lucene syntax; when the user typed something invalid (e.g. an unclosed quote) it is searched literally.</summary>
    private static Query Parse(QueryParser parser, string text)
    {
        parser.AllowLeadingWildcard = true;
        try { return parser.Parse(text); }
        catch (ParseException) { return parser.Parse(QueryParserBase.Escape(text)); }
    }

    public SearchResults Search(SearchQuery q)
    {
        var sw = Stopwatch.StartNew();
        var query = BuildQuery(q);
        _searcherManager.MaybeRefresh();
        var searcher = _searcherManager.Acquire();
        try
        {
            int n = Math.Max(1, q.Skip + q.Take);
            TopDocs top = q.Sort switch
            {
                SearchSort.Relevance => searcher.Search(query, n),
                _ => searcher.Search(query, null, n,
                    new Sort(new SortField(Fields.DateSort, SortFieldType.INT64, q.Sort == SearchSort.DateDescending))),
            };

            var hits = new List<SearchHit>();
            foreach (var sd in top.ScoreDocs.Skip(q.Skip))
            {
                var d = searcher.Doc(sd.Doc);
                hits.Add(new SearchHit
                {
                    Id = d.Get(Fields.Id),
                    SourcePath = d.Get(Fields.SourcePath),
                    Folder = d.Get(Fields.Folder) ?? "",
                    Subject = d.Get(Fields.Subject) ?? "",
                    From = d.Get(Fields.From) ?? "",
                    To = d.Get(Fields.To) ?? "",
                    Date = GetDate(d),
                    HasAttachments = d.Get(Fields.HasAttachments) == "1",
                    AttachmentNames = d.GetValues(Fields.AttachmentName),
                    Snippet = Snippet(d, query),
                    Score = float.IsNaN(sd.Score) ? 0 : sd.Score,
                });
            }
            return new SearchResults { TotalHits = top.TotalHits, Hits = hits, Elapsed = sw.Elapsed };
        }
        finally
        {
            _searcherManager.Release(searcher);
        }
    }

    // QueryScorer with a field name only highlights terms of that field, so a highlighter is made per field.
    private static Highlighter CreateHighlighter(Query query, string field, int fragmentSize)
    {
        var h = new Highlighter(new SimpleHTMLFormatter(Highlight.Start, Highlight.End), new QueryScorer(query, field))
        {
            TextFragmenter = fragmentSize > 0 ? new SimpleFragmenter(fragmentSize) : new NullFragmenter(),
            MaxDocCharsToAnalyze = fragmentSize > 0 ? 100_000 : int.MaxValue,
        };
        return h;
    }

    private string Snippet(Document d, Query query)
    {
        foreach (var field in new[] { Fields.Body, Fields.AttachmentContentStored })
        {
            foreach (var text in d.GetValues(field))
            {
                var analyzeAs = field == Fields.AttachmentContentStored ? Fields.AttachmentContent : field;
                var frag = HighlightText(CreateHighlighter(query, analyzeAs, 160), analyzeAs, text, 2, " … ");
                if (!string.IsNullOrEmpty(frag)) return frag;
            }
        }
        var body = d.Get(Fields.Body) ?? "";
        return Collapse(body.Length > 200 ? body[..200] : body);
    }

    private string? HighlightText(Highlighter highlighter, string field, string text, int maxFragments, string separator)
    {
        if (string.IsNullOrEmpty(text)) return null;
        try
        {
            var frags = highlighter.GetBestFragments(_analyzer.GetTokenStream(field, text), text, maxFragments, separator);
            return string.IsNullOrWhiteSpace(frags) ? null : Collapse(frags);
        }
        catch (InvalidTokenOffsetsException)
        {
            return null;
        }
    }

    private static string Collapse(string s) => System.Text.RegularExpressions.Regex.Replace(s, "\\s+", " ").Trim();

    private static DateTime? GetDate(Document d)
    {
        var f = d.GetField(Fields.Date);
        var v = f?.GetInt64Value();
        return v is { } ticks ? new DateTime(ticks, DateTimeKind.Utc).ToLocalTime() : null;
    }

    /// <summary>Full stored data of one message (for the preview pane).</summary>
    public MessageDetails? GetMessage(string id)
    {
        _searcherManager.MaybeRefresh();
        var searcher = _searcherManager.Acquire();
        try
        {
            var top = searcher.Search(new TermQuery(new Term(Fields.Id, id)), 1);
            if (top.TotalHits == 0) return null;
            var d = searcher.Doc(top.ScoreDocs[0].Doc);
            return new MessageDetails
            {
                Id = id,
                SourcePath = d.Get(Fields.SourcePath),
                Folder = d.Get(Fields.Folder) ?? "",
                Subject = d.Get(Fields.Subject) ?? "",
                From = d.Get(Fields.From) ?? "",
                To = d.Get(Fields.To) ?? "",
                Cc = d.Get(Fields.Cc) ?? "",
                Bcc = d.Get(Fields.Bcc) ?? "",
                Date = GetDate(d),
                Body = d.Get(Fields.Body) ?? "",
                Attachments = d.GetValues(Fields.AttachmentInfo).Select(ParseAttachmentInfo).ToList(),
            };
        }
        finally
        {
            _searcherManager.Release(searcher);
        }
    }

    /// <summary>Text with every match of the query marked (for highlighting the whole body in the preview).</summary>
    public string HighlightAll(SearchQuery q, string field, string text)
    {
        var highlighter = CreateHighlighter(BuildQuery(q), field, 0);
        highlighter.MaxDocCharsToAnalyze = Math.Max(text.Length, 1);
        return HighlightTextFull(highlighter, field, text) ?? text;
    }

    private string? HighlightTextFull(Highlighter highlighter, string field, string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        try
        {
            return highlighter.GetBestFragment(_analyzer.GetTokenStream(field, text), text);
        }
        catch (InvalidTokenOffsetsException) { return null; }
    }

    private static AttachmentInfo ParseAttachmentInfo(string s)
    {
        var parts = s.Split('\t', 3);
        return new AttachmentInfo(
            parts.Length > 0 && int.TryParse(parts[0], out var i) ? i : -1,
            parts.Length > 2 ? parts[2] : s,
            parts.Length > 1 && long.TryParse(parts[1], out var size) ? size : 0);
    }

    public void Dispose()
    {
        _searcherManager.Dispose();
        _writer.Dispose();
        _analyzer.Dispose();
        _directory.Dispose();
    }
}
