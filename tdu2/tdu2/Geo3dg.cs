namespace Tdu2;

internal sealed class Prim
{
    public int VbOffset, IbOffset, Material, VertexCount, IndexCount, IbType;
    public uint[] Words = new uint[16];
    public float[] Pos = [];          // xyz per vertex
    public uint[] Normal = [];        // packed, raw
    public uint[] Color = [];         // ARGB raw
    public float[][] Uv = [];         // [set][2*v]
    public List<(int A, int B, int C)> Tris = new();
    public string Decl = "";
    /// <summary>Position-only box (shadow / collision volume helpers).</summary>
    public bool IsHelper => Decl.StartsWith("0101 0009") || Decl == "v1 1x00" || Sprite;
    public System.Numerics.Vector3[]? NormalF;   // TDU1: normals are not packed
    public System.Numerics.Vector3 NormalAt(int v) => NormalF != null ? NormalF[v] : v < Normal.Length ? Normals.Decode(Normal[v]) : System.Numerics.Vector3.UnitY;
    /// <summary>Billboard sprite (layout 0x4008): all corners at the centre, offsets in the 0x0B slot. Treated as a helper.</summary>
    public bool Sprite;
    /// <summary>Bone indices + weights present (convertible roofs): positions are the rest pose = roof closed.</summary>
    public bool Skinned;
    /// <summary>Test Drive Unlimited 1 layout.</summary>
    public bool V1;
}

internal sealed class Geom
{
    public string Name = "";
    public int Offset;
    public readonly List<Prim> Prims = new();
}

/// <summary>
/// .3dg (Xbox 360): GEOA { HASH (name8, u32 GEOM offset, u32 0), GEOM { PRIM x n } }, VBA. { DXVB }, IBA. { DXIB }.
/// PRIM payload words: [0] DXIB offset, [1] DXVB offset, [4] material &lt;&lt; 16 | 0x400, [7] vertex count, [10] index count.
/// DXVB: +0x10 vertex count, +0x14 declaration = 8 (count, type) byte pairs in fixed slots
/// (01 position, 09 normal, 02 colour, -, 0E uv, 16 tangent, 09 binormal, 11 -), data at +0x30:
/// stream 0 = position half4 (8 bytes), stream 1 = normal u32, colour u32, uv half2 x k, tangent u32, binormal u32.
/// DXIB: +0x10 index count, +0x14 type (1 = strip, FFFF restart), u16 indices at +0x20.
/// </summary>
internal sealed class Geo3dg
{
    public RealFile File = null!;
    public readonly List<Geom> Geoms = new();
    public readonly List<string> Warnings = new();

    public static Geo3dg Load(byte[] data)
    {
        var g = new Geo3dg { File = RealFile.Load(data) };
        var d = data;
        var geoa = g.File.Chunks.FirstOrDefault(c => c.Tag == "GEOA") ?? throw new InvalidDataException("no GEOA");
        var hash = geoa.Find("HASH");
        var names = new Dictionary<int, string>();
        if (hash != null)
            for (int p = hash.Offset + 16; p + 16 <= hash.Offset + hash.Size; p += 16)
                names[(int)Xmbf.U32(d, p + 8)] = RealFile.Name8(d, p);
        foreach (var gc in geoa.All("GEOM"))
        {
            var geom = new Geom { Offset = gc.Offset, Name = names.TryGetValue(gc.Offset, out var nm) ? nm : $"geom_{gc.Offset:X}" };
            foreach (var pc in gc.All("PRIM"))
            {
                var pr = new Prim();
                for (int i = 0; i < 16; i++) pr.Words[i] = Xmbf.U32(d, pc.Offset + 16 + i * 4);
                pr.IbOffset = (int)pr.Words[0]; pr.VbOffset = (int)pr.Words[1];
                pr.Material = (int)(pr.Words[4] >> 16); pr.VertexCount = (int)pr.Words[7]; pr.IndexCount = (int)pr.Words[10];
                try
                {
                    if (pr.Words[0] == 0 && pr.Words[1] == 4) g.ReadV1(pr, pc.Offset); else g.ReadVb(pr);
                    g.ReadIb(pr);
                }
                catch (Exception ex) { g.Warnings.Add($"{geom.Name} prim @{pc.Offset:X}: {ex.Message}"); }
                geom.Prims.Add(pr);
            }
            g.Geoms.Add(geom);
        }
        return g;
    }

