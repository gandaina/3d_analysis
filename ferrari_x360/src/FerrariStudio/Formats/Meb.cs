using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace FerrariStudio;

internal sealed record MebPrimitive(string Material, int[] Indices);

/// <summary>
/// Xbox 360 .meb mesh (big endian): name, vertex count, property list (type, usage, channel), one planar array per
/// property, then primitives (material path, triangle list of u16). Strict: every range and the file end are checked.
/// Layout after the earlier Python reader and the Blender "meb_import" reference (MIT).
/// </summary>
internal sealed class MebMesh
{
    public string Name { get; }
    public Vector3[] Positions { get; }
    public Vector3[]? Normals { get; }
    public Vector2[]? Uv { get; }
    public List<MebPrimitive> Primitives { get; } = [];
    public bool Skinned { get; }

    // bytes per vertex of each property type
    private static readonly Dictionary<uint, int> Sizes = new() { [0] = 4, [1] = 8, [2] = 12, [3] = 16, [4] = 4, [5] = 4, [14] = 4, [16] = 4, [17] = 8, [18] = 8 };

    public MebMesh(byte[] b)
    {
        int o = 8;
        string Str() { int end = Array.IndexOf(b, (byte)0, o); if (end < 0) throw new InvalidDataException("Stringa MEB senza terminatore."); string s = Encoding.UTF8.GetString(b, o, end - o); o = (end + 4) & ~3; return s; }
        uint U() { uint v = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(o)); o += 4; return v; }
        float F() { float v = BinaryPrimitives.ReadSingleBigEndian(b.AsSpan(o)); o += 4; return v; }
        float H() { float v = (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(o))); o += 2; return v; }

        Name = Str();
        uint nv = U(), np = U(), nt = U();
        o += 40;
        if (nv is 0 or >= 1_000_000 || np is 0 or >= 32 || nt > 10000) throw new InvalidDataException("Conteggi MEB non validi.");
        Skinned = b[4] == 1;
        if (Skinned) { uint bones = U(), chars = U(); o += (int)chars + (int)bones * 48; }

        // Xbox layout: each property header (type, usage, channel) is followed directly by its planar data
        // (the PC files list all headers first).
        Vector3[]? pos = null;
        for (int pi = 0; pi < np; pi++)
        {
            uint type = U(), usage = U(), channel = U();
            if (!Sizes.TryGetValue(type, out int size)) throw new InvalidDataException($"Formato vertice MEB {type} non supportato.");
            if (type == 2 && usage == 0) { pos = new Vector3[nv]; for (int i = 0; i < nv; i++) pos[i] = new(F(), F(), F()); }
            else if (type == 2 && usage == 2) { Normals = new Vector3[nv]; for (int i = 0; i < nv; i++) Normals[i] = new(F(), F(), F()); }
            else if (usage == 3 && channel == 0 && type is 1 or 16 or 17 && Uv == null)
            {
                Uv = new Vector2[nv];
                for (int i = 0; i < nv; i++)
                {
                    if (type == 1) Uv[i] = new(F(), F());
                    else if (type == 16) Uv[i] = new(H(), H());
                    else { Uv[i] = new(H(), H()); o += 4; }
                }
            }
            else o += (int)nv * size;
        }
        Positions = pos ?? throw new InvalidDataException("MEB senza posizioni.");

        for (int t = 0; t < nt; t++)
        {
            string material = Str();
            U(); uint count = U();
            if (count > 1_000_000) throw new InvalidDataException("Numero triangoli MEB non valido.");
            if (Skinned) { uint shorts = U(); o += (int)shorts * 2; o = (o + 3) & ~3; }
            var idx = new int[count * 3];
            for (int i = 0; i < idx.Length; i++)
            {
                idx[i] = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(o)); o += 2;
                if (idx[i] >= nv) throw new InvalidDataException("Indice MEB fuori dal buffer vertici.");
            }
            o = (o + 3) & ~3; o += 44;
            Primitives.Add(new MebPrimitive(material, idx));
        }
        if (o != b.Length) throw new InvalidDataException($"MEB: {b.Length - o} byte finali non letti.");
        if (Positions.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))) throw new InvalidDataException("Posizioni MEB non valide.");
    }
}
