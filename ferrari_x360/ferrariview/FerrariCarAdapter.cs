using System.Numerics;
using Analysis3D;
using FerrariStudio;

namespace FerrariView;

/// <summary>
/// One .bff archive as neutral scenes: FerrariCar (the old decoder) reads the MEB parts placed by the VHF node matrices,
/// the BMT materials and the XTX textures (decoded once to PNG in cache\ beside the exe, as before).
/// LODs: the parts' "_LOD&lt;letter&gt;" suffix: LOD A = 0, B = 1, C = 2 (the old export numbering); parts without a suffix
/// ("-") are in every LOD, as the old viewer drew them. The old "Tutti" (all LODs overlaid) entry is not a LOD here: the
/// exports write every LOD anyway. An archive without parts (a livery) has one empty LOD and only its textures.
/// Parts: one ScenePart per MEB part (Name = the game name, e.g. FERRARI_F40_BODYWORK_LODA; key without the _LOD
/// suffix so ticks survive LOD changes), one mesh per primitive (its BMT material). Billboard flares and zprime.fx
/// (depth-only occluder) are left out, as before.
/// Axes: the game is left-handed (D3D); the decoder (FerrariCar.Build) mirrors Z once and reverses the winding, so its
/// output is right-handed, Y up, front +Z, the car's left at +X = the common convention: nothing to convert here.
/// Proof: _check\ferrari_x360\458_badge.png (the rear "FERRARI" lettering reads left to right, the horse faces left);
/// the _LF parts (left front wheel, tyre, caliper) sit at +X (--shot report line "sides"), and the rear view
/// (--yaw 180) shows the rear. Units: game units (metres by the car sizes, F40 about 2 x 1.1 x 4.4).
/// Materials (old FerrariCar.Surface): glass.fx = Blend (colour alpha 0.4 without a texture alpha, 0.999 with one),
/// other textured materials with texture alpha = Cutout (0.5), the rest Opaque; bodywork.fx metal 0.5 rough 0.25,
/// wheels/chrome metal 0.9 rough 0.15, glass rough 0.05, other 0.05/0.55; grey 0.6 without a texture.
/// </summary>
sealed class FerrariCarAdapter : ICar
{
    readonly FerrariCar car;
    readonly List<LodInfo> lods = new();
    readonly Dictionary<int, string> letter = new();
    readonly Dictionary<int, CarGeometry> geo = new();
    readonly Dictionary<(string, bool), SceneMaterial> materials = new();
    readonly Dictionary<string, SceneTexture> textures = new(StringComparer.OrdinalIgnoreCase);
    List<TextureEntry>? textureList;

    public string Name { get; }
    public IReadOnlyList<LodInfo> Lods => lods;
    public IReadOnlyList<CarOption> Options => Array.Empty<CarOption>();

    public FerrariCarAdapter(string bffPath)
    {
        lock (FerrariGame.DecodeLock) car = new FerrariCar(bffPath);
        Name = car.Name;
        var letters = car.Lods.Where(l => l != "-").ToList();
        int next = 0;
        foreach (var l in letters)
        {
            int index = l.Length == 1 && l[0] is >= 'A' and <= 'Z' ? l[0] - 'A' : 100 + next++;
            letter[index] = l;
        }
        if (letter.Count == 0) letter[0] = "*";   // parts without a LOD suffix only (cockpits) or none (liveries)
        foreach (var (index, l) in letter.OrderBy(kv => kv.Key))
        {
            var g = Geometry(index);
            lods.Add(new LodInfo(index, car.Parts.Count == 0 ? "no model (textures only)" : l == "*" ? $"all parts ({g.TriangleCount:N0} tris)" : $"LOD {l} ({g.TriangleCount:N0} tris)"));
        }
    }

    CarGeometry Geometry(int lod)
    {
        if (!letter.ContainsKey(lod)) lod = lods.Count > 0 ? lods[0].Index : letter.Keys.Min();
        if (!geo.TryGetValue(lod, out var g)) lock (FerrariGame.DecodeLock) geo[lod] = g = car.Build(letter[lod]);
        return g;
    }

    public void SetOption(int option, int value) { }