    static float Half(byte[] d, int p) => (float)BitConverter.UInt16BitsToHalf(Xmbf.U16(d, p));

    void ReadVb(Prim pr)
    {
        var d = File.D; int o = pr.VbOffset;
        if (RealFile.Tag4(d, o) != "DXVB") throw new InvalidDataException("VB tag");
        int size = (int)Xmbf.U32(d, o + 8), n = (int)Xmbf.U32(d, o + 16);
        if (n != pr.VertexCount) Warnings.Add($"VB @{o:X} count {n} != prim {pr.VertexCount}");
        // declaration: 12 (count, type) pairs at +0x14 in fixed slots: 0 position (01), 1 normal (09), 2 colour (02), 3 -,
        // 4 uv x k (0E), 5 tangent (16), 6 binormal (09), 7 bone indices (11, 4 bytes), 8 bone weights (14, 3 floats), 9..11 -
        var c = new int[12];
        for (int i = 0; i < 12; i++) c[i] = d[o + 20 + i * 2];
        pr.Decl = string.Join(" ", Enumerable.Range(0, 9).Select(i => $"{d[o + 20 + i * 2]:X2}{d[o + 21 + i * 2]:X2}"));
        int nNormal = c[1], nColor = c[2], nUv = c[4], nTan = c[5], nBin = c[6], nIdx = c[7], nWt = c[8];
        if (c[3] != 0 || c[9] != 0 || c[10] != 0 || c[11] != 0) Warnings.Add($"VB @{o:X} unknown slots {pr.Decl}");
        // +0x2C layout = what stream 0 holds besides the position (half4, w = 1):
        // 0x4001 nothing, 0x4002 bones (indices + weights), 0x4010 uv sets, 0x4020 uv sets + bones.
        // Stream 1 (after n * stride0) = normal, colour, [uv sets], tangent, binormal, [bones].
        int layout = Xmbf.U16(d, o + 0x2C);
        // 0x4008 = billboard sprites (police light bars): normal slot type 0x0B = half4 corner offset, in stream 0 with the uvs
        bool sprite = layout == 0x4008 && d[o + 20 + 3] == 0x0B;
        pr.Sprite = sprite;
        bool uvIn0 = layout is 0x4010 or 0x4020 || sprite, skinIn0 = layout is 0x4002 or 0x4020;
        int wtType = d[o + 20 + 8 * 2 + 1];   // 0x12 / 0x13 / 0x14 = 1 / 2 / 3 float weights
        int skin = 4 * nIdx + (nWt > 0 ? 4 * Math.Clamp(wtType - 0x11, 1, 4) * nWt : 0);
        int stride0 = 8 + (sprite ? 8 * nNormal : 0) + (uvIn0 ? 4 * nUv : 0) + (skinIn0 ? skin : 0);
        int stride1 = 4 * ((sprite ? 0 : nNormal) + nColor + (uvIn0 ? 0 : nUv) + nTan + nBin) + (skinIn0 ? 0 : skin);
        if (layout is not (0x4001 or 0x4002 or 0x4010 or 0x4020) && !sprite && n > 0)
        {
            // rare (0x4008: one police light quad): stride 0 = what is left of the buffer, checked by w = 1.0
            int max = ((size - 0x30) / n - stride1) & ~3, s = max;
            while (s > 8 && !Enumerable.Range(0, n).All(v => Xmbf.U16(d, o + 0x30 + v * s + 6) == 0x3C00)) s -= 4;
            stride0 = Math.Max(8, s);
            Warnings.Add($"VB @{o:X} layout {layout:X4}: stride 0 guessed {stride0}");
        }
        int p0 = o + 0x30, p1 = p0 + n * stride0;
        if (p1 + n * stride1 > o + size) throw new InvalidDataException($"VB overflow decl {pr.Decl} layout {layout:X4}");
        pr.Pos = new float[n * 3];
        for (int v = 0; v < n; v++) { int a = p0 + v * stride0; pr.Pos[v * 3] = Half(d, a); pr.Pos[v * 3 + 1] = Half(d, a + 2); pr.Pos[v * 3 + 2] = Half(d, a + 4); }
        if (n > 0 && Enumerable.Range(0, n).Any(v => Xmbf.U16(d, p0 + v * stride0 + 6) != 0x3C00)) Warnings.Add($"VB @{o:X} layout {layout:X4}: position w is not 1");
        pr.Normal = new uint[n]; pr.Color = new uint[n]; pr.Uv = new float[nUv][];
        pr.Skinned = nIdx > 0;
        for (int k = 0; k < nUv; k++) pr.Uv[k] = new float[n * 2];
        for (int v = 0; v < n; v++)
        {
            int q = p1 + v * stride1;
            if (nNormal > 0 && !sprite) { pr.Normal[v] = Xmbf.U32(d, q); q += 4; }
            if (nColor > 0) { pr.Color[v] = Xmbf.U32(d, q); q += 4; }
            int u = uvIn0 ? p0 + v * stride0 + 8 + (sprite ? 8 * nNormal : 0) : q;
            for (int k = 0; k < nUv; k++) { pr.Uv[k][v * 2] = Half(d, u); pr.Uv[k][v * 2 + 1] = Half(d, u + 2); u += 4; }
        }
    }

