using System.IO.Compression;
namespace Tdu2;

// Xbox 360 texture helpers: untile, DXT/DXN decode, PNG writer.
static class Tex
{
    // XGAddress2DTiledOffset: x, y, width in blocks; bpb = bytes per block. Returns block index.
    public static int TiledOffset(int x, int y, int width, int bpb)
    {
        int alignedWidth = (width + 31) & ~31;
        int logBpp = (bpb >> 2) + ((bpb >> 1) >> (bpb >> 2));
        int macro = ((x >> 5) + (y >> 5) * (alignedWidth >> 5)) << (logBpp + 7);
        int micro = ((x & 7) + ((y & 6) << 2)) << logBpp;
        int offset = macro + ((micro & ~15) << 1) + (micro & 15) + ((y & 8) << (3 + logBpp)) + ((y & 1) << 4);
        return (((offset & ~511) << 3) + ((offset & 448) << 2) + (offset & 63) +
                ((y & 16) << 7) + (((((y & 8) >> 2) + (x >> 3)) & 3) << 6)) >> logBpp;
    }

    // Untiles level 0 into linear blocks, swapping 16-bit words (big-endian GPU data).
    public static byte[] Untile(byte[] src, int wBlocks, int hBlocks, int bpb, bool tiled = true, bool swap = true)
    {
        var dst = new byte[wBlocks * hBlocks * bpb];
        for (int y = 0; y < hBlocks; y++)
            for (int x = 0; x < wBlocks; x++)
            {
                int s = (tiled ? TiledOffset(x, y, wBlocks, bpb) : y * wBlocks + x) * bpb;
                int d = (y * wBlocks + x) * bpb;
                if (s + bpb > src.Length) continue;
                for (int i = 0; i < bpb; i += 2)
                {
                    dst[d + i] = swap ? src[s + i + 1] : src[s + i];
                    dst[d + i + 1] = swap ? src[s + i] : src[s + i + 1];
                }
            }
        return dst;
    }

    static void Rgb565(int c, out int r, out int g, out int b)
    {
        r = (c >> 11 & 31) * 255 / 31; g = (c >> 5 & 63) * 255 / 63; b = (c & 31) * 255 / 31;
    }