    static string PartKey(string part)
    {
        int i = part.LastIndexOf("_LOD", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? part[..i] : part;
    }

    public Scene BuildScene(int lod)
    {
        var scene = new Scene { Lod = lod };
        var parts = new Dictionary<string, ScenePart>(StringComparer.Ordinal);
        foreach (var m in Geometry(lod).Meshes)
        {
            // CarMesh name = "<part> :: <material>" (FerrariCar.Build, one per MEB primitive)
            int sep = m.Name.IndexOf(" :: ", StringComparison.Ordinal);
            string partName = sep > 0 ? m.Name[..sep] : m.Name;
            if (!parts.TryGetValue(partName, out var part))
            {
                parts[partName] = part = new ScenePart { Name = partName, Key = PartKey(partName) };
                scene.Root.Parts.Add(part);
            }
            var mat = Material(m);
            string meshName = mat.Name, unique = meshName;
            for (int i = 2; part.Meshes.Any(x => x.Name == unique); i++) unique = $"{meshName}#{i}";
            part.Meshes.Add(new SceneMesh { Name = unique, Positions = m.Positions, Normals = m.Normals, Uvs = m.UV, Indices = m.Indices, Material = mat });
        }
        return scene;
    }

    /// <summary>The old CarPreview draw rule: Cutout when CarMaterial.Cutout, Blend when its colour alpha is below 1,
    /// Opaque otherwise; the texture only on a mesh with UVs.</summary>
    SceneMaterial Material(CarMesh m)
    {
        var cm = m.Surface;
        bool textured = cm.Texture != null && m.UV != null;
        if (materials.TryGetValue((cm.Name, textured), out var sm)) return sm;
        car.Materials.TryGetValue(cm.Name, out var bmt);
        sm = new SceneMaterial
        {
            Name = cm.Name + (cm.Texture != null && !textured ? "_nouv" : ""),
            BaseColor = cm.Color,
            Texture = textured ? Texture(cm.Texture!) : null,
            Alpha = cm.Cutout ? AlphaMode.Cutout : cm.Color.W < 1 ? AlphaMode.Blend : AlphaMode.Opaque,
            AlphaCutoff = 0.5f,   // old renderer: clip(base.a - 0.5)
            Metallic = cm.Metallic,
            Roughness = cm.Roughness,
            Note = $"BMT {cm.Name}, shader {bmt?.Shader ?? "?"}, diffuse {(cm.Texture != null ? Path.GetFileNameWithoutExtension(cm.Texture.Path) : "none")}" +
                   (cm.Texture != null && !textured ? " (mesh without UV: not drawn)" : ""),
        };
        return materials[(cm.Name, textured)] = sm;
    }

    SceneTexture Texture(CarTexture t)
    {
        if (textures.TryGetValue(t.Path, out var st)) return st;
        return textures[t.Path] = new SceneTexture { Name = Path.GetFileNameWithoutExtension(t.Path), Width = t.Width, Height = t.Height, Rgba = t.Rgba };
    }

    public IReadOnlyList<TextureEntry> Textures => textureList ??= BuildTextures();

    List<TextureEntry> BuildTextures()
    {
        // PNG -> parts that draw it (every LOD)
        var use = new Dictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lods)
            foreach (var m in Geometry(l.Index).Meshes.Where(x => x.Surface.Texture != null && x.UV != null))
            {
                if (!use.TryGetValue(m.Surface.Texture!.Path, out var s)) use[m.Surface.Texture.Path] = s = new SortedSet<string>(StringComparer.Ordinal);
                int sep = m.Name.IndexOf(" :: ", StringComparison.Ordinal);
                s.Add(PartKey(sep > 0 ? m.Name[..sep] : m.Name));
            }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<TextureEntry>();
        foreach (var t in car.Textures.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileNameWithoutExtension(t.Png), unique = name;
            for (int i = 2; !names.Add(unique); i++) unique = $"{name}_{i}";
            string png = t.Png;
            list.Add(new TextureEntry
            {
                Name = unique, Width = t.Width, Height = t.Height, Format = "XTX -> PNG",
                Info = t.Name,
                State = use.ContainsKey(png) ? "used" : "not drawn (no diffuse slot of a drawn mesh)",
                UsedBy = use.TryGetValue(png, out var s) ? string.Join(" ", s) : "-",
                Pixels = () => File.Exists(png) ? new CarTexture(png).Rgba : null,
            });
        }
        return list;
    }

    /// <summary>The old DETTAGLI panel (archive, counts, warnings) + materials with shader and a handedness check line.</summary>
    public IReadOnlyList<string> Report(int lod)
    {
        var r = new List<string> { $"bff: {car.Archive}: {car.Parts.Count} parts, LODs {string.Join(",", car.Lods)}, {car.Materials.Count} materials, {car.Textures.Count} textures" };
        var g = Geometry(lod);
        string Side(string suffix)
        {
            var ps = g.Meshes.Where(m => PartKey(m.Name.Split(" :: ")[0]).EndsWith(suffix, StringComparison.OrdinalIgnoreCase)).SelectMany(m => m.Positions).ToList();
            if (ps.Count == 0) return $"{suffix} -";
            var c = ps.Aggregate(Vector3.Zero, (a, b) => a + b) / ps.Count;
            return FormattableString.Invariant($"{suffix} centre ({c.X:0.00}, {c.Y:0.00}, {c.Z:0.00})");
        }
        r.Add($"sides (car's left must be +X, front +Z): {Side("_LF")}, {Side("_RF")}, {Side("_LR")}, {Side("_RR")}");
        foreach (var m in car.Materials.Values.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
            r.Add($"  material {m.Name}: shader {m.Shader ?? "?"}{(m.Textures.TryGetValue("diffuseTexture", out var d) ? ", diffuse " + d : "")}");
        foreach (var w in car.Warnings) r.Add("  warning: " + w);
        return r;
    }

    public void Dispose() { }
}
