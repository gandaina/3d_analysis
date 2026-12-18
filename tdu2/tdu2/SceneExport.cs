using System.Numerics;
using Fbx;

namespace Tdu2;

/// <summary>
/// FBX (binary 7.4, 3ds Max / Blender) and glTF .glb export with hierarchy: &lt;car&gt; > LOD0 / LOD1 / LOD2 > scene nodes of
/// the game (BODY_HR > BUMP_F_HR ...; rims and tyres under their D_RIM_xx / TIRE_xx node; interior under LOD0 > INTERIOR)
/// > one mesh per prim named "&lt;instance&gt;__&lt;material&gt;". World positions in metres, Y up, right handed.
/// FBX textures = TGA next to the .fbx; glTF textures inside the .glb (opaque PNG). Same skip rules as the viewer.
/// </summary>
internal static class SceneExport
{
    public static string Write(CarModel car, CarModel? interior, string dir, string name, int[] lods, bool gltf,
        Material? paint = null, Func<PlacedMesh, int, bool>? include = null)
    {
        Directory.CreateDirectory(dir);
        ISceneBuilder b = gltf ? new GltfBuilder("tdu2 (TDU2 Xbox 360)") : new FbxBuilder("tdu2 (TDU2 Xbox 360)");
        var mats = new Dictionary<(CarLook, string, string), FbxMaterial>();
        var texDone = new Dictionary<string, (string File, byte[]? Rgba, int W, int H)>();
        long root = b.AddNull(name, 0);
        int meshes = 0, tris = 0;
        foreach (int lod in lods)
        {
            var list = car.Meshes.Where(m => m.Lod == lod).ToList();
            if (lod == 0 && interior != null) list.AddRange(interior.Meshes.Where(m => m.Lod == 0));
            if (list.Count == 0) continue;
            long lodNode = b.AddNull($"LOD{lod}", root);
            var nulls = new Dictionary<string, long>();
            foreach (var m in list)
            {
                long parent = lodNode;
                string key = "";
                foreach (var part in m.Path.Split('/'))
                {
                    key = key.Length == 0 ? part : key + "/" + part;
                    if (!nulls.TryGetValue(key, out var id)) nulls[key] = id = b.AddNull(ObjExport.Clean(part), parent);
                    parent = id;
                }
                for (int pi = 0; pi < m.Geom.Prims.Count; pi++)
                {
                    if (LookRules.Skip(m, pi) || (include != null && !include(m, pi))) continue;
                    var p = m.Geom.Prims[pi];
                    var mat = m.MaterialOf(pi);
                    string label = LookRules.Label(m, pi);
                    var fm = Material(m, mat, label, paint, dir, gltf, mats, texDone);
                    int n = p.Pos.Length / 3;
                    var pos = new Vector3[n]; var nrm = new Vector3[n]; var uv = new Vector2[n];
                    var nm = Matrix4x4.Transpose(Matrix4x4.Invert(m.World, out var inv) ? inv : Matrix4x4.Identity);
                    for (int i = 0; i < n; i++)
                    {
                        pos[i] = CarModel.Transform(p.Pos[i * 3], p.Pos[i * 3 + 1], p.Pos[i * 3 + 2], m.World);
                        var v = p.Normal.Length > i || p.NormalF != null ? Vector3.TransformNormal(p.NormalAt(i), nm) : Vector3.UnitY;
                        nrm[i] = v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : Vector3.UnitY;
                        uv[i] = p.Uv.Length > 0 ? new Vector2(p.Uv[0][i * 2], 1 - p.Uv[0][i * 2 + 1]) : Vector2.Zero;   // builders take "v up"
                    }
                    var idx = new int[p.Tris.Count * 3];
                    for (int t = 0; t < p.Tris.Count; t++) { idx[t * 3] = p.Tris[t].A; idx[t * 3 + 1] = p.Tris[t].B; idx[t * 3 + 2] = p.Tris[t].C; }
                    b.AddMesh(ObjExport.Clean(m.Name) + "__" + ObjExport.Clean(label), parent, fm, pos, nrm, uv, idx);
                    meshes++; tris += p.Tris.Count;
                }
            }
        }
        string file = Path.Combine(dir, name + (gltf ? ".glb" : ".fbx"));
        var bytes = b.ToBytes();
        File.WriteAllBytes(file, bytes);
        string check = gltf ? GltfBuilder.Check(bytes) : FbxCheck(file);
        return $"{Path.GetFileName(file)}: {meshes} meshes, {tris} triangles, {mats.Count} materials, {texDone.Values.Count(t => t.File != "")} textures | check: {check}";
    }

    static FbxMaterial Material(PlacedMesh m, Material? mat, string label, Material? paint, string dir, bool gltf,
        Dictionary<(CarLook, string, string), FbxMaterial> mats, Dictionary<string, (string File, byte[]? Rgba, int W, int H)> texDone)
    {
        string paintKey = LookRules.IsPaint(mat) ? paint?.Label ?? "" : "";
        if (mats.TryGetValue((m.Look, label, paintKey + m.Source), out var fm)) return fm;
        // names must be unique: the FBX writer merges materials by name (body "Noir" and rim "Noir" differ)
        string fname = ObjExport.Clean(label);
        if (mats.Values.Any(x => x.Name == fname)) { fname += "_" + m.Source; int k = 2; while (mats.Values.Any(x => x.Name == fname)) fname = ObjExport.Clean(label) + "_" + m.Source + k++; }
        fm = new FbxMaterial { Name = fname, Color = LookRules.Color(m, mat, paint) };
        if (LookRules.Diffuse(m, mat) is { } tex)
        {
            if (!texDone.TryGetValue(tex.Path, out var t))
            {
                t = ("", null, 0, 0);
                try
                {
                    var tx = Tex2db.Parse(tex.Load());
                    if (tx.DecodeRgba() is { } px)
                    {
                        string f = ObjExport.Clean(tex.Name) + ".tga";
                        if (!gltf) Tga.Write(Path.Combine(dir, f), px, tx.Width, tx.Height);
                        t = (f, px, tx.Width, tx.Height);
                    }
                }
                catch { }
                texDone[tex.Path] = t;
            }
            if (t.File != "")
            {
                fm.TextureFile = Path.Combine(dir, t.File);
                fm.TextureRelative = t.File;
                fm.Rgba = t.Rgba; fm.Width = t.W; fm.Height = t.H;
                fm.Color = Vector3.One;
            }
        }
        return mats[(m.Look, label, paintKey + m.Source)] = fm;
    }

    /// <summary>Reads the FBX back: models, meshes, triangles, materials, textures, texture links.</summary>
    public static string FbxCheck(string fbxPath)
    {
        var top = FbxFile.Read(File.ReadAllBytes(fbxPath));
        var objects = top.Find("Objects")!;
        int models = objects.FindAll("Model").Count(), meshes = 0, triangles = 0;
        foreach (var g in objects.FindAll("Geometry"))
        {
            meshes++;
            triangles += ((int[])g.Find("PolygonVertexIndex")!.Prop(0)!).Count(i => i < 0);
        }
        int textures = objects.FindAll("Texture").Count(), materials = objects.FindAll("Material").Count();
        int links = top.Find("Connections")!.FindAll("C").Count(c => c.Text(0) == "OP");
        return $"{models} models, {meshes} meshes, {triangles} triangles, {materials} materials, {textures} textures, {links} texture links";
    }
}
