// "GS02" texture block that follows the geometry in Enthusia PC models.
using System.Text;

class Gs02
{
    public class Tex
    {
        public int Index, Pos; public ushort[] U = Array.Empty<ushort>(); public ulong Tex0;
        public int W, H, Psm, Tbp, Tbw, Cbp, Cpsm, Csa;
        public int Bpp => Psm switch { 0x00 => 32, 0x01 => 24, 0x02 => 16, 0x0A => 16, 0x13 => 8, 0x14 => 4, 0x1B => 8, 0x24 => 4, 0x2C => 4, _ => 0 };
        public int Bytes => W * H * Bpp / 8;
    }

    public int Start, Count, EntrySize, TableSize, DataSize;
    /// Header u16 +6: blocks of the CLUT area at the start of the upload; textures sit at TBP + this (0x20 or 0x40 per car).
    /// u16 +6 + u16 +0xC + u16 +0xE = upload size in blocks on all 211 set-A cars.
    public int TexBase => BitConverter.ToUInt16(B, Start + 6);
    public List<Tex> Texs = new();
    public byte[] B;

    public Gs02(byte[] b, int start)
    {
        B = b; Start = start;
        if (Encoding.ASCII.GetString(b, start, 4) != "GS02") throw new InvalidDataException("no GS02 at " + start.ToString("X"));
        Count = BitConverter.ToUInt16(b, start + 6 - 2 + 2 - 2); // u16 at +4
        Count = BitConverter.ToUInt16(b, start + 4);
        EntrySize = 0x30;
        TableSize = BitConverter.ToInt32(b, start + 0x10);
        DataSize = BitConverter.ToInt32(b, start + 0x1C);
        for (int i = 0; i < Count; i++)
        {
            int p = start + 0x20 + i * EntrySize;
            var t = new Tex { Index = i, Pos = p, U = Enumerable.Range(0, 24).Select(k => BitConverter.ToUInt16(b, p + k * 2)).ToArray() };
            t.Tex0 = BitConverter.ToUInt64(b, p + 0x10);
            t.Tbp = (int)(t.Tex0 & 0x3FFF); t.Tbw = (int)((t.Tex0 >> 14) & 0x3F); t.Psm = (int)((t.Tex0 >> 20) & 0x3F);
            t.W = 1 << (int)((t.Tex0 >> 26) & 0xF); t.H = 1 << (int)((t.Tex0 >> 30) & 0xF);
            t.Cbp = (int)((t.Tex0 >> 37) & 0x3FFF); t.Cpsm = (int)((t.Tex0 >> 51) & 0xF); t.Csa = (int)((t.Tex0 >> 56) & 0x1F);
            Texs.Add(t);
        }
    }

    /// GS memory with every IMAGE upload of the data area.
    public GsMem LoadMemory()
    {
        var g = new GsMem();
        foreach (var u in GsPackets.Walk(B, Start + TableSize, B.Length, null))
            if (u.Dpsm == 0) g.UploadCT32(u.Dbp, u.Dbw, u.Dx, u.Dy, u.W, u.H, B, u.DataPos);
        return g;
    }

    /// CLUT block of a texture (relative): 8-bit -> TEX0.CBP, 4-bit -> CBP of the second register at +0x20 (CSA from TEX0).
    public static int ClutCbp(Tex t, byte[] b) => t.Bpp == 8 ? t.Cbp : (int)((BitConverter.ToUInt64(b, t.Pos + 0x20) >> 37) & 0x3FFF);

    /// Upload layout from the header: [0, u16 +6) CLUTs, then the 4-bit textures (u16 +0xC blocks), then the 8-bit textures
    /// (u16 +0xE blocks). TBP counts from the start of its own group (checked on every car: no group overflows its size).
    public int GroupBase(Tex t) => t.Bpp == 8 ? TexBase + BitConverter.ToUInt16(B, Start + 0xC) : TexBase;

