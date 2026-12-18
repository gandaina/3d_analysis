using System.Numerics;
using System.Text.RegularExpressions;
using Analysis3D.Writers;

// Car -> FBX with hierarchy (the same scene layout as the Forza Studio export) and every texture as TGA.
//   <car> > LOD0 | LOD1 > [wheel_FL ... >] part > part__material (mesh)
static class PgrFbx
{
    const string Separator = "__";
    static readonly Regex WheelPart = new(@"^(tyre|rim|rim_blur|rim_barrel|brake_disc2|brake_disc|caliper)_([FR][LR])$");

    // The node a part hangs under inside its LOD: wheel_FL.. for tyre, rim, brakes; lamp_overlays; "" = directly under the LOD.
    public static string GroupOf(PgrMesh m)
    {
        if (m.Overlay) return "lamp_overlays";
        var w = WheelPart.Match(m.Part);
        return w.Success ? "wheel_" + w.Groups[2].Value : "";
    }

    // Every texture of the car as <dir>\<name>.tga (all formats RGBA 32 bit). Returns the file name of each texture.
    public static string[] WriteTextures(PgrCar car, string dir)
    {
        Directory.CreateDirectory(dir);
        var files = new string[car.TexFiles.Count];
        for (int i = 0; i < files.Length; i++)
        {
            files[i] = Path.ChangeExtension(car.TexFiles[i].file, ".tga");
            Tga.Write(Path.Combine(dir, files[i]), car.TexRgba[i], car.TexSize[i].W, car.TexSize[i].H);
        }
        return files;
    }

    // <outDir>\<car>.fbx with the LODs asked for (0 and/or 1) and <outDir>\textures\*.tga. Returns a one-line report.
    // gltf: <outDir>\<car>.glb instead (glTF 2.0 binary, same hierarchy, PNG textures inside the file, no textures folder).
    public static string Export(PgrCar car, string outDir, int[] lods, bool withTextures = true, bool gltf = false)
    {
        Directory.CreateDirectory(outDir);
        string[] tex = withTextures && gltf ? car.TexFiles.Select(t => Path.ChangeExtension(t.file, ".png")).ToArray() : withTextures ? WriteTextures(car, Path.Combine(outDir, "textures")) : Array.Empty<string>();
        ISceneBuilder builder = gltf ? new GltfBuilder("pgr4 tool: " + car.Name) : new FbxBuilder("pgr4 tool: " + car.Name);
        var materials = new Dictionary<int, FbxMaterial>();
        FbxMaterial Material(PgrMesh m)
        {
            if (materials.TryGetValue(m.MatId, out var fm)) return fm;
            var mat = car.Materials[m.MatId];
            fm = new FbxMaterial { Name = m.Material, Color = new Vector3((mat.Col1 >> 16 & 255) / 255f, (mat.Col1 >> 8 & 255) / 255f, (mat.Col1 & 255) / 255f) };
            int t = car.MainTex(m.MatId);
            if (t >= 0 && t < tex.Length)
            {
                fm.TextureFile = Path.GetFullPath(Path.Combine(outDir, "textures", tex[t]));
                fm.TextureRelative = "textures\\" + tex[t];
                if (gltf) { fm.Rgba = car.TexRgba[t]; fm.Width = car.TexSize[t].W; fm.Height = car.TexSize[t].H; }
            }
            return materials[m.MatId] = fm;
        }
        long root = builder.AddNull(car.Name, 0);
        var report = new List<string>();
        foreach (int lod in lods)
        {
            var meshes = PgrScene.Build(car, lod);
            long lodNode = builder.AddNull("LOD" + lod, root);
            var wheels = new Dictionary<string, long>();
            var parts = new Dictionary<string, long>();
            int triangles = 0;
            foreach (var m in meshes)
            {
                long parent = lodNode;
                string group = GroupOf(m);
                if (group != "") { if (!wheels.TryGetValue(group, out parent)) wheels[group] = parent = builder.AddNull(group, lodNode); }
                // one Null per part, its meshes (one per material) under it
                string partKey = parent + "/" + m.Part;
                if (!parts.TryGetValue(partKey, out long part)) parts[partKey] = part = builder.AddNull(m.Part, parent);
                builder.AddMesh(m.Part + Separator + m.Material, part, Material(m), m.Pos, m.Nrm, m.Uv.Select(u => new Vector2(u.X, 1 - u.Y)).ToArray(), m.Tris);
                triangles += m.Tris.Length / 3;
            }
            report.Add($"LOD{lod} {meshes.Select(m => m.Part).Distinct().Count()} parts {triangles} triangles");
        }
        string path = Path.Combine(outDir, car.Name + (gltf ? ".glb" : ".fbx"));
        File.WriteAllBytes(path, builder.ToBytes());
        return $"{path}: {string.Join(", ", report)}, {tex.Length} textures";
    }

