using System.Numerics;

namespace Tdu2;

/// <summary>Packed vertex normal decoders (candidates while the format is studied; Pick = the one in use).</summary>
internal static class Normals
{
    static float S10(uint v) { int x = (int)(v & 0x3FF); if (x >= 512) x -= 1024; return Math.Max(-1f, x / 511f); }
    static float U8(uint v) => (v & 0xFF) / 127.5f - 1f;
    static float S8(uint v) { int x = (int)(v & 0xFF); if (x >= 128) x -= 256; return Math.Max(-1f, x / 127f); }

    public static readonly (string Name, Func<uint, Vector3> Fn)[] Candidates =
    {
        ("dec3n x low", u => new Vector3(S10(u), S10(u >> 10), S10(u >> 20))),
        ("dec3n x high", u => new Vector3(S10(u >> 20), S10(u >> 10), S10(u))),
        ("ubyte4n xyz=b0b1b2 (b0 = high)", u => new Vector3(U8(u >> 24), U8(u >> 16), U8(u >> 8))),
        ("ubyte4n xyz=b1b2b3", u => new Vector3(U8(u >> 16), U8(u >> 8), U8(u))),
        ("ubyte4n zyx=b1b2b3", u => new Vector3(U8(u), U8(u >> 8), U8(u >> 16))),
        ("byte4n xyz=b0b1b2", u => new Vector3(S8(u >> 24), S8(u >> 16), S8(u >> 8))),
        ("byte4n xyz=b1b2b3", u => new Vector3(S8(u >> 16), S8(u >> 8), S8(u))),
        ("byte4n zyx=b0b1b2", u => new Vector3(S8(u >> 8), S8(u >> 16), S8(u >> 24))),
        ("ubyte4n zyx=b0b1b2", u => new Vector3(U8(u >> 8), U8(u >> 16), U8(u >> 24))),
    };

    public static int Pick = 0;   // DEC3N, x in the low bits: checked on the RS6 (length 0.999, dot with face normals 0.965)
    public static Vector3 Decode(uint u) => Candidates[Pick].Fn(u);

    /// <summary>Mean |decoded| length and mean dot with the area-weighted face normal at each vertex.</summary>
    public static void Test(Geo3dg g, TextWriter w)
    {
        foreach (var (name, fn) in Candidates)
        {
            double len = 0, dot = 0; int n = 0;
            foreach (var p in g.Geoms.SelectMany(x => x.Prims).Where(p => !p.IsHelper && p.Normal.Length > 0))
            {
                int nv = p.Pos.Length / 3;
                var acc = new Vector3[nv];
                Vector3 P(int i) => new(p.Pos[i * 3], p.Pos[i * 3 + 1], p.Pos[i * 3 + 2]);
                foreach (var t in p.Tris) { var fnrm = Vector3.Cross(P(t.B) - P(t.A), P(t.C) - P(t.A)); acc[t.A] += fnrm; acc[t.B] += fnrm; acc[t.C] += fnrm; }
                for (int i = 0; i < nv; i++)
                {
                    if (acc[i].LengthSquared() < 1e-12f) continue;
                    var d = fn(p.Normal[i]);
                    len += d.Length();
                    if (d.LengthSquared() > 1e-6f) dot += Vector3.Dot(Vector3.Normalize(d), Vector3.Normalize(acc[i]));
                    n++;
                }
            }
            w.WriteLine($"{name,-34} len {len / n:F3}  dot {dot / n:F3}  (n {n})");
        }
    }
}