    /// RGBA8 pixels (PS2 alpha 0x80 = opaque -> 255). Null when the texture is loaded at runtime (TBP 3FFF) or unsupported.
    /// tbpBase < 0 = group base from the header.
    public byte[]? Decode(Tex t, GsMem g, int tbpBase, int clutBase)
    {
        if (t.Tbp == 0x3FFF || (IsRuntimeBuffer(t) && Environment.GetEnvironmentVariable("ENTH_ALLBUF") != "1") || (t.Bpp != 4 && t.Bpp != 8 && t.Bpp != 32)) return null;
        if (tbpBase < 0) tbpBase = GroupBase(t);
        var o = new byte[t.W * t.H * 4];
        uint[]? clut = t.Bpp == 32 ? null : g.Clut(clutBase + ClutCbp(t, B), t.Bpp == 8 ? 256 : 16, t.Bpp == 8 ? 0 : t.Csa);
        int bw = Math.Max(t.Tbw, 1);
        for (int y = 0; y < t.H; y++)
            for (int x = 0; x < t.W; x++)
            {
                uint c = t.Bpp == 8 ? clut![g.Read8(tbpBase + t.Tbp, bw, x, y)] : t.Bpp == 4 ? clut![g.Read4(tbpBase + t.Tbp, bw, x, y)] : g.Read32(tbpBase + t.Tbp, bw, x, y);
                int p = (y * t.W + x) * 4;
                o[p] = (byte)c; o[p + 1] = (byte)(c >> 8); o[p + 2] = (byte)(c >> 16); o[p + 3] = (byte)Math.Min(255, ((c >> 24) & 0xFF) * 2);
            }
        return o;
    }

    /// Block range [tbp, tbp + blocks) of a texture (256-byte blocks).
    public static (int a, int b) Blocks(Tex t) => (t.Tbp, t.Tbp + Math.Max(1, t.Bytes / 256));

    /// A texture whose blocks overlap two or more other textures is a buffer filled at runtime (car paint).
    public bool IsRuntimeBuffer(Tex t)
    {
        if (t.Tbp == 0x3FFF) return false;
        var (a, b) = Blocks(t);
        int n = Texs.Count(o => o != t && o.Bpp == t.Bpp && o.Tbp != 0x3FFF && Blocks(o).a < b && Blocks(o).b > a);
        return n >= 2;
    }

    /// Average colour of a texture's palette (for runtime textures such as the paint buffer, group 2). Null if no CLUT.
    public (float r, float g, float b)? PaletteColour(Tex t, GsMem g, int clutBase)
    {
        if (t.Bpp != 4 && t.Bpp != 8) return null;
        if (t.Tbp == 0x3FFF) return null;
        var c = g.Clut(clutBase + ClutCbp(t, B), t.Bpp == 8 ? 256 : 16, t.Bpp == 8 ? 0 : t.Csa);
        double r = 0, gg = 0, bb = 0; foreach (var x in c) { r += x & 0xFF; gg += (x >> 8) & 0xFF; bb += (x >> 16) & 0xFF; }
        return ((float)(r / c.Length / 255), (float)(gg / c.Length / 255), (float)(bb / c.Length / 255));
    }

    public string Dump()
    {
        var sb = new StringBuilder($"GS02 at {Start:X} count {Count} table {TableSize:X} data {DataSize:X} header {Convert.ToHexString(B, Start, 32)}\n");
        long sum = 0;
        foreach (var t in Texs)
        {
            sb.AppendLine($"{t.Index,3} {t.W,4}x{t.H,-4} psm {t.Psm:X2} bpp {t.Bpp,2} bytes {t.Bytes,6} tbp {t.Tbp:X4} tbw {t.Tbw} cbp {t.Cbp:X4} cpsm {t.Cpsm} csa {t.Csa}  u: {string.Join(' ', t.U.Select(x => x.ToString("X4")))}");
            sum += t.Bytes;
        }
        sb.AppendLine($"sum pixel bytes {sum:X} ({sum})");
        return sb.ToString();
    }
}
