using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Juiced2;

static class Bin
{
    public static int I32(byte[] b, int o) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(o, 4));
    public static ushort U16(byte[] b, int o) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o, 2));
    public static float F32(byte[] b, int o) => BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(o, 4));
    public static float F16(byte[] b, int o) => (float)BinaryPrimitives.ReadHalfLittleEndian(b.AsSpan(o, 2));
    public static string Str(byte[] b, int o, int max)
    {
        int n = 0;
        while (n < max && o + n < b.Length && b[o + n] != 0) n++;
        return Encoding.Latin1.GetString(b, o, n);
    }
}

/// <summary>One material group of a mesh, in game space (centimetres, left-handed: +X = the car's right, Y up, +Z = front).</summary>
public sealed class J2SubMesh
{
    public required string Material { get; init; }
    public required Vector3[] Positions { get; init; }
    public required Vector3[] Normals { get; init; }
    public required Vector2[] Uv0 { get; init; }
    public Vector2[]? Uv1 { get; init; }
    /// <summary>Triangle list, winding as stored.</summary>
    public required int[] Indices { get; init; }
}

/// <summary>
/// .d9m geometry: u32 indexCount, u16[] indices; u32 subMeshCount; per sub-mesh a 0x68-byte header (name[32], first index,
/// index count, isList, bounds), u32 n + D3DVERTEXELEMENT9[n], u32 stride, u32 vertexCount, vertices; then a 44-byte tail (bounds).
/// isList 0 = triangle strip. Indices are relative to the sub-mesh's own vertices.
/// </summary>
public sealed class J2Mesh
{
    public required J2SubMesh[] Subs { get; init; }
    const int Tail = 44;

    public static J2Mesh Parse(byte[] b)
    {
        int n = Bin.I32(b, 0), o = 4 + 2 * n;
        if (n <= 0 || o + 4 > b.Length) throw new InvalidDataException("not a .d9m mesh (index count)");
        int count = Bin.I32(b, o); o += 4;
        if (count is <= 0 or >= 256) throw new InvalidDataException("not a .d9m mesh (sub-mesh count)");
        var subs = new J2SubMesh[count];
        for (int s = 0; s < count; s++)
        {
            int h = o; o += 0x68;
            int decl = Bin.I32(b, o); o += 4;
            int d = o; o += 8 * decl;
            int stride = Bin.I32(b, o), vc = Bin.I32(b, o + 4); o += 8;
            int v = o; o += stride * vc;
            if (o > b.Length) throw new InvalidDataException("mesh vertices past the end of the file");
            int Find(int usage, int index)
            {
                for (int i = 0; i < decl; i++) if (b[d + 8 * i + 4] != 17 && b[d + 8 * i + 6] == usage && b[d + 8 * i + 7] == index) return d + 8 * i;
                return -1;
            }
            Vector4 Get(int e, int i)
            {
                int p = v + i * stride + Bin.U16(b, e + 2);
                return b[e + 4] switch
                {
                    1 => new(Bin.F32(b, p), Bin.F32(b, p + 4), 0, 0),
                    2 => new(Bin.F32(b, p), Bin.F32(b, p + 4), Bin.F32(b, p + 8), 0),
                    15 => new(Bin.F16(b, p), Bin.F16(b, p + 2), 0, 0),
                    16 => new(Bin.F16(b, p), Bin.F16(b, p + 2), Bin.F16(b, p + 4), Bin.F16(b, p + 6)),
                    var t => throw new InvalidDataException($"vertex element type {t}"),
                };
            }
            int ep = Find(0, 0), en = Find(3, 0), e0 = Find(5, 0), e1 = Find(5, 1);
            if (ep < 0) throw new InvalidDataException("mesh without positions");
            var pos = new Vector3[vc]; var nrm = new Vector3[vc]; var uv0 = new Vector2[vc]; var uv1 = e1 < 0 ? null : new Vector2[vc];
            for (int i = 0; i < vc; i++)
            {
                var p = Get(ep, i); pos[i] = new(p.X, p.Y, p.Z);
                if (en >= 0) { var q = Get(en, i); nrm[i] = new(q.X, q.Y, q.Z); }
                if (e0 >= 0) { var t = Get(e0, i); uv0[i] = new(t.X, t.Y); }
                if (uv1 != null) { var t = Get(e1, i); uv1[i] = new(t.X, t.Y); }
            }
            int first = Bin.I32(b, h + 0x20), ic = Bin.I32(b, h + 0x24); bool list = Bin.I32(b, h + 0x28) != 0;
            if (first < 0 || ic < 0 || first + ic > n) throw new InvalidDataException("sub-mesh indices out of range");
            var tris = new List<int>(list ? ic : ic * 3);
            for (int i = 0; i + 2 < ic; i += list ? 3 : 1)
            {
                int x = Bin.U16(b, 4 + 2 * (first + i)), y = Bin.U16(b, 6 + 2 * (first + i)), z = Bin.U16(b, 8 + 2 * (first + i));
                if (x == y || y == z || x == z) continue;
                if (x >= vc || y >= vc || z >= vc) throw new InvalidDataException("vertex index out of range");
                if (!list && (i & 1) == 1) (y, z) = (z, y);
                tris.Add(x); tris.Add(y); tris.Add(z);
            }
            subs[s] = new J2SubMesh { Material = Bin.Str(b, h, 32), Positions = pos, Normals = nrm, Uv0 = uv0, Uv1 = uv1, Indices = tris.ToArray() };
        }
        if (o + Tail != b.Length) throw new InvalidDataException($"mesh: {b.Length - o} bytes after the last sub-mesh, {Tail} expected");
        return new J2Mesh { Subs = subs };
    }
}

