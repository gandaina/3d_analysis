using System.Numerics;
using System.Text.RegularExpressions;
using Analysis3D;
using GTFormats.Mdl3;

namespace GtView;

/// <summary>
/// One MDL3 file of a car (hq body, race body, cockpit, a wheel...) as the old GTViewer ViewerDocument read it: the
/// scene (Mdl3Scene: models, Maya groups, shapes, switches, LOD levels), the switch state, the colour variation, and the
/// neutral scene node of one LOD level. Rules kept from the old viewer (gt\src\GTViewer\ViewerDocument.cs):
/// <list type="bullet">
/// <item>LOD levels = max(op8 LOD branches, packed GT5 levels), at least 1 (ViewerDocument.cs:41-44)</item>
/// <item>a shape is drawn when its model draws it in the switch state at that level; shapes inside op8 decode level 0,
/// the others the level itself (ViewerDocument.cs:91-96)</item>
/// <item>hidden by default: helper / menu / occlusion / FIXn models, the shapes no model draws, shadow shapes
/// (ViewerDocument.cs:36-39)</item>
/// <item>material look: Mdl3TextureSet.Look (texture over the colour), blend mode from the RSX render state, only with a
/// texture (ViewerDocument.cs:166-176, 198-201)</item>
/// </list>
/// </summary>
sealed partial class GtModel
{
    [GeneratedRegex(@"\.s\d+$")]
    private static partial Regex ShapeIndex();

    public string Label { get; }          // "hq body", "race body", "cockpit", "wheel (hq)", file name...
    public string Key { get; }            // file-safe short id used in part keys and texture names: hq, race, cockpit, wheel_hq...
    public string Path { get; }
    public Mdl3File File { get; }
    public Mdl3Scene Scene { get; }
    public int LodCount { get; }
    public Dictionary<int, int> State { get; } = [];           // selector id -> branch
    public Mdl3TextureSet TextureSet => textureSet ??= new Mdl3TextureSet(File);
    Mdl3TextureSet? textureSet;

    readonly Dictionary<(int shape, int lod), Mdl3Mesh?> meshes = [];
    readonly Dictionary<(int shape, int lod), string> failures = [];
    readonly Dictionary<int, SceneMaterial> materials = [];   // by drawn material index (current variation and paint)
    readonly Dictionary<int, SceneTexture?> textures = [];    // by TXS3 image (pixels never change with the paint)
    readonly Dictionary<int, string> materialNames = [];

