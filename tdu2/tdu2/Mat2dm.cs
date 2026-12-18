using System.Text;

namespace Tdu2;

internal sealed class TexSlot
{
    public string Slot = "";        // DETAIL, DETAIL2, GLOSS, REFLECTION, NORMAL, TEXLIGHT ...
    public ulong TexKey;            // raw name8 of the .2db (0 = none)
    public string TexName = "";
    public uint Flags;
}

internal sealed class Material
{
    public string Name = "", Label = "";
    public ulong Key;               // raw name8 from the .2dm HASH (what MBNK stores)
    public int Offset;
    public float[] Colors = new float[16];   // 4 RGBA vectors at +0xC0 (meaning still open)
    public readonly List<TexSlot> Slots = new();
    /// <summary>Shader parameters: RAMPCLR1 (main colour), RAMPCLR2, RAMPPOW, SPECPARM (power, intensity), ENVCOEFF, MATPARAM ...</summary>
    public readonly Dictionary<string, System.Numerics.Vector4> Params = new();
    public System.Numerics.Vector4? Param(string name) => Params.TryGetValue(name, out var v) ? v : null;
    /// <summary>Base colour: RAMPCLR1 when the shader has it, else the first colour vector.</summary>
    public System.Numerics.Vector3 BaseColor => Param("RAMPCLR1") is { } r && r.X + r.Y + r.Z > 0 ? new(r.X, r.Y, r.Z) : new(Colors[0], Colors[1], Colors[2]);
    public TexSlot? Diffuse => Slots.FirstOrDefault(s => s.Slot == "DETAIL" && s.TexKey != 0) ?? Slots.FirstOrDefault(s => s.TexKey != 0 && s.Slot.StartsWith("DETAIL")) ?? Slots.FirstOrDefault(s => V1 && s.TexKey != 0 && s.Slot == "COLOR");
    public bool V1;                 // Test Drive Unlimited 1
    /// <summary>TDU1 render state: D3D blend factors (2 1 = opaque, 5 6 = alpha, 5 2 / 5 5 = added light, 9 1 = multiplied shadow) and the
    /// alpha test reference (0 = no test).</summary>
    public int BlendSrc, BlendDst, AlphaRef;
}

/// <summary>
/// .2dm (Xbox 360): MATA { HASH (name8 key, u32 MAT. offset), MAT. }. MAT. payload: +0x10 name (ASCII 16),
/// +0x20 label (ASCII 16), +0xC0 4 x RGBA floats, +0x10C u8 slot count, slots at +0x110 every 0x20:
/// slot name8, texture name8 (= .2db header name, raw), 8 bytes, u32 flags.
/// </summary>
internal sealed class Mat2dm
{
    public readonly List<Material> Materials = new();
    public readonly Dictionary<ulong, Material> ByKey = new();

    public static Mat2dm Load(byte[] d)
    {
        var m = new Mat2dm();
        var rf = RealFile.Load(d);
        var mata = rf.Chunks.FirstOrDefault(c => c.Tag == "MATA") ?? throw new InvalidDataException("no MATA");
        var keys = new Dictionary<int, ulong>();
        if (mata.Find("HASH") is { } h)
            for (int p = h.Offset + 16; p + 16 <= h.Offset + h.Size; p += 16) keys[(int)Xmbf.U32(d, p + 8)] = Xmbf.U64(d, p);
        foreach (var c in mata.All("MAT."))
        {
            int o = c.Offset;
            if (c.Size < 0x10C + 4) { m.AddV1(d, o, keys.GetValueOrDefault(o)); continue; }
            var mat = new Material { Offset = o, Name = Ascii(d, o + 0x10, 16), Label = Ascii(d, o + 0x20, 16) };
            for (int i = 0; i < 16; i++) mat.Colors[i] = BitConverter.Int32BitsToSingle((int)Xmbf.U32(d, o + 0xC0 + i * 4));
            int n = d[o + 0x10C];
            for (int i = 0; i < n && o + 0x110 + i * 0x20 + 0x20 <= o + c.Size; i++)
            {
                int p = o + 0x110 + i * 0x20;
                var s = new TexSlot { Slot = RealFile.Name8(d, p), TexKey = Xmbf.U64(d, p + 8), TexName = RealFile.Name8(d, p + 8), Flags = Xmbf.U32(d, p + 0x18) };
                mat.Slots.Add(s);
            }
            ReadParams(d, o, c.Size, mat);
            if (keys.TryGetValue(o, out var k)) { mat.Key = k; m.ByKey[k] = mat; }
            m.Materials.Add(mat);
        }
        return m;
    }