    // Read the file back and count what is in it (checks the writer: models, meshes, triangles, texture links).
    public static string Check(string fbxPath)
    {
        var top = FbxFile.Read(File.ReadAllBytes(fbxPath));
        var objects = top.Find("Objects")!;
        int models = objects.FindAll("Model").Count(), meshes = 0, triangles = 0;
        foreach (var g in objects.FindAll("Geometry"))
        {
            meshes++;
            int polygons = ((int[])g.Find("PolygonVertexIndex")!.Prop(0)!).Count(i => i < 0);
            triangles += polygons;
        }
        int textures = objects.FindAll("Texture").Count(), materials = objects.FindAll("Material").Count();
        int links = top.Find("Connections")!.FindAll("C").Count(c => c.Text(0) == "OP");
        return $"{models} models, {meshes} meshes, {triangles} triangles, {materials} materials, {textures} textures, {links} texture links";
    }

    // Prints the node hierarchy of an FBX file (Model records joined by their OO connections) down to maxDepth.
    public static string Tree(string fbxPath, int maxDepth)
    {
        var top = FbxFile.Read(File.ReadAllBytes(fbxPath));
        var objects = top.Find("Objects")!;
        var models = objects.FindAll("Model").ToDictionary(m => m.Long(0), m => (Name: (m.Text(1) ?? "").Split('\0')[0], Kind: m.Text(2) ?? ""));
        var children = new Dictionary<long, List<long>>();
        foreach (var c in top.Find("Connections")!.FindAll("C").Where(c => c.Text(0) == "OO"))
        {
            long child = c.Long(1), parent = c.Long(2);
            if (!models.ContainsKey(child) || (parent != 0 && !models.ContainsKey(parent))) continue;
            if (!children.TryGetValue(parent, out var l)) children[parent] = l = new();
            l.Add(child);
        }
        var sb = new System.Text.StringBuilder();
        void Walk(long id, int depth)
        {
            if (!children.TryGetValue(id, out var list)) return;
            foreach (var ch in list)
            {
                int meshes = CountMeshes(ch);
                if (depth < maxDepth) sb.AppendLine($"{new string(' ', depth * 2)}{models[ch].Name} [{models[ch].Kind}{(models[ch].Kind == "Null" ? ", " + meshes + " meshes" : "")}]");
                Walk(ch, depth + 1);
            }
        }
        int CountMeshes(long id) => !children.TryGetValue(id, out var l) ? (models[id].Kind == "Mesh" ? 1 : 0) : l.Sum(CountMeshes) + (models[id].Kind == "Mesh" ? 1 : 0);
        Walk(0, 0);
        int orphans = models.Keys.Count(k => !children.Values.Any(v => v.Contains(k)));
        sb.AppendLine($"models without parent: {orphans}");
        return sb.ToString();
    }

    // Bounding box of the meshes under the LOD0 node (or the whole file when there is none), in the file's units, plus the wheel-like extent.
    public static string Box(string fbxPath)
    {
        var top = FbxFile.Read(File.ReadAllBytes(fbxPath));
        double[] mn = { 1e9, 1e9, 1e9 }, mx = { -1e9, -1e9, -1e9 };
        foreach (var g in top.Find("Objects")!.FindAll("Geometry"))
        {
            var v = (double[])g.Find("Vertices")!.Prop(0)!;
            for (int i = 0; i + 2 < v.Length; i += 3) for (int c = 0; c < 3; c++) { mn[c] = Math.Min(mn[c], v[i + c]); mx[c] = Math.Max(mx[c], v[i + c]); }
        }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return string.Format(inv, "x {0:0.000}..{1:0.000} (width {2:0.000})  y {3:0.000}..{4:0.000} (height {5:0.000})  z {6:0.000}..{7:0.000} (length {8:0.000})", mn[0], mx[0], mx[0] - mn[0], mn[1], mx[1], mx[1] - mn[1], mn[2], mx[2], mx[2] - mn[2]);
    }
}