    public GtModel(string path, string label, string key)
    {
        if (path.EndsWith("body_s", StringComparison.OrdinalIgnoreCase)) path = path[..^2];   // GT6: the body_s goes with body
        Path = path; Label = label; Key = key;
        File = Mdl3File.Load(path);
        Scene = new Mdl3Scene(File, System.IO.Path.GetFileName(path));
        foreach (var s in Scene.Selectors) State[s.Id] = s.Default;
        int packed = 1;
        for (int s = 0; s < File.Shapes.Count; s++)
            try { packed = Math.Max(packed, Mdl3Mesh.LodCount(File, s)); } catch { }
        LodCount = Math.Max(Math.Max(1, Scene.Levels), packed);
        // material names: the file's, made unique within the file
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < File.Materials.Count; i++)
        {
            string n = Safe(File.Materials[i].Name.Split(' ')[0]);
            if (n.Length == 0) n = "material";
            seen[n] = seen.GetValueOrDefault(n) + 1;
            materialNames[i] = seen[n] > 1 ? $"{n}_{i}" : n;
        }
        foreach (var (n, c) in seen.Where(x => x.Value > 1).ToList())
            for (int i = 0; i < File.Materials.Count; i++) if (materialNames[i] == n) materialNames[i] = $"{n}_{i}";
    }

    public static string Safe(string s)
    {
        s = s.Contains(':') ? s[(s.LastIndexOf(':') + 1)..] : s;
        return new string([.. s.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.' ? c : '_')]).Trim('_');
    }

    /// <summary>Paint and variation changed: the materials (colour, variation material) are rebuilt.</summary>
    public void ClearMaterials() => materials.Clear();

    public bool HasShapes => File.Shapes.Count > 0;

    // ------------------------------------------------------------------ axes

    // File -> common convention (NOTES_PORT.md, "Handedness"): the MDL3 data is already right-handed, Y up, metres
    // (badges and plates read correctly unmirrored: GT6 RX-7 Spirit R rear "RX-7"/"mazda"/plate, GT5 RX-7 front plate,
    // FALKEN RX-7 livery text), with the car's front towards -Z. A half turn about Y (a rotation, no mirror) puts the
    // front at +Z; the winding is unchanged. Units: metres (RX-7 FD box 1.9 x 1.25 x 4.3).
    public static Vector3 Axis(Vector3 p) => new(-p.X, p.Y, -p.Z);

    // ------------------------------------------------------------------ scene

    /// <summary>The node of this file at LOD level <paramref name="level"/>: models > Maya groups > shapes (parts).</summary>
    public SceneNode BuildNode(int level, string nodeName)
    {
        var top = new SceneNode { Name = nodeName };
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var model in Scene.Root.Children)
        {
            bool hiddenModel = model.Model < 0 || !Scene.DefaultOn(model.Model);
            var node = Build(model, level, hiddenModel, Safe(model.Name), used);
            if (node != null) top.Children.Add(node);
        }
        return top;
    }

    SceneNode? Build(Mdl3SceneNode n, int level, bool hidden, string path, HashSet<string> used)
    {
        var node = new SceneNode { Name = n.Name };
        foreach (var c in n.Children)
        {
            if (c.Kind == "shape")
            {
                if (c.Model >= 0 && !Scene.IsDrawn(c.Model, c.Shape, State, level)) continue;
                var mesh = Mesh(c.Shape, level);
                if (mesh == null) continue;
                // key: model / Maya groups / shape name without its ".sN" index, no colon (the shell's mesh keys use
                // one), "#k" when repeated: the same part of the hq and race bodies and of other LOD levels keeps its
                // tick (the shell's rule for LODs). Name (exports) keeps the index.
                string stem = $"{path}/{Safe(ShapeIndex().Replace(c.Name, ""))}";
                string key = stem;
                for (int k = 2; !used.Add(key); k++) key = $"{stem}#{k}";
                var part = new ScenePart { Name = c.Name, Key = key, HiddenByDefault = hidden || Scene.IsShadowShape(c.Shape) };
                part.Meshes.Add(mesh);
                node.Parts.Add(part);
            }
            else if (Build(c, level, hidden, path + "/" + Safe(c.Name), used) is { } child) node.Children.Add(child);
        }
        return node.Parts.Count == 0 && node.Children.Count == 0 ? null : node;
    }

    /// <summary>Level decoded for a shape: shapes inside op8 LOD selects are one level each (level 0 of their data).</summary>
    int DecodeLevel(int shape, int level) => Scene.ShapeLevel.ContainsKey(shape) ? 0 : level;

    Mdl3Mesh? Decoded(int shape, int level)
    {
        var k = (shape, DecodeLevel(shape, level));
        if (meshes.TryGetValue(k, out var m)) return m;
        try
        {
            m = Mdl3Mesh.Decode(File, shape, k.Item2, out string reason);
            if (m == null) failures[k] = reason;
        }
        catch (Exception e) { m = null; failures[k] = "decode failed: " + e.Message; }
        return meshes[k] = m;
    }

    SceneMesh? Mesh(int shape, int level)
    {
        var d = Decoded(shape, level);
        if (d == null || d.Positions.Length == 0) return null;
        var p = d.Positions;
        // indices as the old viewer kept them: in range, whole triangles (ViewerDocument.cs:111-112)
        var idx = d.Indices.Where(i => i >= 0 && i < p.Length).ToArray();
        if (idx.Length % 3 != 0) idx = idx[..(idx.Length / 3 * 3)];
        if (idx.Length == 0) return null;
        var nrm = d.Normals ?? Mdl3Mesh.FaceNormals(p, d.Indices);
        var pos = new Vector3[p.Length];
        var nor = new Vector3[p.Length];
        for (int i = 0; i < p.Length; i++)
        {
            pos[i] = Axis(p[i]);
            nor[i] = Axis(i < nrm.Length ? nrm[i] : Vector3.UnitY);
        }
        Vector2[]? uv = null;
        if (d.Uvs != null) { uv = new Vector2[p.Length]; Array.Copy(d.Uvs, uv, Math.Min(d.Uvs.Length, p.Length)); }
        Vector4[]? col = null;
        if (d.Colors != null) { col = new Vector4[p.Length]; for (int i = 0; i < p.Length; i++) col[i] = i < d.Colors.Length ? d.Colors[i] : Vector4.One; }
        var mat = Material(MaterialOf(shape));
        return new SceneMesh { Name = mat.Name, Positions = pos, Normals = nor, Uvs = uv, Colors = col, Indices = idx, Material = mat };
    }

    /// <summary>The material a shape is drawn with (the current colour variation).</summary>
    public int MaterialOf(int shape) => TextureSet.Material(File.Shapes[shape].MaterialIndex);

    /// <summary>How the game blends a material (RSX render state, ViewerDocument.Mode): SRC_ALPHA/ONE = additive,
    /// alpha blend = blend, alpha test GREATER ref = cutout at ref/255, else opaque.</summary>
    (AlphaMode, float) Mode(int material)
    {
        if (material < 0 || material >= File.Materials.Count) return (AlphaMode.Opaque, 0.5f);
        int s = File.Materials[material].StateIndex;
        if (s < 0 || s >= File.RenderStates.Count || !File.RenderStates[s].Valid) return (AlphaMode.Opaque, 0.5f);
        var st = File.RenderStates[s];
        if (st.Blend && st.DstFactor == 1) return (AlphaMode.Additive, 0.5f);
        if (st.AlphaBlend) return (AlphaMode.Blend, 0.5f);
        if (st.AlphaTest && st.AlphaFunc == 0x204 && st.AlphaRef > 0) return (AlphaMode.Cutout, st.AlphaRef / 255f);   // GREATER
        return (AlphaMode.Opaque, 0.5f);
    }

    SceneMaterial Material(int material)
    {
        if (materials.TryGetValue(material, out var m)) return m;
        var look = TextureSet.Look(material);
        var tex = Texture(look.Image);
        var (mode, cutoff) = tex != null ? Mode(material) : (AlphaMode.Opaque, 0.5f);   // the old viewer: blending only with a texture
        string gameName = material >= 0 && material < File.Materials.Count ? File.Materials[material].Name : "(none)";
        bool paint = gameName.Contains("_CLR_VARI_");
        bool blended = mode is AlphaMode.Blend or AlphaMode.Additive;
        m = new SceneMaterial
        {
            Name = materialNames.GetValueOrDefault(material, "material"),
            // opaque / cut out: the texture over the colour by its alpha (decal sheets over the paint, old shader rule);
            // blend / additive: the texture's own colour and alpha
            BaseColor = tex != null && blended ? Vector4.One : new Vector4(look.Color, 1),
            Texture = tex,
            Alpha = mode,
            AlphaCutoff = cutoff,
            TextureOverColor = tex != null && !blended,
            // preview hints only (the old viewer had one clear-coat look for everything): paint glossy, glass smooth
            Metallic = 0,
            Roughness = mode switch { AlphaMode.Additive => 1f, AlphaMode.Blend => 0.15f, _ => paint ? 0.2f : 0.5f },
            Note = $"{Label} material {material} {gameName}, colour from {look.ColorSource}" + (look.Image >= 0 ? $", image {look.Image} ({look.Sampler})" : ", no texture") +
                   (tex == null && look.Image >= 0 ? " not decodable" : ""),
        };
        return materials[material] = m;
    }

    /// <summary>Texture names: &lt;file key&gt;_&lt;image&gt;_&lt;short name&gt; (the same name = the same pixels in a whole-car export).</summary>
    public string TextureName(int image)
    {
        string sn = TextureSet.Entries[image].ShortName;
        if (sn.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) || sn.EndsWith(".tga", StringComparison.OrdinalIgnoreCase)) sn = sn[..^4];
        string n = Safe(sn);
        if (n.Length > 40) n = n[..40];
        return $"{Key}_{image:D3}" + (n.Length > 0 ? "_" + n : "");
    }

    /// <summary>Level 0 of an image as RGBA, with its height from the decoded size (cube faces / 3D slices are stacked).</summary>
    public (byte[] rgba, int w, int h)? Pixels(int image)
    {
        if (image < 0 || image >= TextureSet.Entries.Count) return null;
        var rgba = TextureSet.Decode(image);
        int w = TextureSet.Entries[image].Record.Width;
        if (rgba == null || w <= 0 || rgba.Length < w * 4) return null;
        return (rgba, w, rgba.Length / 4 / w);
    }

    SceneTexture? Texture(int image)
    {
        if (image < 0) return null;
        if (textures.TryGetValue(image, out var t)) return t;
        var px = Pixels(image);
        t = px == null ? null : new SceneTexture { Name = TextureName(image), Width = px.Value.w, Height = px.Value.h, Rgba = px.Value.rgba };
        return textures[image] = t;
    }

    /// <summary>Decode failures of the shapes drawn at a level (for the report).</summary>
    public IEnumerable<string> Failures(int level) =>
        failures.Where(f => f.Key.lod == level || Scene.ShapeLevel.ContainsKey(f.Key.shape)).Select(f => $"shape {f.Key.shape}: {f.Value}").Distinct();
}