    /// <summary>First byte of a TDU1 buffer's data: after the 0x50 byte header, on a multiple of 32 in the file.</summary>
    static int DataV1(int chunk) => (chunk + 0x50 + 31) & ~31;

    /// <summary>
    /// TDU1 (.3DG version 3.3): the PRIM holds everything and the buffers only data. Payload words: [2] DXIB, [3] DXVB, [6] material
    /// index, [9] vertex count, [11] index count; +0x30 of the payload: 12 slots of { u8 count, u8 type, u16 0 } as in TDU2; the
    /// streams follow each other in slot order, each one whole (not interleaved). Types: 00 float3, 0B half4, 02 colour, 0E half2.
    /// </summary>
    void ReadV1(Prim pr, int chunk)
    {
        var d = File.D;
        pr.V1 = true; pr.IbOffset = (int)pr.Words[2]; pr.VbOffset = (int)pr.Words[3]; pr.Material = (int)pr.Words[6];
        int n = pr.VertexCount = (int)pr.Words[9]; pr.IndexCount = (int)pr.Words[11];
        if (RealFile.Tag4(d, pr.VbOffset) != "DXVB") throw new InvalidDataException("VB tag");
        var slots = Enumerable.Range(0, 12).Select(i => (Count: (int)d[chunk + 0x40 + i * 4], Type: (int)d[chunk + 0x41 + i * 4])).Where(x => x.Count > 0).ToList();
        pr.Decl = "v1 " + string.Join(" ", slots.Select(x => $"{x.Count}x{x.Type:X2}"));
        int p = DataV1(pr.VbOffset), end = pr.VbOffset + (int)Xmbf.U32(d, pr.VbOffset + 8);
        var uv = new List<float[]>();
        foreach (var (count, type) in slots)
        {
            int size = type switch { 0x00 => 12, 0x0B => 8, 0x02 or 0x0E or 0x16 or 0x09 or 0x11 => 4, _ => 0 };
            if (size == 0) { pr.Sprite = true; break; }   // 0C: corner offsets of a few billboard lights
            for (int k = 0; k < count; k++, p += size * n)
            {
                if (p + size * n > end) throw new InvalidDataException($"VB overflow decl {pr.Decl}");
                float F(int at) => BitConverter.Int32BitsToSingle((int)Xmbf.U32(d, at));
                if (type == 0x00 && pr.Pos.Length == 0) { pr.Pos = new float[n * 3]; for (int i = 0; i < n * 3; i++) pr.Pos[i] = F(p + i * 4); }
                else if (type == 0x0B && pr.NormalF == null) { pr.NormalF = new System.Numerics.Vector3[n]; for (int i = 0; i < n; i++) pr.NormalF[i] = new(Half(d, p + i * 8), Half(d, p + i * 8 + 2), Half(d, p + i * 8 + 4)); }
                else if (type == 0x02) { pr.Color = new uint[n]; for (int i = 0; i < n; i++) pr.Color[i] = Xmbf.U32(d, p + i * 4); }
                else if (type == 0x0E) { var t = new float[n * 2]; for (int i = 0; i < n * 2; i++) t[i] = Half(d, p + i * 2); uv.Add(t); }
            }
        }
        pr.Uv = uv.ToArray();
    }

