using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Core;
using Lucene.Net.Analysis.Miscellaneous;
using Lucene.Net.Analysis.Pl;
using Lucene.Net.Analysis.Util;
using Lucene.Net.Util;

namespace PstSearch.Core.Indexing;

internal static class Analyzers
{
    public const LuceneVersion Version = LuceneVersion.LUCENE_48;

    /// <summary>
    /// Analyzer for every field: Polish stemming for natural language fields (subject, body,
    /// attachment content), and a simple letter/digit splitter for names, addresses and file names
    /// so that "jan.kowalski@firma.pl" or "faktura_2023-01.pdf" can be found by any of their parts.
    /// </summary>
    public static Analyzer Create()
    {
        var polish = new PolishAnalyzer(Version);
        var names = new NameAnalyzer();
        return new PerFieldAnalyzerWrapper(polish, new Dictionary<string, Analyzer>
        {
            [Fields.From] = names,
            [Fields.To] = names,
            [Fields.Cc] = names,
            [Fields.Bcc] = names,
            [Fields.AttachmentName] = names,
            [Fields.Folder] = names,
            [Fields.Id] = new KeywordAnalyzer(),
            [Fields.Source] = new KeywordAnalyzer(),
            [Fields.HasAttachments] = new KeywordAnalyzer(),
        });
    }
}

/// <summary>Splits on anything that is not a letter or digit, lower-cases and removes diacritics.</summary>
internal sealed class NameAnalyzer : Analyzer
{
    protected override TokenStreamComponents CreateComponents(string fieldName, TextReader reader)
    {
        var tokenizer = new LetterOrDigitTokenizer(Analyzers.Version, reader);
        TokenStream stream = new LowerCaseFilter(Analyzers.Version, tokenizer);
        stream = new ASCIIFoldingFilter(stream);
        return new TokenStreamComponents(tokenizer, stream);
    }

    private sealed class LetterOrDigitTokenizer : CharTokenizer
    {
        public LetterOrDigitTokenizer(LuceneVersion version, TextReader input) : base(version, input) { }
        protected override bool IsTokenChar(int c) => char.IsLetterOrDigit((char)c) || (c > 0xFFFF && char.IsLetterOrDigit(char.ConvertFromUtf32(c), 0));
    }
}
