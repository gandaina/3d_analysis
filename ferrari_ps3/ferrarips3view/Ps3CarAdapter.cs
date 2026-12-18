using System.Numerics;
using Analysis3D;
using Ps3FerrariStudio;

namespace FerrariPs3View;

/// <summary>
/// One PS3 car as a neutral scene: Ps3Car (the old decoder) reads the &lt;CAR&gt;_BODY_0 bank (meshes placed by their
/// model matrices), the rims (_ALLOY_0, moved back to the hub and mirrored on X for the other side) and the brakes
/// (_BRAKES_0) at the Wheel1..4 attachments, materials and textures (decoded once to PNG in cache\&lt;car&gt; beside the exe).
/// LOD: only the full model (LOD 0): the _X banks (lower LODs) and the upgrade rims (&lt;CAR&gt;1_ALLOY) are not decoded,
/// as before. Parts: one ScenePart per Ps3Car mesh (LOD0_UPG0_body, "Wheel1 LOD0_..."), one mesh per primitive.
/// AXES: see <see cref="Mirror"/>.
/// Materials (old Ps3Car.Surface): glass (material name glass/window or mesh name Glass) = Blend (colour alpha 0.35
/// without a texture alpha, 0.999 with one); textured "alpha" materials with texture alpha = Cutout (0.5); the rest
/// Opaque; untextured materials take the average vertex colour (tyres: dark rubber, a preview choice); body* metal 0.5
/// rough 0.25, chrome/alloy 0.9/0.15, glass rough 0.05, other 0.05/0.55.
/// </summary>
sealed class Ps3CarAdapter : ICar
{
    /// <summary>
    /// The old Ps3Car output is drawn as it is: right-handed, Y up, front +Z, the car's left at +X = the common
    /// convention, no mirror (unlike the Xbox 360 game, the PS3 data is not mirrored by its decoder and needs none).
    /// Proof: _check\ferrari_ps3\458_badge.png (rear horse faces left, "FERRARI" lettering reads left to right) and
    /// 458_side_badge.png (the "SF" shield reads correctly); the front is at +Z (rear view at --yaw 180).
    /// Units: game units (metres by the car sizes, 458 about 2.3 x 1.2 x 4.5).
    /// </summary>
    const bool Mirror = false;

    readonly Ps3Car car;
    readonly CarGeometry geo;
    readonly Dictionary<CarMaterial, SceneMaterial> materials = new();
    readonly HashSet<string> materialNames = new(StringComparer.Ordinal);
    readonly Dictionary<string, SceneTexture> textures = new(StringComparer.OrdinalIgnoreCase);
    List<TextureEntry>? textureList;

    public string Name { get; }
    public IReadOnlyList<LodInfo> Lods { get; }
    public IReadOnlyList<CarOption> Options => Array.Empty<CarOption>();

    public Ps3CarAdapter(Ps3FerrariArchive archive, string carName)
    {
        lock (Ps3Game.DecodeLock)
        {
            car = new Ps3Car(archive, carName);
            geo = car.Build();
        }
        Name = car.Name;
        Lods = [new LodInfo(0, $"LOD 0 ({geo.TriangleCount:N0} tris)")];
    }

    public void SetOption(int option, int value) { }

    public Scene BuildScene(int lod)
    {
        var scene = new Scene { Lod = 0 };
        var parts = new Dictionary<string, ScenePart>(StringComparer.Ordinal);
        foreach (var m in geo.Meshes)
        {
            // CarMesh name = "<mesh> :: <material>" (Ps3Car.Build, one per primitive)
            int sep = m.Name.IndexOf(" :: ", StringComparison.Ordinal);
            string partName = sep > 0 ? m.Name[..sep] : m.Name;
            if (!parts.TryGetValue(partName, out var part))
            {
                parts[partName] = part = new ScenePart { Name = partName };
                scene.Root.Parts.Add(part);
            }
            var mat = Material(m);
            string unique = mat.Name;
            for (int i = 2; part.Meshes.Any(x => x.Name == unique); i++) unique = $"{mat.Name}#{i}";
            part.Meshes.Add(new SceneMesh { Name = unique, Positions = m.Positions, Normals = m.Normals, Uvs = m.UV, Indices = m.Indices, Material = mat });
        }
        return scene;
    }

