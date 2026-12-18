// PS2 GS local memory emulation (CT32 upload, PSMT8/PSMT4/CT32 reads) + DMA/GIF packet walker.
using System.Text;

class GsMem
{
    public readonly byte[] M = new byte[4 * 1024 * 1024];

    static readonly int[,] Block32 = { { 0, 1, 4, 5, 16, 17, 20, 21 }, { 2, 3, 6, 7, 18, 19, 22, 23 }, { 8, 9, 12, 13, 24, 25, 28, 29 }, { 10, 11, 14, 15, 26, 27, 30, 31 } };
    static readonly int[,] Block4 = { { 0, 2, 8, 10 }, { 1, 3, 9, 11 }, { 4, 6, 12, 14 }, { 5, 7, 13, 15 }, { 16, 18, 24, 26 }, { 17, 19, 25, 27 }, { 20, 22, 28, 30 }, { 21, 23, 29, 31 } };
    static readonly int[,] Col32 = {
        { 0, 1, 4, 5, 8, 9, 12, 13 }, { 2, 3, 6, 7, 10, 11, 14, 15 }, { 16, 17, 20, 21, 24, 25, 28, 29 }, { 18, 19, 22, 23, 26, 27, 30, 31 },
        { 32, 33, 36, 37, 40, 41, 44, 45 }, { 34, 35, 38, 39, 42, 43, 46, 47 }, { 48, 49, 52, 53, 56, 57, 60, 61 }, { 50, 51, 54, 55, 58, 59, 62, 63 } };

    /// byte address of CT32 pixel. bp in blocks (256 B), bw in 64-pixel units.
    public static int Addr32(int bp, int bw, int x, int y)
    {
        int page = (y >> 5) * Math.Max(bw, 1) + (x >> 6);
        int blk = Block32[(y >> 3) & 3, (x >> 3) & 7];
        int word = Col32[y & 7, x & 7];
        return ((bp + page * 32 + blk) * 64 + word) * 4;
    }

    /// byte address of PSMT8 pixel (page 128x64, block 16x16).
    public static int Addr8(int bp, int bw, int x, int y)
    {
        int page = (y >> 6) * Math.Max(bw >> 1, 1) + (x >> 7);
        int blk = Block32[(y >> 4) & 3, (x >> 4) & 7];
        int lx = x & 15, ly = y & 15;
        int swap = (((ly + 2) >> 2) & 1) * 4;
        int posY = (((ly & ~3) >> 1) + (ly & 1)) & 7;
        int word = Col32[posY, (lx + swap) & 7];
        int bt = ((ly >> 1) & 1) + ((lx >> 2) & 2);
        return (bp + page * 32 + blk) * 256 + word * 4 + bt;
    }

    /// nibble address of PSMT4 pixel (page 128x128, block 32x16).
    public static int Addr4(int bp, int bw, int x, int y)
    {
        int page = (y >> 7) * Math.Max(bw >> 1, 1) + (x >> 7);
        int blk = Block4[(y >> 4) & 7, (x >> 5) & 3];
        int lx = x & 31, ly = y & 15;
        int swap = (((ly + 2) >> 2) & 1) * 4;
        int posY = (((ly & ~3) >> 1) + (ly & 1)) & 7;
        int word = Col32[posY, (lx + swap) & 7];
        int bt = (lx >> 3) & 3, hi = (ly >> 1) & 1;
        return ((bp + page * 32 + blk) * 256 + word * 4 + bt) * 2 + hi;
    }

