using Analysis3D.Writers;

namespace Analysis3D.Export;

/// <summary>Reads written files back and checks them; problems are added to the list, the triangle count is returned.</summary>
public static class ReadBack
{
    /// <summary>OBJ: counts v/vt/vn, every face index inside its array, faces as triangles (fan), mtllib present, every
    /// usemtl defined in the MTL, every map_Kd file next to it.</summary>
    public static int Obj(string path, List<string> problems)
    {
        string name = Path.GetFileName(path);
        if (!File.Exists(path)) { problems.Add(name + " missing"); return 0; }
        int v = 0, vt = 0, vn = 0, tris = 0, maxV = 0, maxT = 0, maxN = 0;
        string? mtllib = null;
        var usemtl = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path))
        {
            if (line.StartsWith("v ")) v++;
            else if (line.StartsWith("vt ")) vt++;
            else if (line.StartsWith("vn ")) vn++;
            else if (line.StartsWith("mtllib ")) mtllib = line[7..].Trim();
            else if (line.StartsWith("usemtl ")) usemtl.Add(line[7..].Trim());
            else if (line.StartsWith("f "))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 4) { problems.Add($"{name}: face with {p.Length - 1} corners"); continue; }
                tris += p.Length - 3;
                for (int i = 1; i < p.Length; i++)
                {
                    var ix = p[i].Split('/');
                    if (ix.Length > 0 && int.TryParse(ix[0], out int a)) maxV = Math.Max(maxV, a);
                    if (ix.Length > 1 && int.TryParse(ix[1], out int b)) maxT = Math.Max(maxT, b);
                    if (ix.Length > 2 && int.TryParse(ix[2], out int c)) maxN = Math.Max(maxN, c);
                    if (ix.Length > 0 && int.TryParse(ix[0], out int z) && z <= 0) problems.Add($"{name}: index {z}");
                }
            }
        }
        if (maxV > v || maxT > vt || maxN > vn) problems.Add($"{name}: face index past the end (v {maxV}/{v}, vt {maxT}/{vt}, vn {maxN}/{vn})");
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (mtllib == null || !File.Exists(Path.Combine(dir, mtllib))) { problems.Add($"{name}: mtllib missing"); return tris; }
        var defined = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(Path.Combine(dir, mtllib)))
        {
            if (line.StartsWith("newmtl ")) defined.Add(line[7..].Trim());
            else if (line.StartsWith("map_Kd "))
            {
                string tex = line[7..].Trim();
                if (!File.Exists(Path.Combine(dir, tex))) problems.Add($"{name}: texture {tex} missing");
            }
        }
        foreach (var m in usemtl) if (!defined.Contains(m)) { problems.Add($"{name}: material {m} not in the MTL"); break; }
        return tris;
    }

    /// <summary>FBX: re-read with FbxFile; every polygon of every Geometry a triangle with vertex indices in range;
    /// every texture file present. Returns the triangle count.</summary>
    public static int Fbx(string path, List<string> problems)
    {
        string name = Path.GetFileName(path);
        if (!File.Exists(path)) { problems.Add(name + " missing"); return 0; }
        FbxNode top;
        try { top = FbxFile.Read(File.ReadAllBytes(path)); }
        catch (Exception ex) { problems.Add($"{name}: not readable ({ex.Message})"); return 0; }
        var objects = top.Find("Objects");
        if (objects == null) { problems.Add($"{name}: no Objects"); return 0; }
        int tris = 0;
        foreach (var g in objects.FindAll("Geometry"))
        {
            var verts = g.Find("Vertices")?.Prop(0) as double[];
            var poly = g.Find("PolygonVertexIndex")?.Prop(0) as int[];
            if (verts == null || poly == null) { problems.Add($"{name}: geometry without vertices/polygons"); continue; }
            int count = verts.Length / 3, corners = 0;
            bool bad = false;
            foreach (int pi in poly)
            {
                int i = pi < 0 ? ~pi : pi;
                if (i >= count) bad = true;
                corners++;
                if (pi < 0) { if (corners != 3) bad = true; tris++; corners = 0; }
            }
            if (corners != 0 || bad) problems.Add($"{name}: geometry {g.Text(1).Split('\0')[0]} has bad polygons");
        }
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        foreach (var t in objects.FindAll("Texture"))
        {
            string rel = t.Find("RelativeFilename")?.Text(0) ?? "";
            if (!File.Exists(Path.Combine(dir, rel))) problems.Add($"{name}: texture {rel} missing");
        }
        return tris;
    }
}