    /// <summary>The old CarPreview draw rule: Cutout when CarMaterial.Cutout, Blend when its colour alpha is below 1,
    /// Opaque otherwise; the texture only on a mesh with UVs. One SceneMaterial per distinct look (an untextured game
    /// material gets its colour from each primitive's vertex colours, so one name can have several colours: _2, _3...).</summary>
    SceneMaterial Material(CarMesh m)
    {
        var cm = m.Surface;
        bool textured = cm.Texture != null && m.UV != null;
        var key = textured ? cm : cm with { Texture = null };
        if (materials.TryGetValue(key, out var sm)) return sm;
        string unique = cm.Name;
        for (int i = 2; !materialNames.Add(unique); i++) unique = $"{cm.Name}_{i}";
        sm = new SceneMaterial
        {
            Name = unique,
            BaseColor = cm.Color,
            Texture = textured ? Texture(cm.Texture!) : null,
            Alpha = cm.Cutout ? AlphaMode.Cutout : cm.Color.W < 1 ? AlphaMode.Blend : AlphaMode.Opaque,
            AlphaCutoff = 0.5f,   // old renderer: clip(base.a - 0.5)
            Metallic = cm.Metallic,
            Roughness = cm.Roughness,
            Note = $"ARC3 material {cm.Name}, texture {(cm.Texture != null ? Path.GetFileNameWithoutExtension(cm.Texture.Path) : "none: average vertex colour")}" +
                   (cm.Texture != null && !textured ? " (mesh without UV: not drawn)" : ""),
        };
        return materials[key] = sm;
    }

    SceneTexture Texture(CarTexture t)
    {
        if (textures.TryGetValue(t.Path, out var st)) return st;
        return textures[t.Path] = new SceneTexture { Name = Path.GetFileNameWithoutExtension(t.Path), Width = t.Width, Height = t.Height, Rgba = t.Rgba };
    }

    /// <summary>Every texture the car's materials point at (Ps3Car.Textures, filled while building), unhandled GCM
    /// formats included (not decodable).</summary>
    public IReadOnlyList<TextureEntry> Textures => textureList ??= BuildTextures();

    List<TextureEntry> BuildTextures()
    {
        var use = new Dictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in geo.Meshes.Where(x => x.Surface.Texture != null && x.UV != null))
        {
            if (!use.TryGetValue(m.Surface.Texture!.Path, out var s)) use[m.Surface.Texture.Path] = s = new SortedSet<string>(StringComparer.Ordinal);
            int sep = m.Name.IndexOf(" :: ", StringComparison.Ordinal);
            s.Add(sep > 0 ? m.Name[..sep] : m.Name);
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<TextureEntry>();
        foreach (var t in car.Textures.DistinctBy(t => t.Name).OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileNameWithoutExtension(t.Name), unique = name;
            for (int i = 2; !names.Add(unique); i++) unique = $"{name}_{i}";
            string? png = t.Png;
            list.Add(new TextureEntry
            {
                Name = unique, Width = t.Width, Height = t.Height, Format = t.Format,
                Info = t.Name,
                State = png == null ? "format not handled" : png != null && use.ContainsKey(png) ? "used" : "not drawn",
                UsedBy = png != null && use.TryGetValue(png, out var s) ? string.Join(" ", s) : "-",
                Pixels = () => png != null && File.Exists(png) ? new CarTexture(png).Rgba : null,
            });
        }
        return list;
    }

    /// <summary>The old details panel: banks, counts, warnings.</summary>
    public IReadOnlyList<string> Report(int lod)
    {
        var r = new List<string>
        {
            $"ps3: banks {string.Join(", ", car.Banks.Select(b => b.Name))}",
            $"ps3: {geo.Meshes.Count} primitives, {geo.TriangleCount} triangles, {car.Textures.DistinctBy(t => t.Name).Count()} textures",
        };
        foreach (var (mesh, t, _) in car.Meshes.Where(x => x.Mesh.StartsWith("Wheel", StringComparison.OrdinalIgnoreCase)).DistinctBy(x => x.Mesh.Split(' ')[0]))
            r.Add(FormattableString.Invariant($"  {mesh.Split(' ')[0]} hub at ({t.Translation.X:0.00}, {t.Translation.Y:0.00}, {t.Translation.Z:0.00})"));
        foreach (var w in car.Warnings) r.Add("  warning: " + w);
        return r;
    }

    public void Dispose() { }
}