    // Decodes linear BC1/BC3/BC5 blocks to RGBA (w, h in pixels, multiples of 4 assumed after rounding).
    public static byte[] Decode(byte[] blk, int w, int h, string fmt)
    {
        var px = new byte[w * h * 4];
        if (fmt == "ARGB")
        {
            for (int i = 0; i < w * h && i * 4 + 3 < blk.Length; i++)
            {
                // big-endian A R G B, not swapped
                px[i * 4] = blk[i * 4 + 1]; px[i * 4 + 1] = blk[i * 4 + 2]; px[i * 4 + 2] = blk[i * 4 + 3]; px[i * 4 + 3] = blk[i * 4];
            }
            return px;
        }
        int bw = (w + 3) / 4, bh = (h + 3) / 4;
        int bpb = fmt == "DXT1" ? 8 : 16;
        var col = new int[4 * 4]; var alpha = new int[16]; var a2 = new int[16];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                int o = (by * bw + bx) * bpb;
                for (int i = 0; i < 16; i++) { alpha[i] = 255; a2[i] = 0; }
                int[] rgb = new int[16 * 3];
                if (fmt == "DXN")
                {
                    Bc4(blk, o, alpha);   // X (red)
                    Bc4(blk, o + 8, a2);  // Y (green)
                    for (int i = 0; i < 16; i++)
                    {
                        double nx = alpha[i] / 127.5 - 1, ny = a2[i] / 127.5 - 1;
                        double nz = Math.Sqrt(Math.Max(0, 1 - nx * nx - ny * ny));
                        rgb[i * 3] = alpha[i]; rgb[i * 3 + 1] = a2[i]; rgb[i * 3 + 2] = (int)((nz + 1) * 127.5);
                        alpha[i] = 255;
                    }
                }
                else
                {
                    int co = o;
                    if (fmt == "DXT5") { Bc4(blk, o, alpha); co = o + 8; }
                    int c0 = blk[co] | blk[co + 1] << 8, c1 = blk[co + 2] | blk[co + 3] << 8;
                    Rgb565(c0, out col[0], out col[1], out col[2]);
                    Rgb565(c1, out col[3], out col[4], out col[5]);
                    bool four = c0 > c1 || fmt != "DXT1";
                    for (int k = 0; k < 3; k++)
                    {
                        if (four)
                        {
                            col[6 + k] = (2 * col[k] + col[3 + k]) / 3;
                            col[9 + k] = (col[k] + 2 * col[3 + k]) / 3;
                        }
                        else { col[6 + k] = (col[k] + col[3 + k]) / 2; col[9 + k] = 0; }
                    }
                    uint idx = (uint)(blk[co + 4] | blk[co + 5] << 8 | blk[co + 6] << 16 | blk[co + 7] << 24);
                    for (int i = 0; i < 16; i++)
                    {
                        int s = (int)(idx >> (2 * i) & 3);
                        rgb[i * 3] = col[s * 3]; rgb[i * 3 + 1] = col[s * 3 + 1]; rgb[i * 3 + 2] = col[s * 3 + 2];
                        if (fmt == "DXT1" && !four && s == 3) alpha[i] = 0;
                    }
                }
                for (int i = 0; i < 16; i++)
                {
                    int x = bx * 4 + (i & 3), y = by * 4 + (i >> 2);
                    if (x >= w || y >= h) continue;
                    int p = (y * w + x) * 4;
                    px[p] = (byte)rgb[i * 3]; px[p + 1] = (byte)rgb[i * 3 + 1]; px[p + 2] = (byte)rgb[i * 3 + 2]; px[p + 3] = (byte)alpha[i];
                }
            }
        return px;
    }

    static void Bc4(byte[] b, int o, int[] outv)
    {
        int a0 = b[o], a1 = b[o + 1];
        var t = new int[8]; t[0] = a0; t[1] = a1;
        if (a0 > a1) for (int i = 1; i < 7; i++) t[i + 1] = ((7 - i) * a0 + i * a1) / 7;
        else { for (int i = 1; i < 5; i++) t[i + 1] = ((5 - i) * a0 + i * a1) / 5; t[6] = 0; t[7] = 255; }
        ulong bits = 0; for (int i = 0; i < 6; i++) bits |= (ulong)b[o + 2 + i] << (8 * i);
        for (int i = 0; i < 16; i++) outv[i] = t[(int)(bits >> (3 * i) & 7)];
    }

    public static void WritePng(string path, byte[] rgba, int w, int h, bool alpha = true)
    {
        int ch = alpha ? 4 : 3;
        var raw = new MemoryStream();
        for (int y = 0; y < h; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < w; x++) raw.Write(rgba, (y * w + x) * 4, ch);
        }
        var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, true)) raw.WriteTo(zs);
        using var f = File.Create(path);
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BE(ihdr, 0, w); BE(ihdr, 4, h); ihdr[8] = 8; ihdr[9] = (byte)(alpha ? 6 : 2);
        Chunk(f, "IHDR", ihdr); Chunk(f, "IDAT", z.ToArray()); Chunk(f, "IEND", Array.Empty<byte>());
    }

    static void BE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, data.Length); s.Write(len);
        var td = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) td[i] = (byte)type[i];
        data.CopyTo(td, 4);
        s.Write(td);
        var crc = new byte[4]; BE(crc, 0, (int)Crc(td)); s.Write(crc);
    }

    static uint[]? crcTable;
    static uint Crc(byte[] d)
    {
        if (crcTable == null)
        {
            crcTable = new uint[256];
            for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; crcTable[n] = c; }
        }
        uint r = 0xFFFFFFFF;
        foreach (var b in d) r = crcTable[(r ^ b) & 0xFF] ^ (r >> 8);
        return r ^ 0xFFFFFFFF;
    }
}