/// <summary>.boh hierarchy node: name[32], 4x4 matrix (translation in the 4th column), u32 sort flags, mesh name[32] ("NONE"),
/// u32 extra size + bytes, u32 child count, children.</summary>
public sealed class J2Node
{
    public required string Name { get; init; }
    public required string? Mesh { get; init; }
    /// <summary>Local transform for System.Numerics row vectors.</summary>
    public required Matrix4x4 Local { get; init; }
    public List<J2Node> Children { get; } = new();

    public static J2Node Parse(byte[] b)
    {
        int o = 0;
        var r = Read(b, ref o, 0);
        if (o != b.Length) throw new InvalidDataException($"hierarchy: {b.Length - o} bytes left over");
        return r;
    }

    static J2Node Read(byte[] b, ref int o, int depth)
    {
        if (depth > 64) throw new InvalidDataException("hierarchy too deep");
        var m = new float[16];
        for (int i = 0; i < 16; i++) m[i] = Bin.F32(b, o + 0x20 + 4 * i);
        string mesh = Bin.Str(b, o + 0x64, 32);
        var n = new J2Node
        {
            Name = Bin.Str(b, o, 32), Mesh = mesh is "NONE" or "" ? null : mesh,
            Local = new Matrix4x4(m[0], m[4], m[8], m[12], m[1], m[5], m[9], m[13], m[2], m[6], m[10], m[14], m[3], m[7], m[11], m[15]),
        };
        int extra = Bin.I32(b, o + 0x84); o += 0x88 + extra;
        int count = Bin.I32(b, o); o += 4;
        for (int i = 0; i < count; i++) n.Children.Add(Read(b, ref o, depth + 1));
        return n;
    }
}

/// <summary>.pmd material description: text, one "{type} name = value" per line.</summary>
public sealed class J2Material
{
    readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
    public string Effect => Get("effect") ?? "";
    public string? Get(string name) => values.GetValueOrDefault(name);
    public float Float(string name, float or) => float.TryParse(Get(name), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : or;
    public Vector3? Color(string name)
    {
        var p = Get(name)?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p == null || p.Length < 3) return null;
        var v = new float[3];
        for (int i = 0; i < 3; i++) if (!float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return null;
        return new(v[0], v[1], v[2]);
    }

    public static J2Material Parse(byte[] b)
    {
        var m = new J2Material();
        foreach (var raw in Encoding.Latin1.GetString(b).Split('\n'))
        {
            string l = raw.Trim('\r', ' ', '\t', '\0');
            int q = l.IndexOf('='); if (q < 0) continue;
            string key = l[..q].Trim(), val = l[(q + 1)..].Trim().TrimEnd(')');   // "plastic)": a typo in the game data
            int c = key.IndexOf('}'); if (c >= 0) key = c + 1 < key.Length ? key[(c + 1)..].Trim() : key.Trim('{', '}');
            m.values[key] = val;
        }
        return m;
    }
}

/// <summary>.ddt texture: 0x44-byte header (FourCC, width, height, mip count...) + DXT1/3/5 or ATI2 (BC5 normal map) mip chain.</summary>
public sealed class J2Texture
{
    public required string Format { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required byte[] Data { get; init; }

    public static J2Texture Parse(byte[] b)
    {
        string f = Encoding.ASCII.GetString(b, 0, 4);
        int w = Bin.I32(b, 4), h = Bin.I32(b, 8);
        if (f is not ("DXT1" or "DXT3" or "DXT5" or "ATI2") || w is <= 0 or > 8192 || h is <= 0 or > 8192) throw new InvalidDataException($"texture {f} {w}x{h}");
        return new J2Texture { Format = f, Width = w, Height = h, Data = b };
    }

    /// <summary>Rim and exhaust sheets (DXT3 under the "wheel" effect) are not colours: one high-precision grey is split over the
    /// channels (R = the value, G and B = its finer bits) and the game puts it together at load time. R alone is the grey.</summary>
    public byte[] DecodePackedGrey()
    {
        var px = Decode();
        for (int i = 0; i < px.Length; i += 4) { px[i + 1] = px[i + 2] = px[i]; px[i + 3] = 255; }
        return px;
    }

    /// <summary>RGBA8 of the largest mip, top row first.</summary>
    public byte[] Decode()
    {
        var px = new byte[Width * Height * 4];
        if (Format == "ATI2") { Dxt.DecodeNormal(Data.AsSpan(0x44), Width, Height, px); return px; }
        Dxt.Decode(Format switch { "DXT1" => 0x86, "DXT3" => 0x87, _ => 0x88 }, Data.AsSpan(0x44), Width, Height, px);
        return px;
    }
}

/// <summary>Compiled script (scripts.jfs .txt files): 02020202, u32 type offset, u32 value offset, string pool, type
/// characters (s i f, \n ends a line), one 32-bit value per type; strings are file offsets.</summary>
public static class J2Script
{
    public static List<object[]> Parse(byte[] b)
    {
        if (b.Length < 12 || b[0] != 2 || b[1] != 2) throw new InvalidDataException("not a compiled script");
        int t = Bin.I32(b, 4), end = Bin.I32(b, 8), v = end;
        var lines = new List<object[]>(); var cur = new List<object>();
        for (; t < end; t++)
            switch ((char)b[t])
            {
                case '\n': if (cur.Count > 0) { lines.Add(cur.ToArray()); cur.Clear(); } break;
                case 's': cur.Add(Bin.Str(b, Bin.I32(b, v), 4096)); v += 4; break;
                case 'f': cur.Add(Bin.F32(b, v)); v += 4; break;
                case 'i': cur.Add(Bin.I32(b, v)); v += 4; break;
            }
        if (cur.Count > 0) lines.Add(cur.ToArray());
        return lines;
    }
}
