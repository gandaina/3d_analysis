using System.Numerics;

// One drawable piece of a car: the triangles of one draw record (one material) of a part, with its own compact vertices.
// Right-handed metres like the OBJ export (x negated). Uv = v down (as the textures are stored).
sealed class PgrMesh
{
    public string Part = "";        // object name (tyre_FL, body, interior_1 ...)
    public int Group;
    public int MatId;
    public string Material = "";    // readable material name
    public bool Overlay;            // lamp atlas overlays lying on the body
    public Vector3[] Pos = Array.Empty<Vector3>();
    public Vector3[] Nrm = Array.Empty<Vector3>();
    public Vector2[] Uv = Array.Empty<Vector2>();
    public int[] Tris = Array.Empty<int>();
}

static class PgrScene
{
    static float Dec(uint b) { int i = (int)(b & 1023); if (i >= 512) i -= 1024; return i / 511f; }

    // LOD 0 = range A, LOD 1 = range B of the draw records. Same data, same winding and axes as the OBJ export.
    public static List<PgrMesh> Build(PgrCar car, int lod)
    {
        bool useA = lod == 0;
        var list = new List<PgrMesh>();
        Geo.Scale = car.Scale;
        foreach (var g in car.Groups.Where(g => g.Draws != null && g.Info != null))
        {
            bool overlay = PartNames.IsOverlay(g.Info!.Part, g.Info.Mats.Select(m => car.Materials[m].Type));
            var map = Geo.AssignVbs(g);
            for (int i = 0; i < g.Draws!.Count; i++)
            {
                var d = g.Draws[i];
                if ((useA ? d.ACount : d.BCount) == 0 || !map.TryGetValue(d.Kind, out var vb)) continue;
                var pe = vb.Decl.First(e => e.Usage == 1);
                var ne = vb.Decl.FirstOrDefault(e => e.Usage == 2);
                var te = vb.Decl.Where(e => e.Usage == 3).OrderBy(e => e.Index).FirstOrDefault();
                var remap = new Dictionary<int, int>();
                var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var tris = new List<int>();
                int Vertex(int v)
                {
                    if (remap.TryGetValue(v, out int r)) return r;
                    int o = v * vb.Stride;
                    float x = (short)P.BE16(vb.Data, o + pe.Offset), y = (short)P.BE16(vb.Data, o + pe.Offset + 2), z = (short)P.BE16(vb.Data, o + pe.Offset + 4);
                    pos.Add(new Vector3(-x * car.Scale, y * car.Scale, z * car.Scale));
                    if (ne != null) { uint n = P.BE32(vb.Data, o + ne.Offset); nrm.Add(new Vector3(-Dec(n), Dec(n >> 10), Dec(n >> 20))); }
                    else nrm.Add(Vector3.UnitY);
                    uv.Add(te != null ? new Vector2((short)P.BE16(vb.Data, o + te.Offset) / 320f, (short)P.BE16(vb.Data, o + te.Offset + 2) / 320f) : Vector2.Zero);
                    return remap[v] = pos.Count - 1;
                }
                foreach (var (a, b, c) in Geo.Triangles(g.Ib, useA ? d.AStart : d.BStart, useA ? d.ACount : d.BCount))
                {
                    if (a >= vb.Count || b >= vb.Count || c >= vb.Count) continue;
                    tris.Add(Vertex(a)); tris.Add(Vertex(b)); tris.Add(Vertex(c));
                }
                if (tris.Count == 0) continue;
                int mi = g.Info.Mats[i];
                list.Add(new PgrMesh
                {
                    Part = car.ObjNames.GetValueOrDefault(g.Index, $"group{g.Index}"), Group = g.Index, MatId = mi, Material = car.MatNames.GetValueOrDefault(mi, $"m{mi}"),
                    Overlay = overlay, Pos = pos.ToArray(), Nrm = nrm.ToArray(), Uv = uv.ToArray(), Tris = tris.ToArray()
                });
            }
        }
        return list;
    }

    // The game's LOD 1 (range B) is a decimation of LOD 0 that keeps LOD 0's vertex normals: on creases (wheel arches,
    // panel edges) they point away from the simplified faces (dark wedges), and 7-9% of its triangles are wound against
    // the rest (lodcheck, 10 cars, 2026-11-14; LOD 0: 100% consistent). For viewing: the minority winding is turned over and
    // the normals that contradict the LOD 1 faces are rebuilt from them (area weighted; LOD 0's duplicated crease vertices
    // keep the creases); the others stay LOD 0's (smooth).
    public static PgrMesh CleanLowLod(PgrMesh m)
    {
        int n = m.Tris.Length / 3;
        var tris = (int[])m.Tris.Clone();
        Vector3 Face(int t) => Vector3.Cross(m.Pos[tris[t * 3 + 1]] - m.Pos[tris[t * 3]], m.Pos[tris[t * 3 + 2]] - m.Pos[tris[t * 3]]);
        float Agree(int t) => Vector3.Dot(Face(t), m.Nrm[tris[t * 3]] + m.Nrm[tris[t * 3 + 1]] + m.Nrm[tris[t * 3 + 2]]);
        int plus = 0, minus = 0;
        for (int t = 0; t < n; t++) { float a = Agree(t); if (a > 0) plus++; else if (a < 0) minus++; }
        bool positive = plus >= minus;
        for (int t = 0; t < n; t++)
            if (Agree(t) is float a && a != 0 && (a > 0) != positive) (tris[t * 3 + 1], tris[t * 3 + 2]) = (tris[t * 3 + 2], tris[t * 3 + 1]);
        var nrm = new Vector3[m.Pos.Length];
        for (int t = 0; t < n; t++)
        {
            var f = Face(t) * (positive ? 1 : -1);
            for (int k = 0; k < 3; k++) nrm[tris[t * 3 + k]] += f;
        }
        // LOD 0's smooth normal where it still fits the LOD 1 faces (within ~45 degrees), the LOD 1 face normal where it does not
        for (int i = 0; i < nrm.Length; i++)
        {
            if (nrm[i].LengthSquared() == 0) { nrm[i] = m.Nrm[i]; continue; }
            var built = Vector3.Normalize(nrm[i]);
            nrm[i] = m.Nrm[i].LengthSquared() > 0 && Vector3.Dot(Vector3.Normalize(m.Nrm[i]), built) > 0.7f ? m.Nrm[i] : built;
        }
        return new PgrMesh { Part = m.Part, Group = m.Group, MatId = m.MatId, Material = m.Material, Overlay = m.Overlay, Pos = m.Pos, Nrm = nrm, Uv = m.Uv, Tris = tris };
    }
}
