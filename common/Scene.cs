using System.Numerics;

namespace Analysis3D;

// The neutral scene every game adapter produces. The common code (renderer, tree, exporters, headless) only ever sees
// this. Conventions (PORTING.md): metres, Y up, right-handed, car front towards +Z where the game allows it;
// UV in image space (u right, v DOWN: (0,0) = first pixel of the first row of Texture.Rgba); triangle lists with
// counter-clockwise front faces when the source tells (the renderer and the exporters are two-sided anyway).

/// <summary>How a material blends. Cutout = alpha test against Material.AlphaCutoff; Blend = alpha blending (glass,
/// decals); Additive = added to what is behind (lamps, glows; exported as BLEND with a note).</summary>
public enum AlphaMode { Opaque, Cutout, Blend, Additive }

/// <summary>A texture of the scene: RGBA8 pixels, top row first. <see cref="Name"/> is the stable file name without
/// extension used by every exporter (OBJ PNG, FBX TGA, glb image name); within one export (one set of options) the
/// same Name must mean the same pixels (a variant, e.g. opaque vs blended, gets its own Name). When an option changes the
/// pixels, return a new SceneTexture object (the GPU cache is by reference).</summary>
public sealed class SceneTexture
{
    public required string Name { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required byte[] Rgba { get; init; }

    /// <summary>True when at least one pixel is not fully opaque.</summary>
    public bool HasAlpha => hasAlpha ??= ComputeHasAlpha();
    bool? hasAlpha;
    bool ComputeHasAlpha()
    {
        for (int i = 3; i < Rgba.Length; i += 4) if (Rgba[i] != 255) return true;
        return false;
    }
}

/// <summary>Material of a mesh. Share one instance between the meshes that use the same game material.</summary>
public sealed class SceneMaterial
{
    /// <summary>Game material name, unique within the car (exports use "&lt;part&gt;_&lt;Name&gt;").</summary>
    public required string Name { get; init; }

    /// <summary>Colour factor: multiplies the texture (glTF baseColorFactor). Without a texture it is the colour.
    /// Alpha below 1 makes a Blend material see-through without a texture alpha.</summary>
    public Vector4 BaseColor { get; init; } = Vector4.One;

    public SceneTexture? Texture { get; init; }
    public AlphaMode Alpha { get; init; } = AlphaMode.Opaque;
    public float AlphaCutoff { get; init; } = 0.5f;

    /// <summary>Preview hints (also written to the glb): 0..1. A clear-coated body is about metallic 0, roughness 0.2;
    /// chrome metallic 1, roughness 0.1; rubber/plastic roughness 0.8.</summary>
    public float Metallic { get; init; }
    public float Roughness { get; init; } = 0.6f;

    /// <summary>Decal sheet over paint (GT/TDU rule of the old renderer A): the texture is laid OVER BaseColor by its alpha
    /// instead of multiplying it, for opaque materials. Exporters cannot express this and write the texture as it is.</summary>
    public bool TextureOverColor { get; init; }

    /// <summary>Free text about the game material (written as a comment in the MTL, shown in reports).</summary>
    public string? Note { get; init; }
}

/// <summary>One drawable piece with one material: indexed triangle list.</summary>
public sealed class SceneMesh
{
    /// <summary>Name within the part (usually the material name). Hide key = Part.Key + ":" + Name.</summary>
    public required string Name { get; init; }
    public required Vector3[] Positions { get; init; }
    public required Vector3[] Normals { get; init; }
    /// <summary>Image-space UV (v down). Null = no UV.</summary>
    public Vector2[]? Uvs { get; init; }
    /// <summary>Optional per-vertex colour, used as baked occlusion (View > Vertex occlusion): rgb multiplies the colour,
    /// softened (lerp 0.8). Null = none.</summary>
    public Vector4[]? Colors { get; init; }
    /// <summary>Triangle list, 3 indices per triangle.</summary>
    public required int[] Indices { get; init; }
    public required SceneMaterial Material { get; init; }
    public bool HiddenByDefault { get; init; }

    public int TriangleCount => Indices.Length / 3;
}

/// <summary>A named part (what the tree shows with a check box and the OBJ writes as one object).</summary>
public sealed class ScenePart
{
    /// <summary>Name written to the exports (OBJ o/g, FBX/glb node).</summary>
    public required string Name { get; init; }
    /// <summary>Visibility key: should stay the same for "the same part" in other LODs and other cars (e.g. "wheel_FL"
    /// while Name is "lod1_wheel_FL"), so ticks survive LOD and car changes. Defaults to Name.</summary>
    public string Key { get => key ?? Name; init => key = value; }
    string? key;
    public List<SceneMesh> Meshes { get; } = new();
    public bool HiddenByDefault { get; init; }
    /// <summary>The part's own axes and origin in the scene (hub, hinge, column): the origin it gets when exported on its own.</summary>
    public Matrix4x4? Frame { get; init; }

    public string MeshKey(SceneMesh m) => Key + ":" + m.Name;
    public int TriangleCount => Meshes.Sum(m => m.TriangleCount);
}

/// <summary>A grouping node (no geometry of its own): e.g. GT model/group, PGR wheel_FL, TDU node path.</summary>
public sealed class SceneNode
{
    public required string Name { get; init; }
    /// <summary>True: the group is one thing (a wheel: rim + tyre) and goes into one file when the parts are exported separately.</summary>
    public bool Piece { get; init; }
    public Matrix4x4? Frame { get; init; }
    public List<SceneNode> Children { get; } = new();
    public List<ScenePart> Parts { get; } = new();

    public IEnumerable<ScenePart> AllParts() => Parts.Concat(Children.SelectMany(c => c.AllParts()));
}

/// <summary>What one LOD of a car looks like. Root is not exported as a node: the exporters write
/// car &gt; lod&lt;N&gt; &gt; (Root's children and parts).</summary>
public sealed class Scene
{
    public required int Lod { get; init; }
    public SceneNode Root { get; init; } = new() { Name = "root" };

    public IEnumerable<ScenePart> AllParts() => Root.AllParts();
    public IEnumerable<SceneMesh> AllMeshes() => AllParts().SelectMany(p => p.Meshes);
    public bool HasVertexColors => AllMeshes().Any(m => m.Colors != null);
    public int TriangleCount => AllParts().Sum(p => p.TriangleCount);
}

/// <summary>Which parts/meshes are drawn and exported. Keys not set explicitly follow HiddenByDefault.
/// Kept by the shell across LOD and car changes (keys are matched by name).</summary>
public sealed class Visibility
{
    readonly Dictionary<string, bool> state = new(StringComparer.Ordinal);

    public bool IsShown(ScenePart p) => state.TryGetValue(p.Key, out bool v) ? v : !p.HiddenByDefault;
    public bool IsShown(ScenePart p, SceneMesh m) => IsShown(p) && (state.TryGetValue(p.MeshKey(m), out bool v) ? v : !m.HiddenByDefault);
    /// <summary>The mesh's own tick (what its tree check box shows), whatever its part is.</summary>
    public bool IsTicked(ScenePart p, SceneMesh m) => state.TryGetValue(p.MeshKey(m), out bool v) ? v : !m.HiddenByDefault;
    public void Set(string key, bool shown) => state[key] = shown;
    public void Reset() => state.Clear();
    public void ResetMeshes() { foreach (var k in state.Keys.Where(k => k.Contains(':')).ToList()) state.Remove(k); }

    public int ShownTriangles(Scene s) => s.AllParts().Sum(p => p.Meshes.Where(m => IsShown(p, m)).Sum(m => m.TriangleCount));
}