    void ReadIb(Prim pr)
    {
        var d = File.D; int o = pr.IbOffset;
        if (RealFile.Tag4(d, o) != "DXIB") throw new InvalidDataException("IB tag");
        int n = pr.V1 ? pr.IndexCount : (int)Xmbf.U32(d, o + 16); pr.IbType = pr.V1 ? 0x01000000 : (int)Xmbf.U32(d, o + 20);
        int data = pr.V1 ? DataV1(o) : o + 0x20;
        if (data + n * 2 > o + Xmbf.U32(d, o + 8)) throw new InvalidDataException("IB overflow");
        var idx = new int[n];
        for (int i = 0; i < n; i++) idx[i] = Xmbf.U16(d, data + i * 2);
        int nv = pr.Pos.Length / 3;
        if (pr.IbType == 0x01000000)
        {
            int start = 0;
            for (int i = 0; i <= n; i++)
            {
                if (i < n && idx[i] != 0xFFFF) continue;
                for (int k = start; k + 2 < i; k++)
                {
                    int a = idx[k], b = idx[k + 1], cc = idx[k + 2];
                    if (a == b || b == cc || a == cc) continue;
                    if (((k - start) & 1) == 0) pr.Tris.Add((a, b, cc)); else pr.Tris.Add((b, a, cc));
                }
                start = i + 1;
            }
        }
        else
        {
            Warnings.Add($"IB @{o:X} type {pr.IbType:X8} read as list");
            for (int i = 0; i + 2 < n; i += 3) pr.Tris.Add((idx[i], idx[i + 1], idx[i + 2]));
        }
        foreach (var t in pr.Tris)
            if (t.A >= nv || t.B >= nv || t.C >= nv) { Warnings.Add($"IB @{o:X} index past {nv}"); break; }
    }
}

internal static class GeoStudy
{
    public static void Prims(Geo3dg g, TextWriter w)
    {
        var d = g.File.D;
        foreach (var geom in g.Geoms)
            foreach (var p in geom.Prims)
            {
                int n = p.Pos.Length / 3; if (n == 0) continue;
                float mn(int a) => Enumerable.Range(0, n).Min(i => p.Pos[i * 3 + a]);
                float mx(int a) => Enumerable.Range(0, n).Max(i => p.Pos[i * 3 + a]);
                var ws = Enumerable.Range(0, n).Select(i => Xmbf.U16(d, p.VbOffset + 0x30 + i * 8 + 6)).Distinct().Take(4);
                w.WriteLine($"{geom.Name,-9} m{p.Material,-2} n{n,5} x {mn(0),6:F2}..{mx(0),5:F2} y {mn(1),6:F2}..{mx(1),5:F2} z {mn(2),6:F2}..{mx(2),5:F2} w[{string.Join(",", ws.Select(x => x.ToString("X4")))}] vb2C {Xmbf.U32(d, p.VbOffset + 0x2C):X8} pw {string.Join(" ", p.Words.Skip(2).Select(x => x.ToString("X")))}");
            }
    }
}
