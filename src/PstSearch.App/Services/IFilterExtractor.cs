using System.Runtime.InteropServices;
using System.Text;

namespace PstSearch.App.Services;

/// <summary>
/// Text extraction through the Windows IFilter interface - the same filters Windows Search uses.
/// Used as a fallback for formats the built-in extractors do not handle (e.g. .ppt, .vsd, .msg,
/// or PDF/Office files that failed to parse), as long as a filter is installed for the extension
/// (Office installs filters for its formats; Adobe Reader adds one for PDF).
/// </summary>
public static class IFilterExtractor
{
    private const long MaxBytes = 50L * 1024 * 1024;
    private const int MaxChars = 2_000_000;

    public static string? Extract(byte[] data, string extension)
    {
        if (data.Length == 0 || data.Length > MaxBytes || string.IsNullOrEmpty(extension)) return null;

        Directory.CreateDirectory(AppPaths.Temp);
        var tmp = Path.Combine(AppPaths.Temp, Guid.NewGuid().ToString("N") + extension);
        File.WriteAllBytes(tmp, data);
        IFilter? filter = null;
        try
        {
            if (LoadIFilter(tmp, IntPtr.Zero, out var unk) != 0 || unk == IntPtr.Zero) return null;
            try { filter = (IFilter)Marshal.GetObjectForIUnknown(unk); }
            finally { Marshal.Release(unk); }

            const IFILTER_INIT flags = IFILTER_INIT.CANON_PARAGRAPHS | IFILTER_INIT.HARD_LINE_BREAKS |
                                       IFILTER_INIT.CANON_HYPHENS | IFILTER_INIT.CANON_SPACES |
                                       IFILTER_INIT.APPLY_INDEX_ATTRIBUTES | IFILTER_INIT.INDEXING_ONLY;
            if (filter.Init(flags, 0, IntPtr.Zero, out _) != 0) return null;

            var sb = new StringBuilder();
            var buffer = new char[8192];
            while (sb.Length < MaxChars)
            {
                var hr = filter.GetChunk(out var chunk);
                if (hr == FILTER_E_END_OF_CHUNKS) break;
                if (hr < 0) break;
                if ((chunk.flags & CHUNKSTATE.CHUNK_TEXT) == 0) continue;

                while (sb.Length < MaxChars)
                {
                    uint len = (uint)buffer.Length;
                    hr = filter.GetText(ref len, buffer);
                    if (hr == FILTER_E_NO_MORE_TEXT || hr == FILTER_E_NO_TEXT) break;
                    if (hr < 0) break;
                    sb.Append(buffer, 0, (int)Math.Min(len, (uint)buffer.Length));
                    if (hr == FILTER_S_LAST_TEXT) break;
                }
                sb.Append('\n');
            }
            return sb.Length == 0 ? null : sb.ToString();
        }
        catch
        {
            return null;
        }
        finally
        {
            if (filter != null) Marshal.ReleaseComObject(filter);
            try { File.Delete(tmp); } catch { }
        }
    }

    private const int FILTER_E_END_OF_CHUNKS = unchecked((int)0x80041700);
    private const int FILTER_E_NO_MORE_TEXT = unchecked((int)0x80041701);
    private const int FILTER_E_NO_TEXT = unchecked((int)0x80041705);
    private const int FILTER_S_LAST_TEXT = 0x00041709;

    [DllImport("query.dll", CharSet = CharSet.Unicode)]
    private static extern int LoadIFilter(string pwcsPath, IntPtr pUnkOuter, out IntPtr ppIUnk);

    [Flags]
    private enum IFILTER_INIT : uint
    {
        CANON_PARAGRAPHS = 1, HARD_LINE_BREAKS = 2, CANON_HYPHENS = 4, CANON_SPACES = 8,
        APPLY_INDEX_ATTRIBUTES = 16, APPLY_OTHER_ATTRIBUTES = 32, INDEXING_ONLY = 64,
    }

    [Flags]
    private enum CHUNKSTATE : int { CHUNK_TEXT = 1, CHUNK_VALUE = 2, CHUNK_FILTER_OWNED_VALUE = 4 }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPSPEC
    {
        public uint ulKind;
        public IntPtr data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FULLPROPSPEC
    {
        public Guid guidPropSet;
        public PROPSPEC psProperty;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STAT_CHUNK
    {
        public uint idChunk;
        public int breakType;
        public CHUNKSTATE flags;
        public uint locale;
        public FULLPROPSPEC attribute;
        public uint idChunkSource;
        public uint cwcStartSource;
        public uint cwcLenSource;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILTERREGION
    {
        public uint idChunk;
        public uint cwcStart;
        public uint cwcExtent;
    }

    [ComImport, Guid("89BCB740-6119-101A-BCB7-00DD010655AF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFilter
    {
        [PreserveSig] int Init(IFILTER_INIT grfFlags, int cAttributes, IntPtr aAttributes, out uint pdwFlags);
        [PreserveSig] int GetChunk(out STAT_CHUNK pStat);
        [PreserveSig] int GetText(ref uint pcwcBuffer, [Out, MarshalAs(UnmanagedType.LPArray)] char[] awcBuffer);
        [PreserveSig] int GetValue(out IntPtr ppPropValue);
        [PreserveSig] int BindRegion(FILTERREGION origPos, ref Guid riid, out IntPtr ppunk);
    }
}
