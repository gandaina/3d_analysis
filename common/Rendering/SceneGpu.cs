using System.Numerics;

namespace Analysis3D.Rendering;

/// <summary>GPU copies of scenes: one GpuMesh per SceneMesh, one GpuTexture per SceneTexture (shared by reference).
/// <see cref="Clear"/> when the car or an option changes.</summary>
public sealed class SceneGpu : IDisposable
{
    readonly Renderer renderer;
    readonly Dictionary<SceneMesh, GpuMesh> meshes = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<SceneTexture, GpuTexture> textures = new(ReferenceEqualityComparer.Instance);

    public SceneGpu(Renderer renderer) => this.renderer = renderer;

    GpuMesh Mesh(SceneMesh m)
    {
        if (meshes.TryGetValue(m, out var g)) return g;
        var v = new GpuVertex[m.Positions.Length];
        for (int i = 0; i < v.Length; i++)
            v[i] = new GpuVertex(m.Positions[i], i < m.Normals.Length ? m.Normals[i] : Vector3.UnitY,
                m.Uvs != null && i < m.Uvs.Length ? m.Uvs[i] : Vector2.Zero,
                m.Colors != null && i < m.Colors.Length ? m.Colors[i] : Vector4.One);
        return meshes[m] = renderer.CreateMesh(v, m.Indices, m.Colors != null);
    }

    GpuTexture? Texture(SceneTexture? t)
    {
        if (t == null || t.Width <= 0 || t.Height <= 0 || t.Rgba.Length < t.Width * t.Height * 4) return null;
        if (textures.TryGetValue(t, out var g)) return g;
        return textures[t] = renderer.CreateTexture(t.Rgba, t.Width, t.Height);
    }

    /// <summary>What to draw for a scene: the shown meshes, the selected key (part key or mesh key) highlighted, and the box
    /// of what is shown (a unit box when nothing is).</summary>
    public List<DrawItem> Items(Scene scene, Visibility vis, string? selected, out Vector3 min, out Vector3 max)
    {
        var r = new List<DrawItem>();
        min = new Vector3(float.MaxValue); max = new Vector3(float.MinValue);
        foreach (var p in scene.AllParts())
            foreach (var m in p.Meshes)
            {
                if (!vis.IsShown(p, m)) continue;
                var g = Mesh(m);
                var mat = m.Material;
                bool sel = selected != null && (selected == p.Key || selected == p.MeshKey(m));
                r.Add(new DrawItem(g, mat.BaseColor, Texture(mat.Texture), mat.Alpha, mat.AlphaCutoff, mat.Metallic, mat.Roughness, mat.TextureOverColor, sel));
                if (g.IndexCount > 0) { min = Vector3.Min(min, g.Min); max = Vector3.Max(max, g.Max); }
            }
        if (min.X > max.X) { min = -Vector3.One; max = Vector3.One; }
        return r;
    }

    /// <summary>Box of the meshes matching a key (part key or mesh key), shown or not; false when none.</summary>
    public static bool Bounds(Scene scene, Func<ScenePart, SceneMesh, bool> match, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue); max = new Vector3(float.MinValue);
        foreach (var p in scene.AllParts())
            foreach (var m in p.Meshes)
                if (match(p, m))
                    foreach (int i in m.Indices) { min = Vector3.Min(min, m.Positions[i]); max = Vector3.Max(max, m.Positions[i]); }
        return min.X <= max.X;
    }

    public void Clear()
    {
        foreach (var g in meshes.Values) g.Dispose();
        foreach (var t in textures.Values) t.Dispose();
        meshes.Clear(); textures.Clear();
    }

    public void Dispose() => Clear();
}
