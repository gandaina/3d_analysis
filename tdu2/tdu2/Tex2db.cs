namespace Tdu2;

/// <summary>
/// .2db texture (Xbox 360): REAL header + BMAP chunk. +0x20 name8, +0x28 u16 width, +0x2A u16 height, +0x2F u8 mips,
/// +0x30 u32 format: 0x84 DXT1, 0x88 DXT5, 0x90 A8R8G8B8, 0xC4 / 0xC8 cube map DXT1 / DXT5 (bit 0x40 = cube; face 0 shown).
/// Survey of all 39,289 game textures: only these 5 values. Pixels at 0x1000: Xbox 360 tiled, 16-bit swapped (DXT).
/// </summary>
internal sealed class Tex2db
{
    public string Name = "";
    public int Width, Height, Mips, Format;
    public uint W3C, W40;
    public byte[] File = [];
    public const int DataStart = 0x1000;

    public static Tex2db Parse(byte[] d)
    {
        var t = new Tex2db { File = d };
        if (d.Length < 0x48 || RealFile.Tag4(d, 12) != ".2DB") throw new InvalidDataException("not .2DB");
        t.Name = RealFile.Name8(d, 0x20);
        t.Width = Xmbf.U16(d, 0x28); t.Height = Xmbf.U16(d, 0x2A);
        t.Mips = d[0x2F]; t.Format = (int)Xmbf.U32(d, 0x30);
        t.W3C = Xmbf.U32(d, 0x3C); t.W40 = Xmbf.U32(d, 0x40);
        return t;
    }

    public bool IsCube => (Format & 0x40) != 0;
    public string? FormatName => (Format & ~0x40) switch { 0x84 => "DXT1", 0x88 => "DXT5", 0x90 => "ARGB", _ => null };
    public string Describe => (FormatName ?? $"0x{Format:X2}") + (IsCube ? " cube" : "");

    /// <summary>Level 0 (face 0 of a cube) to RGBA, or null when the format is not known.</summary>
    public byte[]? DecodeRgba()
    {
        var fmt = FormatName;
        if (fmt == null || File.Length <= DataStart) return null;
        if (fmt == "ARGB")
        {
            var raw = File.AsSpan(DataStart).ToArray();
            var lin = Tex.Untile(raw, Width, Height, 4, true, false);
            return Tex.Decode(lin, Width, Height, "ARGB");
        }
        int bpb = fmt == "DXT1" ? 8 : 16;
        int bw = Math.Max(1, (Width + 3) / 4), bh = Math.Max(1, (Height + 3) / 4);
        var src = File.AsSpan(DataStart).ToArray();
        var blocks = Tex.Untile(src, bw, bh, bpb);
        var px = Tex.Decode(blocks, bw * 4, bh * 4, fmt);
        if (bw * 4 == Width && bh * 4 == Height) return px;
        var o = new byte[Width * Height * 4];
        for (int y = 0; y < Height; y++) Array.Copy(px, y * bw * 16, o, y * Width * 4, Width * 4);
        return o;
    }

    /// <summary>True when some pixel is not opaque (DXT5 / ARGB only).</summary>
    public static bool HasAlpha(byte[] rgba)
    {
        for (int i = 3; i < rgba.Length; i += 4) if (rgba[i] < 250) return true;
        return false;
    }
}
