using System.Globalization;
using System.Numerics;
using System.Text;
using Analysis3D.Writers;

namespace Analysis3D.Export;

/// <summary>Result of one export: what was written and the read-back verdict.</summary>
public sealed record ExportResult(string Format, string Folder, int Files, int Triangles, int Expected, bool Ok, string Check)
{
    public override string ToString() => $"{Format}: {Files} file(s), {Triangles} triangles in {Folder} - read back {(Ok ? "OK" : "FAIL")} ({Check})";
}

/// <summary>What to export: the car, its scenes (the shell's cache), which LODs and what is hidden.</summary>
public sealed class ExportJob
{
    public required ICar Car { get; init; }
    public required Func<int, Scene> Scene { get; init; }
    public required IReadOnlyList<int> Lods { get; init; }
    public required Visibility Visibility { get; init; }
    /// <summary>The tool name (generator field, header comments).</summary>
    public required string Tool { get; init; }
}

/// <summary>
/// The exporters of every viewer, all fed by the neutral scene. Layout: &lt;chosen folder&gt;\&lt;car&gt;\obj\, \fbx\,
/// \gltf\, \textures\. Every export is read back and checked (triangles against the scene, indices in range, textures
/// present) before it reports.
/// </summary>
public static class SceneExport
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>A name made safe for a file name (invalid characters to '_').</summary>
    public static string FileSafe(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var s = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return s.Length == 0 ? "car" : s;
    }

    /// <summary>OBJ/MTL names: no white space (OBJ splits on it).</summary>
    static string ObjName(string s) => string.Join("_", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static string CarFolder(string root, ICar car) => Path.Combine(root, FileSafe(car.Name));

    static int Expected(ExportJob job) => job.Lods.Sum(l => job.Visibility.ShownTriangles(job.Scene(l)));

    // ---------------------------------------------------------------- OBJ (ZModeler 2.2.6 rules)

    /// <summary>One OBJ + MTL per LOD (&lt;car&gt;_lod&lt;N&gt;.obj) in &lt;dir&gt;, PNG textures next to them.
    /// ZModeler 2.2.6: f i/i/i with ONE shared index per (position, uv, normal) welded within a part on the written text;
    /// o/g = part name; usemtl = &lt;part&gt;_&lt;material&gt; (ZModeler names objects after the material); vt = (u, 1-v).</summary>
    public static ExportResult Obj(ExportJob job, string dir)
    {
        Directory.CreateDirectory(dir);
        string car = FileSafe(job.Car.Name);
        int files = 0, tris = 0;
        var pngs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        int readBack = 0;
        foreach (int lod in job.Lods)
        {
            var scene = job.Scene(lod);
            string objPath = Path.Combine(dir, $"{car}_lod{lod}.obj");
            tris += WriteObj(scene, job, objPath, pngs);
            files++;
            readBack += ReadBack.Obj(objPath, problems);
        }
        int want = Expected(job);
        if (readBack != want) problems.Add($"{readBack} triangles read back, scene has {want}");
        return new ExportResult("OBJ", dir, files, tris, want, problems.Count == 0, problems.Count == 0 ? $"{readBack} triangles, indices and textures OK" : string.Join("; ", problems));
    }

    static int WriteObj(Scene scene, ExportJob job, string objPath, HashSet<string> pngs)
    {
        string dir = Path.GetDirectoryName(objPath)!;
        var sb = new StringBuilder();
        sb.Append($"# {job.Car.Name} LOD {scene.Lod}, written by {job.Tool} (3d_analysis): metres, Y up, right-handed, vt = (u, 1 - v)\n");
        var mtlNames = new Dictionary<(string, SceneMaterial), string>();
        var mtlOrder = new List<(string name, SceneMaterial mat)>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        int vb = 1, tris = 0;
        foreach (var part in scene.AllParts())
        {
            var meshes = part.Meshes.Where(m => job.Visibility.IsShown(part, m) && m.TriangleCount > 0).ToList();
            if (meshes.Count == 0) continue;
            string pn = ObjName(part.Name);
            sb.Append($"o {pn}\ng {pn}\n");
            var index = new Dictionary<string, int>();
            var vOut = new StringBuilder(); var fOut = new StringBuilder();
            foreach (var m in meshes)
            {
                if (!mtlNames.TryGetValue((pn, m.Material), out var mn))
                {
                    mn = ObjName($"{pn}_{m.Material.Name}");
                    for (int k = 2; used.Contains(mn); k++) mn = ObjName($"{pn}_{m.Material.Name}_{k}");
                    used.Add(mn); mtlNames[(pn, m.Material)] = mn; mtlOrder.Add((mn, m.Material));
                }
                fOut.Append($"usemtl {mn}\n");
                for (int t = 0; t + 2 < m.Indices.Length; t += 3)
                {
                    fOut.Append('f');
                    for (int c = 0; c < 3; c++)
                    {
                        int i = m.Indices[t + c];
                        var p = m.Positions[i];
                        var uv = m.Uvs != null ? m.Uvs[i] : Vector2.Zero;
                        var n = i < m.Normals.Length ? m.Normals[i] : Vector3.UnitY;
                        string k = string.Create(Inv, $"v {p.X:F5} {p.Y:F5} {p.Z:F5}\nvt {uv.X:F5} {1 - uv.Y:F5}\nvn {n.X:F4} {n.Y:F4} {n.Z:F4}\n");
                        if (!index.TryGetValue(k, out int vi)) { vi = index.Count; index[k] = vi; vOut.Append(k); }
                        fOut.Append($" {vb + vi}/{vb + vi}/{vb + vi}");
                    }
                    fOut.Append('\n');
                    tris++;
                }
            }
            sb.Append(vOut).Append(fOut);
            vb += index.Count;
        }

        var mtl = new StringBuilder($"# {job.Car.Name} materials (name = part_material: ZModeler names objects after the material)\n");
        foreach (var (mn, mat) in mtlOrder)
        {
            mtl.Append($"newmtl {mn}\n");
            if (!string.IsNullOrEmpty(mat.Note)) mtl.Append($"# {mat.Note.Replace('\n', ' ')}\n");
            mtl.Append($"# alpha: {AlphaText(mat)}\n");
            mtl.Append("Ka 0 0 0\nKs 0 0 0\n");
            var c = mat.BaseColor;
            mtl.Append(string.Format(Inv, "Kd {0:F3} {1:F3} {2:F3}\n", c.X, c.Y, c.Z));
            if (mat.Texture != null)
            {
                string png = FileSafe(mat.Texture.Name) + ".png";
                if (pngs.Add(png)) File.WriteAllBytes(Path.Combine(dir, png), GltfBuilder.Png(mat.Texture.Rgba, mat.Texture.Width, mat.Texture.Height, true));
                mtl.Append($"map_Kd {png}\n");
            }
            mtl.Append('\n');
        }
        string mtlName = Path.ChangeExtension(Path.GetFileName(objPath), ".mtl");
        File.WriteAllText(Path.ChangeExtension(objPath, ".mtl"), mtl.ToString());
        File.WriteAllText(objPath, $"mtllib {mtlName}\n" + sb);
        return tris;
    }

    public static string AlphaText(SceneMaterial m) => m.Alpha switch
    {
        AlphaMode.Cutout => string.Format(Inv, "cutout {0:0.###}", m.AlphaCutoff),
        AlphaMode.Blend => "blend",
        AlphaMode.Additive => "additive",
        _ => "opaque",
    };

    // ---------------------------------------------------------------- FBX + glb (shared builders)

    /// <summary>&lt;dir&gt;\&lt;car&gt;.fbx (binary 7.4, metres, Y up) with TGA textures next to it, hierarchy car &gt; lodN &gt; nodes &gt; part &gt; mesh.</summary>
    public static ExportResult Fbx(ExportJob job, string dir) => SceneFile(job, dir, glb: false);

    /// <summary>&lt;dir&gt;\&lt;car&gt;.glb, textures inside, alphaMode per material.</summary>
    public static ExportResult Glb(ExportJob job, string dir) => SceneFile(job, dir, glb: true);

    static ExportResult SceneFile(ExportJob job, string dir, bool glb)
    {
        Directory.CreateDirectory(dir);
        string car = FileSafe(job.Car.Name);
        ISceneBuilder b = glb ? new GltfBuilder(job.Tool) : new FbxBuilder(job.Tool);
        var materials = new Dictionary<string, FbxMaterial>(StringComparer.Ordinal);
        var tgas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int tris = 0;
        long root = b.AddNull(job.Car.Name, 0);
        foreach (int lod in job.Lods)
        {
            var scene = job.Scene(lod);
            long lodNode = b.AddNull($"lod{lod}", root);
            tris += AddNode(scene.Root, lodNode);
        }
        string path = Path.Combine(dir, car + (glb ? ".glb" : ".fbx"));
        var bytes = b.ToBytes();
        File.WriteAllBytes(path, bytes);
        int want = Expected(job);
        var problems = new List<string>();
        string check;
        if (glb)
        {
            check = GltfBuilder.Check(File.ReadAllBytes(path));
            if (!check.StartsWith("OK")) problems.Add(check);
            else if (!check.Contains($", {want} triangles,")) problems.Add($"scene has {want} triangles: {check}");
        }
        else
        {
            int got = ReadBack.Fbx(path, problems);
            if (got != want) problems.Add($"{got} triangles read back, scene has {want}");
            check = $"{got} triangles, {tgas.Count} TGA";
        }
        return new ExportResult(glb ? "glb" : "FBX", dir, 1 + tgas.Count, tris, want, problems.Count == 0, problems.Count == 0 ? check : string.Join("; ", problems));

        int AddNode(SceneNode node, long parent)
        {
            int n = 0;
            foreach (var child in node.Children)
            {
                if (!child.AllParts().Any(p => p.Meshes.Any(m => job.Visibility.IsShown(p, m) && m.TriangleCount > 0))) continue;
                n += AddNode(child, b.AddNull(child.Name, parent));
            }
            foreach (var part in node.Parts)
            {
                var meshes = part.Meshes.Where(m => job.Visibility.IsShown(part, m) && m.TriangleCount > 0).ToList();
                if (meshes.Count == 0) continue;
                long pn = b.AddNull(part.Name, parent);
                foreach (var m in meshes)
                {
                    string name = $"{part.Name}_{m.Material.Name}";
                    var uv = m.Uvs?.Select(t => new Vector2(t.X, 1 - t.Y)).ToArray();   // builders take "v up"
                    b.AddMesh(name, pn, Material(name, m.Material), m.Positions, m.Normals.Length == m.Positions.Length ? m.Normals : null, uv, m.Indices);
                    n += m.TriangleCount;
                }
            }
            return n;
        }

        FbxMaterial Material(string name, SceneMaterial mat)
        {
            if (materials.TryGetValue(name, out var fm)) return fm;
            var c = mat.BaseColor;
            fm = new FbxMaterial
            {
                Name = name, Color = new Vector3(c.X, c.Y, c.Z), Alpha = c.W, Metallic = mat.Metallic, Roughness = mat.Roughness,
                AlphaMode = mat.Alpha switch { AlphaMode.Cutout => "MASK", AlphaMode.Blend or AlphaMode.Additive => "BLEND", _ => "OPAQUE" },
                AlphaCutoff = mat.AlphaCutoff,
            };
            var t = mat.Texture;
            if (t != null)
            {
                string file = FileSafe(t.Name);
                if (glb) { fm.TextureFile = file; fm.Rgba = t.Rgba; fm.Width = t.Width; fm.Height = t.Height; }
                else
                {
                    string tga = file + ".tga";
                    string full = Path.Combine(dir, tga);
                    if (tgas.Add(tga)) Tga.Write(full, t.Rgba, t.Width, t.Height);
                    fm.TextureFile = full; fm.TextureRelative = tga;
                }
            }
            return materials[name] = fm;
        }
    }

    // ---------------------------------------------------------------- textures

    /// <summary>Every texture of the car that can be decoded, as &lt;dir&gt;\&lt;name&gt;.png (RGBA).</summary>
    public static ExportResult Textures(ICar car, string dir)
    {
        Directory.CreateDirectory(dir);
        int n = 0, skipped = 0;
        var problems = new List<string>();
        foreach (var e in car.Textures)
        {
            var px = e.Pixels();
            if (px == null || e.Width <= 0 || e.Height <= 0) { skipped++; continue; }
            string path = Path.Combine(dir, FileSafe(e.Name) + ".png");
            File.WriteAllBytes(path, GltfBuilder.Png(px, e.Width, e.Height, true));
            if (!File.Exists(path) || new FileInfo(path).Length < 8) problems.Add("not written: " + path);
            n++;
        }
        return new ExportResult("textures", dir, n, 0, 0, problems.Count == 0, $"{n} PNG, {skipped} not decodable" + (problems.Count > 0 ? "; " + string.Join("; ", problems) : ""));
    }

    /// <summary>Save one texture as PNG (RGBA).</summary>
    public static void SavePng(string path, byte[] rgba, int w, int h) => File.WriteAllBytes(path, GltfBuilder.Png(rgba, w, h, true));
}
