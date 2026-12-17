using System.Text;

namespace PstSearch.Core.Extraction;

/// <summary>
/// Minimal RTF to plain text converter: skips control words and destination groups
/// (fonts, colours, pictures), handles \'xx hex escapes (with \ansicpg code page) and \uN unicode.
/// Good enough for full-text indexing, not for display.
/// </summary>
public static class RtfText
{
    private static readonly HashSet<string> SkipDestinations = new()
    {
        "fonttbl", "colortbl", "stylesheet", "info", "pict", "object", "themedata", "colorschememapping",
        "datastore", "latentstyles", "listtable", "listoverridetable", "rsidtbl", "generator", "xmlnstbl",
        "mmathPr", "header", "footer", "headerl", "headerr", "footerl", "footerr", "fldinst", "bkmkstart", "bkmkend",
    };

    public static string ToPlainText(string rtf)
    {
        TextDecoding.EnsureCodePages();
        if (!rtf.TrimStart().StartsWith("{\\rtf", StringComparison.Ordinal)) return rtf;

        var sb = new StringBuilder(rtf.Length / 2);
        var encoding = Encoding.GetEncoding(1252);
        var stack = new Stack<(bool skip, int uc)>();
        bool skip = false;
        int uc = 1;       // number of fallback chars after \uN
        int pendingSkip = 0;
        var hexBytes = new List<byte>();

        void FlushHex()
        {
            if (hexBytes.Count == 0) return;
            if (!skip) sb.Append(encoding.GetString(hexBytes.ToArray()));
            hexBytes.Clear();
        }

        int i = 0;
        while (i < rtf.Length)
        {
            char c = rtf[i];
            if (c == '{')
            {
                FlushHex();
                stack.Push((skip, uc));
                i++;
                if (i + 1 < rtf.Length && rtf[i] == '\\' && rtf[i + 1] == '*') skip = true;
                continue;
            }
            if (c == '}')
            {
                FlushHex();
                if (stack.Count > 0) (skip, uc) = stack.Pop();
                i++;
                continue;
            }
            if (c == '\\')
            {
                i++;
                if (i >= rtf.Length) break;
                char n = rtf[i];
                if (n == '\'')
                {
                    if (i + 2 < rtf.Length && byte.TryParse(rtf.AsSpan(i + 1, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
                    {
                        if (pendingSkip > 0) pendingSkip--;
                        else hexBytes.Add(b);
                    }
                    i += 3;
                    continue;
                }
                FlushHex();
                if (!char.IsLetter(n))
                {
                    if (!skip)
                    {
                        if (n is '\\' or '{' or '}') sb.Append(n);
                        else if (n == '~') sb.Append(' ');
                        else if (n is '\n' or '\r') sb.Append('\n');
                    }
                    i++;
                    continue;
                }
                int start = i;
                while (i < rtf.Length && char.IsLetter(rtf[i])) i++;
                var word = rtf.Substring(start, i - start);
                int? param = null;
                int pStart = i;
                if (i < rtf.Length && (rtf[i] == '-' || char.IsDigit(rtf[i])))
                {
                    i++;
                    while (i < rtf.Length && char.IsDigit(rtf[i])) i++;
                    if (int.TryParse(rtf.AsSpan(pStart, i - pStart), out var p)) param = p;
                }
                if (i < rtf.Length && rtf[i] == ' ') i++;

                switch (word)
                {
                    case "par" or "line" or "row" or "sect" or "page":
                        if (!skip) sb.Append('\n');
                        break;
                    case "tab" or "cell":
                        if (!skip) sb.Append('\t');
                        break;
                    case "ansicpg" when param.HasValue:
                        try { encoding = Encoding.GetEncoding(param.Value); } catch { }
                        break;
                    case "uc" when param.HasValue:
                        uc = param.Value;
                        break;
                    case "u" when param.HasValue:
                        if (!skip) sb.Append((char)(param.Value < 0 ? param.Value + 65536 : param.Value));
                        pendingSkip = uc;
                        break;
                    default:
                        if (SkipDestinations.Contains(word)) skip = true;
                        break;
                }
                continue;
            }
            if (c is '\r' or '\n') { i++; continue; }
            FlushHex();
            if (pendingSkip > 0) { pendingSkip--; i++; continue; }
            if (!skip) sb.Append(c);
            i++;
        }
        FlushHex();
        return sb.ToString();
    }
}