    /// <summary>
    /// TDU1: the MAT. record is short (4 colours at +0xA0, the third = diffuse) and points to its PAR. (+0xE0), which points to its
    /// LAY. (+0x54) with the texture slots: count at +0x1C, slots at +0x20 as in TDU2. No label: the name is the HASH key.
    /// </summary>
    void AddV1(byte[] d, int o, ulong key)
    {
        string name = Names.Text(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(key));
        var mat = new Material { Offset = o, Key = key, Name = name, Label = name, V1 = true };
        if (o + 0xE4 <= d.Length)
        {
            foreach (var (to, from) in new[] { (0, 0xC0), (4, 0xA0), (8, 0xB0), (12, 0xD0) }) for (int i = 0; i < 4; i++) mat.Colors[to + i] = F(d, o + from + i * 4);
            mat.BlendSrc = d[o + 0x28]; mat.BlendDst = d[o + 0x29]; mat.AlphaRef = d[o + 0x25] == 0 ? d[o + 0x27] : 0;
            int par = (int)Xmbf.U32(d, o + 0xE0), lay = par > 0 && par + 0x58 <= d.Length && RealFile.Tag4(d, par) == "PAR." ? (int)Xmbf.U32(d, par + 0x54) : 0;
            if (lay > 0 && lay + 0x20 <= d.Length && RealFile.Tag4(d, lay) == "LAY.")
                for (int i = 0, p = lay + 0x20; i < d[lay + 0x1C] && p + 0x20 <= d.Length; i++, p += 0x20)
                    mat.Slots.Add(new TexSlot { Slot = RealFile.Name8(d, p), TexKey = Xmbf.U64(d, p + 8), TexName = RealFile.Name8(d, p + 8) });
        }
        Materials.Add(mat);
        if (key != 0) ByKey[key] = mat;
    }

    /// <summary>
    /// Parameter table after the slots (found from +0x340): 16-byte entries { name8, 0x0002000x, 0x00100000 }, then one
    /// 16-byte value (4 floats) per entry in the same order.
    /// </summary>
    static void ReadParams(byte[] d, int o, int size, Material mat)
    {
        static bool IsEntry(byte[] d, int p) => (Xmbf.U32(d, p + 8) & 0xFFFFFFFE) == 0x00020000 && Xmbf.U32(d, p + 12) == 0x00100000;
        int p0 = o + 0x340;
        while (p0 + 16 <= o + size && !IsEntry(d, p0)) p0 += 16;
        var names = new List<string>();
        int p = p0;
        while (p + 16 <= o + size && IsEntry(d, p)) { names.Add(RealFile.Name8(d, p)); p += 16; }
        for (int i = 0; i < names.Count && p + i * 16 + 16 <= o + size; i++)
        {
            int q = p + i * 16;
            mat.Params.TryAdd(names[i], new System.Numerics.Vector4(F(d, q), F(d, q + 4), F(d, q + 8), F(d, q + 12)));
        }
    }

    static float F(byte[] d, int p) => BitConverter.Int32BitsToSingle((int)Xmbf.U32(d, p));

    static string Ascii(byte[] d, int p, int n)
    {
        int e = p; while (e < p + n && d[e] != 0) e++;
        return Encoding.ASCII.GetString(d, p, e - p);
    }
}