    public void UploadCT32(int dbp, int dbw, int dx, int dy, int w, int h, byte[] src, int off)
    {
        int i = off;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++, i += 4)
            {
                int a = Addr32(dbp, dbw, dx + x, dy + y);
                if (a >= 0 && a + 4 <= M.Length && i + 4 <= src.Length) Buffer.BlockCopy(src, i, M, a, 4);
            }
    }

    public uint Read32(int bp, int bw, int x, int y) => BitConverter.ToUInt32(M, Addr32(bp, bw, x, y) & (M.Length - 1));
    public int Read8(int bp, int bw, int x, int y) => M[Addr8(bp, bw, x, y) & (M.Length - 1)];
    public int Read4(int bp, int bw, int x, int y) { int n = Addr4(bp, bw, x, y) & (M.Length * 2 - 1); int v = M[n >> 1]; return (n & 1) != 0 ? v >> 4 : v & 15; }

    /// CLUT (CT32, CSM1). 256 colours: 16x16 with the PS2 entry swap (bit 3 <-> bit 4). 16 colours: 8x2 at csa offset.
    public uint[] Clut(int cbp, int count, int csa)
    {
        var c = new uint[count];
        if (count == 256)
            for (int i = 0; i < 256; i++) { int j = (i & 0xE7) | ((i & 8) << 1) | ((i & 16) >> 1); c[j] = Read32(cbp, 1, i & 15, i >> 4); }
        else
            // 4-bit textures use a slice of a 256-colour CLUT loaded once as PSMT8 (the GS02 register at +0x20 is a
            // PSMT8 TEX0): entry csa*16+i sits where the 256-colour layout puts it (bit 3 <-> bit 4 swap).
            for (int i = 0; i < 16; i++) { int e = csa * 16 + i, k = (e & 0xE7) | ((e & 8) << 1) | ((e & 16) >> 1); c[i] = Read32(cbp, 1, k & 15, k >> 4); }
        return c;
    }
}

static class GsPackets
{
    public record Upload(int Dbp, int Dbw, int Dpsm, int Dx, int Dy, int W, int H, int DataPos, int Bytes);

    /// Walk DMA tag + 2 VIF words (DIRECT n) + GIF packets. Returns uploads; log gets a readable trace.
    public static List<Upload> Walk(byte[] b, int p, int end, StringBuilder? log)
    {
        var ups = new List<Upload>();
        ulong bitbltbuf = 0, trxpos = 0, trxreg = 0;
        while (p + 16 <= end)
        {
            ulong tag = BitConverter.ToUInt64(b, p);
            uint v0 = BitConverter.ToUInt32(b, p + 8), v1 = BitConverter.ToUInt32(b, p + 12);
            int qwc = (int)(tag & 0xFFFF), id = (int)((tag >> 28) & 7);
            log?.AppendLine($"{p:X6} DMA qwc {qwc:X} id {id} addr {tag >> 32:X}  VIF {v0:X8} {v1:X8}");
            if ((v1 >> 24) != 0x50 && (v1 >> 24) != 0x51) { log?.AppendLine("  not DIRECT -> stop"); break; }
            int n = (int)(v1 & 0xFFFF), q = p + 16, qend = q + n * 16;
            while (q + 16 <= qend)
            {
                ulong g = BitConverter.ToUInt64(b, q), regs = BitConverter.ToUInt64(b, q + 8);
                int nloop = (int)(g & 0x7FFF), flg = (int)((g >> 58) & 3), nreg = (int)((g >> 60) & 15); if (nreg == 0) nreg = 16;
                bool eop = ((g >> 15) & 1) != 0;
                q += 16;
                if (flg == 0)
                {
                    for (int i = 0; i < nloop * nreg; i++, q += 16)
                    {
                        int reg = (int)((regs >> (4 * (i % nreg))) & 15);
                        if (reg != 0xE) continue;
                        ulong data = BitConverter.ToUInt64(b, q); int ad = b[q + 8];
                        if (ad == 0x50) bitbltbuf = data; else if (ad == 0x51) trxpos = data; else if (ad == 0x52) trxreg = data;
                        log?.AppendLine($"  A+D reg {ad:X2} = {data:X16}");
                    }
                }
                else if (flg == 2)
                {
                    int dbp = (int)((bitbltbuf >> 32) & 0x3FFF), dbw = (int)((bitbltbuf >> 48) & 0x3F), dpsm = (int)((bitbltbuf >> 56) & 0x3F);
                    int dx = (int)((trxpos >> 32) & 0x7FF), dy = (int)((trxpos >> 48) & 0x7FF), w = (int)(trxreg & 0xFFF), h = (int)((trxreg >> 32) & 0xFFF);
                    ups.Add(new Upload(dbp, dbw, dpsm, dx, dy, w, h, q, nloop * 16));
                    log?.AppendLine($"  IMAGE {nloop} qw at {q:X6}: dbp {dbp:X} dbw {dbw} dpsm {dpsm:X} pos {dx},{dy} size {w}x{h}");
                    q += nloop * 16;
                }
                else { log?.AppendLine($"  GIF flg {flg} nloop {nloop} (skipped)"); q += nloop * 16; }
                if (eop && q >= qend) break;
            }
            p = qend;
        }
        log?.AppendLine($"end at {p:X6}");
        return ups;
    }
}
