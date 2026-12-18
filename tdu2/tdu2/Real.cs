using System.Text;

namespace Tdu2;

/// <summary>
/// Eden "REAL" resource files (.3dg geometry, .3dd scene, .2dm materials, .2db textures), Xbox 360 = byte swapped.
/// File header 16 bytes: u32 version, u32 0, u32 file size, tag (".3DG" stored reversed "GD3.").
/// Chunk header 16 bytes: tag (reversed), u32 0, u32 total size, u32 header/children start. Children follow the
/// chunk header when start &lt; size. Names are 8-byte ids stored as a swapped u64 (read backwards).
/// </summary>
internal sealed class RealChunk
{
    public string Tag = "";
    public int Offset, Size, DataStart;
    public readonly List<RealChunk> Children = new();
    public int DataOffset => Offset + DataStart;
    public int DataSize => Size - DataStart;

    public RealChunk? Find(string tag) => Children.FirstOrDefault(c => c.Tag == tag);
    public IEnumerable<RealChunk> All(string tag) => Children.Where(c => c.Tag == tag);
}

internal sealed class RealFile
{
    public byte[] D = [];
    public uint Version;
    public string Tag = "";
    public readonly List<RealChunk> Chunks = new();

    public static string Tag4(byte[] d, int p) => new string(new[] { (char)d[p + 3], (char)d[p + 2], (char)d[p + 1], (char)d[p] });

    /// <summary>8-byte name stored swapped (big endian u64, first character in the LAST byte): see <see cref="Names"/>.</summary>
    public static string Name8(byte[] d, int p)
    {
        ulong k = 0;
        for (int i = 7; i >= 0; i--) k = k << 8 | d[p + i];
        return Names.Text(k);
    }

    static bool IsTag(byte[] d, int p)
    {
        for (int i = 0; i < 4; i++) { byte c = d[p + i]; if (!(c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '.' || c == '_')) return false; }
        return true;
    }

    public static RealFile Load(byte[] d)
    {
        var f = new RealFile { D = d, Version = Xmbf.U32(d, 0), Tag = Tag4(d, 12) };
        int end = Math.Min(d.Length, (int)Xmbf.U32(d, 8));
        f.Read(16, end, f.Chunks, 0);
        return f;
    }

    void Read(int p, int end, List<RealChunk> into, int depth)
    {
        while (p + 16 <= end && IsTag(D, p))
        {
            var c = new RealChunk { Tag = Tag4(D, p), Offset = p, Size = (int)Xmbf.U32(D, p + 8), DataStart = (int)Xmbf.U32(D, p + 12) };
            if (c.Size < 16 || p + c.Size > end) break;
            if (c.DataStart > 16 && c.DataStart < c.Size && depth < 8) { } // header with payload, children after? (studied later)
            if (c.DataStart == 16 && c.Size > 16 && depth < 8) Read(p + 16, p + c.Size, c.Children, depth + 1);
            into.Add(c);
            p += c.Size;
        }
    }

    public void Dump(TextWriter w)
    {
        w.WriteLine($"{Tag} version {Version:X8} size {D.Length}");
        void Rec(List<RealChunk> l, string ind)
        {
            foreach (var c in l)
            {
                w.WriteLine($"{ind}{c.Tag} @{c.Offset:X6} size {c.Size:X6} start {c.DataStart:X}{(c.Children.Count > 0 ? $" [{c.Children.Count}]" : "")}");
                if (c.Children.Count > 0) Rec(c.Children, ind + "  ");
            }
        }
        Rec(Chunks, "  ");
    }
}
