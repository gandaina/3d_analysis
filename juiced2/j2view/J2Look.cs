using System.Numerics;
using Analysis3D;
using Juiced2;

namespace J2View;

/// <summary>Game meshes, materials and textures turned into the viewer's: shared by the cars and the single pieces of shared.jfs.</summary>
sealed class J2Look(CarFiles files)
{
    const float Cm = 0.01f;
    public const string TyreMaterial = "toyo_tyre";

    readonly Dictionary<string, SceneMaterial> materials = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, SceneTexture?> textures = new(StringComparer.OrdinalIgnoreCase);
    Vector3 paint = new(0.5f), rimColour = Vector3.One;
    public Vector3 Paint { get => paint; set { paint = value; materials.Clear(); } }
    public Vector3 RimColour { get => rimColour; set { rimColour = value; materials.Clear(); } }

    /// <summary>Adds a mesh as a part, one scene mesh per material. Returns false when it is empty.</summary>
    public bool Part(SceneNode to, string name, string key, J2Mesh mesh, Matrix4x4 world, bool hidden = false)
    {
        var part = new ScenePart { Name = name, Key = key, HiddenByDefault = hidden, Frame = Frame(world) };
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sub in mesh.Subs)
        {
            if (sub.Indices.Length == 0) continue;
            string n = sub.Material; for (int i = 2; !used.Add(n); i++) n = sub.Material + "_" + i;
            part.Meshes.Add(Convert(sub, n, world));
        }
        if (part.Meshes.Count > 0) to.Parts.Add(part);
        return part.Meshes.Count > 0;
    }

    /// <summary>A wheel as one piece: the rim scaled to the tyre size (as modelled without one) and the tyre.</summary>
    public void Wheel(SceneNode to, string key, string rimName, J2Mesh rim, TyreSize? size, TyreProfile? profile, Matrix4x4 place)
    {
        var one = new SceneNode { Name = key, Piece = true, Frame = Frame(place) }; to.Children.Add(one);
        bool own = rim.Subs.Any(x => x.Material.Contains("tyre", StringComparison.OrdinalIgnoreCase));
        if (size is { } z && profile != null)
        {
            var k = profile.RimScale(z); rim = Scaled(rim, new(k.X, k.Y, k.Y));   // all rims are modelled at one size
        }
        Part(one, rimName, key, rim, place);
        if (size is { } s && profile != null && !own)
            Part(one, $"{key}_TYRE_{s.ToString().Replace('/', '-')}", key + "_TYRE", new J2Mesh { Subs = new[] { profile.Build(s, TyreMaterial) } }, place);
    }

    /// <summary>A node's axes in the scene (X mirrored, metres).</summary>
    public static Matrix4x4 Frame(Matrix4x4 w)
    {
        var m = Matrix4x4.CreateScale(-1, 1, 1); var f = m * w * m;
        f.Translation *= Cm; return f;
    }

    static J2Mesh Scaled(J2Mesh m, Vector3 k) => new()
    {
        Subs = m.Subs.Select(x => new J2SubMesh { Material = x.Material, Positions = Array.ConvertAll(x.Positions, p => p * k), Normals = Array.ConvertAll(x.Normals, n => n / k), Uv0 = x.Uv0, Uv1 = x.Uv1, Indices = x.Indices }).ToArray(),
    };

    /// <summary>Tread and lettering exist only as a normal map (TOYO2_SKIN_NM_NEW): turned into a rubber sheet, grooves dark on the tread
    /// and edges light on the side walls, so every export has them too.</summary>
    SceneTexture? TyreSheet(string? bump)
    {
        if (bump == null) return null;
        if (textures.TryGetValue(bump + "|rubber", out var done)) return done;
        SceneTexture? t = null;
        if (files.Texture(bump) is { } src)
        {
            var n = src.Decode(); var px = new byte[n.Length];
            for (int i = 0; i < n.Length; i += 4)
            {
                float x = n[i] / 127.5f - 1, y = n[i + 1] / 127.5f - 1, slope = MathF.Min(MathF.Sqrt(x * x + y * y), 1), u = (i / 4 % src.Width + 0.5f) / src.Width;
                float c = u is > 0.17f and < 0.81f ? 50 * (1 - 0.75f * slope) : 44 + 70 * slope;
                px[i] = px[i + 1] = px[i + 2] = (byte)c; px[i + 3] = 255;
            }
            t = new SceneTexture { Name = "toyo_tyre_rubber", Width = src.Width, Height = src.Height, Rgba = px };
        }
        return textures[bump + "|rubber"] = t;
    }

    public SceneMesh Convert(J2SubMesh m, string name, Matrix4x4 world)
    {
        static Vector3 Mirror(Vector3 v) => new(-v.X, v.Y, v.Z);
        var idx = new int[m.Indices.Length];
        for (int i = 0; i < idx.Length; i += 3) { idx[i] = m.Indices[i]; idx[i + 1] = m.Indices[i + 2]; idx[i + 2] = m.Indices[i + 1]; }
        return new SceneMesh
        {
            Name = name, Indices = idx, Uvs = m.Uv0, Material = Material(m.Material),
            Positions = Array.ConvertAll(m.Positions, p => Mirror(Vector3.Transform(p, world)) * Cm),
            Normals = Array.ConvertAll(m.Normals, n => { var v = Mirror(Vector3.TransformNormal(n, world)); float l = v.Length(); return l > 1e-6f ? v / l : Vector3.UnitY; }),
            // BACKFACED_POLY repeats the panel from the inside (same vertices, turned winding); NO_* = what shows when the piece is knocked off
            HiddenByDefault = m.Material.ToUpperInvariant() is "BACKFACED_POLY" or "NO_BUMPERS" or "NO_SSKIRTS" or "NO_LIGHTS",
        };
    }

    SceneTexture? Texture(string name, string? opacity)
    {
        string key = opacity == null ? name : name + "|" + opacity;
        if (textures.TryGetValue(key, out var t)) return t;
        if (files.Texture(name) is { } src)
        {
            var px = src.Decode(); string suffix = "";
            if (opacity == null) { for (int i = 3; i < px.Length; i += 4) px[i] = 255; }
            else
            {
                suffix = "_alpha";
                if (!opacity.Equals(name, StringComparison.OrdinalIgnoreCase) && files.Texture(opacity) is { } o)
                {
                    var a = o.Decode(); suffix = "_" + opacity;
                    for (int y = 0; y < src.Height; y++) for (int x = 0; x < src.Width; x++) px[(y * src.Width + x) * 4 + 3] = a[(y * o.Height / src.Height * o.Width + x * o.Width / src.Width) * 4 + 3];
                }
            }
            t = new SceneTexture { Name = name.ToLowerInvariant() + suffix.ToLowerInvariant(), Width = src.Width, Height = src.Height, Rgba = px };
        }
        return textures[key] = t;
    }

    /// <summary>.pmd -> preview material, by the game's effect name. The colour1/colour2 in the files of the "car" effects are
    /// place-holders (the game sets the paint at run time): those take the paint picked.</summary>
    SceneMaterial Material(string name)
    {
        if (materials.TryGetValue(name, out var done)) return done;
        var p = files.Material(name);
        string fx = p?.Effect.ToLowerInvariant() ?? "", up = name.ToUpperInvariant();
        string? baseTex = p?.Get("baseTexture"), opacity = p?.Get("opacityTexture");
        string note = p == null ? "no .pmd" : $"effect {p.Effect}, base {baseTex ?? "-"}, opacity {opacity ?? "-"}";
        Vector4 V(Vector3 c, float a = 1) => new(c, a);
        SceneMaterial m;
        bool painted = baseTex == null || baseTex.Equals("alpha", StringComparison.OrdinalIgnoreCase) || up.EndsWith("_BODY");   // a real sheet (MINI_MISC) keeps its own colours
        if (painted && fx is ("car" or "carplastic" or "cargpr" or "carlicenced"))
            m = up.Contains("CARBON") ? new() { Name = name, BaseColor = V(new(0.07f)), Roughness = 0.25f, Note = note + " (carbon)" }
              : up == "BACKFACED_POLY" ? new() { Name = name, BaseColor = V(new(0.03f)), Roughness = 0.9f, Note = note }
              : new() { Name = name, BaseColor = V(Paint), Roughness = 0.2f, Note = note + " (paint)" };
        else if (fx == "carglass")
            m = new() { Name = name, BaseColor = V(new(0.02f), up.Contains("DRK") ? 0.85f : 0.45f), Alpha = AlphaMode.Blend, Roughness = 0.08f, Note = note };
        else if (fx == "xray")
            m = new() { Name = name, BaseColor = V(new(0.45f, 0.65f, 0.85f)), Roughness = 0.4f, Note = note };
        else if (fx == "tyre")
            {
            var t = TyreSheet(p?.Get("bumpTexture"));
            m = new() { Name = name, Texture = t, BaseColor = V(t == null ? new(0.18f) : Vector3.One), Roughness = 0.8f, Note = note + ", tread from " + (p?.Get("bumpTexture") ?? "-") };
        }
        else
        {
            bool flat = opacity == null || opacity.Equals("no_alpha", StringComparison.OrdinalIgnoreCase), clear = opacity != null && opacity.Equals("alpha", StringComparison.OrdinalIgnoreCase);
            float reflect = Math.Max(p?.Float("maxReflect", 0) ?? 0, 0);
            if (fx == "simple_no_z") // lamp covers: only their reflection shows
                m = new() { Name = name, BaseColor = V(new(0.9f), 0.12f), Alpha = AlphaMode.Blend, Roughness = 0.08f, Note = note };
            else
            {
                var t = baseTex == null ? null : Texture(baseTex, flat || clear ? null : opacity);
                bool glow = fx == "luminous" && !flat, chrome = reflect >= 0.9f;
                var c = t != null ? (chrome && baseTex!.StartsWith("BLACK", StringComparison.OrdinalIgnoreCase) ? new Vector3(0.8f) : Vector3.One) : p?.Color("colour1") ?? new(up == "PLASTIC" ? 0.06f : 0.4f);
                if (fx == "wheel" && up.StartsWith("WHEEL")) c *= RimColour;
                m = new()
                {
                    Name = name, Texture = chrome && c != Vector3.One ? null : t, BaseColor = V(c), Alpha = glow ? AlphaMode.Additive : t is { HasAlpha: true } ? AlphaMode.Cutout : AlphaMode.Opaque,
                    Metallic = chrome ? 1 : 0, Roughness = chrome ? 0.1f : fx == "wheel" ? 0.35f : Math.Clamp(0.8f - reflect, 0.2f, 0.8f), Note = note,
                };
            }
        }
        return materials[name] = m;
    }

    public List<TextureEntry> Textures(Scene scene)
    {
        var use = new SortedDictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in scene.AllMeshes().Select(m => m.Material.Name).Distinct())
            if (files.Material(n) is { } p)
                foreach (var slot in new[] { "baseTexture", "opacityTexture", "lumTexture", "specTexture", "bumpTexture", "detailTexture", "detailNormalTexture", "lightTexture" })
                    if (p.Get(slot) is { } t) { if (!use.TryGetValue(t, out var set)) use[t] = set = new(); set.Add($"{n}.{slot.Replace("Texture", "")}"); }
        var r = new List<TextureEntry>();
        foreach (var (n, by) in use)
        {
            var t = files.Texture(n);
            r.Add(new TextureEntry { Name = n, Width = t?.Width ?? 0, Height = t?.Height ?? 0, Format = t?.Format ?? "-", State = t == null ? "not in the game's archives" : "decoded", UsedBy = string.Join(" ", by), Pixels = () => files.Texture(n)?.Decode() });
        }
        return r;
    }

}
