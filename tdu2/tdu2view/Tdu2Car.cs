using System.Drawing;
using System.Numerics;
using Analysis3D;
using Tdu2;
using Material = Tdu2.Material;
using Node = Analysis3D.SceneNode;
using Scene = Analysis3D.Scene;

namespace Tdu2View;

/// <summary>
/// One TDU2 car: body (.3dg/.3dd) + rims (vehicules/rim/&lt;make&gt;/&lt;car&gt;_f_NN) + tyres (common tire.3dg, size picked from
/// the rim) + interior (&lt;car&gt;_i.3dg), opened by the decoder's CarLoader exactly as the old viewer (tdu2view_old\TduDoc.cs).
///
/// What is drawn and with which material = the old viewer and exporters (decoder LookRules + TduDoc.DrawItems:106-120):
/// - left out (never drawn nor exported): empty prims, billboard sprites (layout 0x4008, police light bars: every corner at
///   the centre), tyre ambient-occlusion discs (DETAIL ...AMBOC), tyre T_F_* caps (speed-blur disc) = LookRules.Skip;
/// - hidden by default (ticked off, not exported until ticked): position-only helper boxes (decl 0101 0009; the old
///   "Helpers" switch) and caustics / light projections (every prim "Caustics*"; old viewer hid them at the start);
/// - convertible roofs are skinned: the decoder gives the rest pose = roof closed (no bone is applied);
/// - glass (label glass / wnd* / vitre) = Blend, 0.35 alpha when its texture has no alpha (or no texture);
///   caustics = Additive; a texture with alpha (some pixel &lt; 250) = Cutout at 0.4; else Opaque;
///   colour = LookRules.Color (paint variant for the paint shader, rubber floor for tyres, RAMPCLR1 / colour 0), white
///   under a texture (the old shader drew the texture's own colour; old FBX/glb wrote white too);
///   roughness = 1 - 0.8 x gloss, gloss = material colour [8] clamped 0.08..1 (0.3 without material), chrome/mirror 1.
/// - vertex colours (ARGB, 0 = none) are the baked occlusion (View > Vertex occlusion).
///
/// LODs: 0 = high (every node outside a *_MR / BODY*_LR branch), 1 = *_MR branch, 2 = BODY*_LR branch (CarModel.LodOf);
/// the interior goes with LOD 0 only, its LOD 0 meshes only (as the old exporters).
///
/// Axes: the decoder's world positions as they are (node world matrices applied), metres, Y up, front +Z, +X = the
/// car's left, NOT mirrored. Proof: --shot close-ups of the RS6 plate / badges read correctly and the steering wheel
/// is on the left of this left-hand-drive car (NOTES_PORT.md). UVs are image space (v down) as the decoder gives them.
///
/// Hierarchy (exports: car &gt; lod&lt;N&gt; &gt; ...): the game's node path (BODY_HR &gt; BUMP_F_HR ..., rims and tyres under
/// their RIM_xx / TIRE_xx node, interior under INTERIOR), one part per placed mesh (instance name), one mesh per prim
/// (named by its material label), as the old FBX/glb (SceneExport: one null per path level, one mesh per prim).
/// </summary>
sealed class Tdu2Car : ICar
{
    readonly GameIndex gi;
    readonly GameEntry entry;
    readonly List<GameEntry> rims;
    readonly GameEntry? interiorEntry;
    readonly List<Material> paints = new();
    readonly List<CarOption> options = new();
    readonly int rimOpt, paintOpt, interiorOpt = -1;
    CarModel car = null!;
    CarModel? interior;
    List<LodInfo> lods = new();

    readonly Dictionary<int, Scene> scenes = new();
    readonly Dictionary<(CarLook, string, string), SceneMaterial> materials = new();
    readonly HashSet<string> materialNames = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, SceneTexture?> textures = new();          // by game path: kept across option changes
    readonly Dictionary<string, string> textureNames = new(StringComparer.OrdinalIgnoreCase);   // file name -> game path
    List<TextureEntry>? textureList;

    public string Name { get; }
    public IReadOnlyList<LodInfo> Lods => lods;
    public IReadOnlyList<CarOption> Options => options;

    public Tdu2Car(GameIndex gi, GameEntry car3dg)
    {
        this.gi = gi;
        entry = car3dg;
        Name = Path.GetFileNameWithoutExtension(car3dg.Short);
        rims = CarLoader.Rims(gi, car3dg);
        string iShort = car3dg.Short.Replace(".3dg", "_i.3dg");
        interiorEntry = gi.Entries.FirstOrDefault(e => e.Short == iShort) is { } ie && gi.Sibling(ie, ".3dd") != null ? ie : null;
        string cShort = car3dg.Short.Replace(".3dg", "_color.2dm");
        if (gi.Entries.FirstOrDefault(e => e.Short == cShort) is { } ce)
            try { paints.AddRange(Mat2dm.Load(gi.Read(ce)).Materials.Where(LookRules.IsPaint)); } catch { }

        rimOpt = options.Count;
        options.Add(new CarOption
        {
            Name = "Rim",
            Values = rims.Count > 0 ? rims.Select(r => new OptionValue(Path.GetFileNameWithoutExtension(r.Short))).ToList() : new List<OptionValue> { new("none found") },
        });
        paintOpt = options.Count;
        options.Add(new CarOption
        {
            Name = "Paint",
            Values = new[] { new OptionValue("model default") }.Concat(paints.Select(p => new OptionValue(p.Label, Swatch(LookRules.PaintColor(p))))).ToList(),
        });
        if (interiorEntry != null)
        {
            interiorOpt = options.Count;
            options.Add(new CarOption { Name = "Interior", Values = new List<OptionValue> { new("on (_i model)"), new("off") } });   // old window: on
        }
        OpenBody();
        OpenInterior();
    }

    static Color Swatch(Vector3 c) => Color.FromArgb(To255(c.X), To255(c.Y), To255(c.Z));
    static int To255(float v) => (int)MathF.Round(Math.Clamp(v, 0, 1) * 255);

    Material? Paint => options[paintOpt].Index > 0 ? paints[options[paintOpt].Index - 1] : null;
    bool InteriorOn => interiorOpt >= 0 && options[interiorOpt].Index == 0;

    void OpenBody()
    {
        int r = options[rimOpt].Index;
        car = CarLoader.Open(gi, entry, rims.Count > r ? rims[r] : null);
        lods = new List<LodInfo>();
        string[] what = { "high", "medium", "low" };
        for (int l = 0; l < 3; l++)
        {
            int tris = car.Meshes.Where(m => m.Lod == l).Sum(m => Enumerable.Range(0, m.Geom.Prims.Count).Where(pi => !LookRules.Skip(m, pi)).Sum(pi => m.Geom.Prims[pi].Tris.Count));
            if (tris > 0) lods.Add(new LodInfo(l, $"LOD {l} ({what[l]})"));
        }
        if (lods.Count == 0) lods.Add(new LodInfo(0, "LOD 0 (empty)"));
    }

    void OpenInterior()
    {
        if (!InteriorOn || interior != null || interiorEntry == null) return;
        interior = CarLoader.Open(gi, interiorEntry, wheels: false);
        foreach (var m in interior.Meshes) { m.Source = "interior"; m.Path = "INTERIOR/" + m.Path; }
    }

    public void SetOption(int option, int value)
    {
        if (option < 0 || option >= options.Count) return;
        var o = options[option];
        value = Math.Clamp(value, 0, o.Values.Count - 1);
        if (o.Index == value) return;
        o.Index = value;
        if (option == rimOpt) OpenBody();
        if (option == interiorOpt) OpenInterior();
        scenes.Clear();
        materials.Clear(); materialNames.Clear();   // paint colours (and the names of materials) follow the options
        textureList = null;
    }

    IEnumerable<PlacedMesh> AllMeshes => InteriorOn && interior != null ? car.Meshes.Concat(interior.Meshes) : car.Meshes;

    /// <summary>The meshes of one LOD scene: the body LOD, the interior's LOD 0 meshes with LOD 0, helper boxes (-1) in
    /// every LOD (hidden by default; the interior's with LOD 0).</summary>
    IEnumerable<PlacedMesh> MeshesOf(int lod)
    {
        foreach (var m in car.Meshes) if (m.Lod == lod || m.Lod == -1) yield return m;
        if (lod == 0 && InteriorOn && interior != null)
            foreach (var m in interior.Meshes) if (m.Lod == 0 || m.Lod == -1) yield return m;
    }

    // ------------------------------------------------------------------ scene

    public Scene BuildScene(int lod)
    {
        if (scenes.TryGetValue(lod, out var s)) return s;
        s = new Scene { Lod = lod };
        var list = MeshesOf(lod).ToList();
        // a path level gets a node when other meshes hang below it; a mesh with children sits inside its own node
        var parents = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in list)
            for (int i = m.Path.IndexOf('/'); i > 0; i = m.Path.IndexOf('/', i + 1)) parents.Add(m.Path[..i]);
        var nodes = new Dictionary<string, Node>(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        Node NodeOf(string path)
        {
            if (path.Length == 0) return s.Root;
            if (nodes.TryGetValue(path, out var n)) return n;
            int i = path.LastIndexOf('/');
            var parent = NodeOf(i < 0 ? "" : path[..i]);
            n = new Node { Name = ObjExport.Clean(i < 0 ? path : path[(i + 1)..]) };
            parent.Children.Add(n);
            return nodes[path] = n;
        }
        foreach (var m in list)
        {
            var part = Part(m, keys);
            if (part == null) continue;
            int cut = m.Path.LastIndexOf('/');
            NodeOf(parents.Contains(m.Path) ? m.Path : cut < 0 ? "" : m.Path[..cut]).Parts.Add(part);
        }
        return scenes[lod] = s;
    }

    /// <summary>Visibility key: the node path without the LOD suffix of each level (BODY_HR / BODY_MR -> BODY), so ticks
    /// survive LOD changes; unique within the scene.</summary>
    static string KeyOf(string path)
    {
        var p = path.Split('/');
        for (int i = 0; i < p.Length; i++)
        {
            // names longer than 8 characters come out of the decoder's 8-byte names with a garbled first character and the
            // last one cut (BUMP_F_HR -> "?UMP_F_H"): there the LOD suffix is "_H" / "_M" / "_L"
            bool cut = p[i].Length > 0 && !(char.IsAsciiLetterOrDigit(p[i][0]) || p[i][0] == '_');
            foreach (var suf in cut ? new[] { "_HR", "_MR", "_LR", "_H", "_M", "_L" } : new[] { "_HR", "_MR", "_LR" })
                if (p[i].Length > suf.Length && p[i].EndsWith(suf, StringComparison.Ordinal)) { p[i] = p[i][..^suf.Length]; break; }
        }
        return string.Join("/", p);
    }

    ScenePart? Part(PlacedMesh m, HashSet<string> keys)
    {
        string key = KeyOf(m.Path);
        for (int k = 2; !keys.Add(key); k++) key = KeyOf(m.Path) + "#" + k;
        var part = new ScenePart { Name = ObjExport.Clean(m.Name), Key = key, HiddenByDefault = m.Lod == -1 || LookRules.IsCaustic(m) || LookRules.IsEffectV1(m) };
        var nm = Matrix4x4.Transpose(Matrix4x4.Invert(m.World, out var inv) ? inv : Matrix4x4.Identity);
        var meshNames = new HashSet<string>(StringComparer.Ordinal);
        for (int pi = 0; pi < m.Geom.Prims.Count; pi++)
        {
            var p = m.Geom.Prims[pi];
            if (p.Tris.Count == 0 || p.Sprite) continue;                       // police light sprites: left out
            bool helper = p.IsHelper;
            if (!helper && LookRules.Skip(m, pi)) continue;                     // AMBOC discs, tyre caps
            var mat = m.MaterialOf(pi);
            string label = LookRules.Label(m, pi);
            string mn = label;
            for (int k = 2; !meshNames.Add(mn); k++) mn = $"{label} ({k})";
            int n = p.Pos.Length / 3;
            var pos = new Vector3[n]; var nrm = new Vector3[n];
            var uv = p.Uv.Length > 0 ? new Vector2[n] : null;
            var col = p.Color.Length > 0 ? new Vector4[n] : null;
            for (int i = 0; i < n; i++)
            {
                pos[i] = CarModel.Transform(p.Pos[i * 3], p.Pos[i * 3 + 1], p.Pos[i * 3 + 2], m.World);
                var v = p.Normal.Length > i || p.NormalF != null ? Vector3.TransformNormal(p.NormalAt(i), nm) : Vector3.UnitY;
                nrm[i] = v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : Vector3.UnitY;
                if (uv != null) uv[i] = p.Uv[0].Length > i * 2 + 1 ? new Vector2(p.Uv[0][i * 2], p.Uv[0][i * 2 + 1]) : Vector2.Zero;
                if (col != null)
                {
                    uint c = p.Color.Length > i && p.Color[i] != 0 ? p.Color[i] : 0xFFFFFFFF;   // ARGB, 0 = none
                    col[i] = new Vector4((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, (c >> 24) / 255f);
                }
            }
            var idx = new int[p.Tris.Count * 3];
            for (int t = 0; t < p.Tris.Count; t++) { idx[t * 3] = p.Tris[t].A; idx[t * 3 + 1] = p.Tris[t].B; idx[t * 3 + 2] = p.Tris[t].C; }
            part.Meshes.Add(new SceneMesh
            {
                Name = mn, Positions = pos, Normals = nrm, Uvs = uv, Colors = col, Indices = idx,
                Material = MaterialOf(m, mat, label), HiddenByDefault = helper,
            });
        }
        return part.Meshes.Count > 0 ? part : null;
    }

    SceneMaterial MaterialOf(PlacedMesh m, Material? mat, string label)
    {
        var paint = Paint;
        string paintKey = LookRules.IsPaint(mat) ? paint?.Label ?? "" : "";
        var key = (m.Look, label, paintKey + "|" + m.Source);
        if (materials.TryGetValue(key, out var sm)) return sm;
        // names unique within the car (old SceneExport rule: body "Noir" and rim "Noir" differ -> "Noir_rim")
        string name = ObjExport.Clean(label);
        if (materialNames.Contains(name)) { string b = name + "_" + m.Source; name = b; for (int k = 2; materialNames.Contains(name); k++) name = b + k; }
        materialNames.Add(name);

        var tref = LookRules.Diffuse(m, mat);
        var tex = tref != null ? Texture(tref) : null;
        bool texAlpha = tex != null && Tex2db.HasAlpha(tex.Rgba);
        string low = (mat?.Label ?? "").ToLowerInvariant();
        var color = LookRules.Color(m, mat, paint);
        AlphaMode mode; float a = 1;
        if (LookRules.IsGlass(mat)) { mode = AlphaMode.Blend; if (!texAlpha) a = 0.35f; }
        else if (low.StartsWith("caustics")) mode = AlphaMode.Additive;
        else if (texAlpha) mode = AlphaMode.Cutout;
        else mode = AlphaMode.Opaque;
        float gloss = mat != null ? Math.Clamp(mat.Colors[8], 0.08f, 1f) : 0.3f;
        bool chrome = low.Contains("chrome") || low.Contains("mirror");
        if (chrome) gloss = 1;
        var c = tex != null ? Vector3.One : color;
        float cutoff = 0.4f;
        if (mat is { V1: true })
        {
            // TDU1 keeps the real render state (Mat2dm.AddV1), so no guess from names or from the texture's alpha
            bool glow = mat.BlendDst == 2 || mat.BlendSrc == 5 && mat.BlendDst == 5;
            if (glow && mat.Diffuse?.Slot == "COLOR") mode = AlphaMode.Additive;
            else if (glow) { mode = AlphaMode.Blend; a = 0.12f; c = Vector3.One; tex = null; }   // lamp covers: only their reflection is added
            else if (mat.BlendSrc == 5 && mat.BlendDst == 6) { mode = AlphaMode.Blend; a = texAlpha ? 1 : LookRules.IsGlass(mat) ? 0.35f : 1; }
            else if (texAlpha && mat.AlphaRef >= 0x20) { mode = AlphaMode.Cutout; cutoff = mat.AlphaRef / 255f; }
            else if (tex == null && mat.AlphaRef >= 0x20 && mat.Slots.FirstOrDefault(s => s.Slot == "GLOSS" && s.TexKey != 0) is { } gs &&
                     m.Look.Texture(gs.TexKey) is { } gr && Texture(gr) is { } gt && Tex2db.HasAlpha(gt.Rgba))
            { mode = AlphaMode.Cutout; cutoff = mat.AlphaRef / 255f; tex = Masked(gt, color); c = Vector3.One; }   // no DETAIL: GLOSS carries the tested alpha
            else { mode = AlphaMode.Opaque; if (texAlpha) tex = Over(tex!, color); }              // DETAIL lies over the material's colour
        }
        return materials[key] = new SceneMaterial
        {
            Name = name,
            BaseColor = new Vector4(c, a),
            Texture = tex,
            Alpha = mode,
            AlphaCutoff = cutoff,
            Metallic = chrome ? 1 : 0,
            Roughness = 1 - 0.8f * gloss,
            Note = $"material {(mat == null ? "none" : mat.Name + " '" + mat.Label + "'")}, {m.Source}" +
                   (tref != null ? $", DETAIL {tref.Path}" + (tex == null ? " (not decodable)" : "") : "") +
                   (LookRules.IsPaint(mat) ? $", paint shader ({paint?.Label ?? "model default"})" : ""),
        };
    }

    /// <summary>A plain colour with the alpha of a texture.</summary>
    SceneTexture Masked(SceneTexture t, Vector3 c)
    {
        string name = $"{t.Name}_mask_{To255(c.X):x2}{To255(c.Y):x2}{To255(c.Z):x2}";
        if (textures.TryGetValue("mask|" + name, out var st) && st != null) return st;
        var px = new byte[t.Rgba.Length];
        for (int i = 0; i < px.Length; i += 4) { px[i] = (byte)To255(c.X); px[i + 1] = (byte)To255(c.Y); px[i + 2] = (byte)To255(c.Z); px[i + 3] = t.Rgba[i + 3]; }
        st = new SceneTexture { Name = name, Width = t.Width, Height = t.Height, Rgba = px };
        return textures["mask|" + name] = st;
    }

    /// <summary>The texture laid over a plain colour by its alpha (opaque result, its own name).</summary>
    SceneTexture Over(SceneTexture t, Vector3 c)
    {
        string name = $"{t.Name}_on_{To255(c.X):x2}{To255(c.Y):x2}{To255(c.Z):x2}";
        if (textures.TryGetValue("over|" + name, out var st) && st != null) return st;
        var px = new byte[t.Rgba.Length]; int[] b = { To255(c.X), To255(c.Y), To255(c.Z) };
        for (int i = 0; i < px.Length; i += 4) { int a = t.Rgba[i + 3]; for (int k = 0; k < 3; k++) px[i + k] = (byte)((t.Rgba[i + k] * a + b[k] * (255 - a)) / 255); px[i + 3] = 255; }
        st = new SceneTexture { Name = name, Width = t.Width, Height = t.Height, Rgba = px };
        return textures["over|" + name] = st;
    }

    /// <summary>Decoded diffuse texture by game path (null when the format is unknown). The name is the file name (the old
    /// exports' TGA/PNG name); another path with the same file name gets a suffix.</summary>
    SceneTexture? Texture(TexRef t)
    {
        if (textures.TryGetValue(t.Path, out var st)) return st;
        st = null;
        try
        {
            var tx = Tex2db.Parse(t.Load());
            if (tx.DecodeRgba() is { } px)
            {
                string name = ObjExport.Clean(t.Name);
                for (int k = 2; textureNames.TryGetValue(name, out var other) && other != t.Path; k++) name = ObjExport.Clean(t.Name) + "_" + k;
                textureNames[name] = t.Path;
                st = new SceneTexture { Name = name, Width = tx.Width, Height = tx.Height, Rgba = px };
            }
        }
        catch { }
        return textures[t.Path] = st;
    }

    // ------------------------------------------------------------------ textures tab

    /// <summary>Every texture referenced by a material slot of the car (body, rims, tyres, interior when on), as the old
    /// Textures tab (TduDoc.TextureList): slot, material, size, format, game path.</summary>
    public IReadOnlyList<TextureEntry> Textures => textureList ??= BuildTextures();

    List<TextureEntry> BuildTextures()
    {
        var r = new List<TextureEntry>();
        var seen = new HashSet<string>();
        foreach (var look in AllMeshes.Select(m => m.Look).Distinct())
            foreach (var mat in look.Mats?.Materials ?? new())
                foreach (var slot in mat.Slots.Where(s => s.TexKey != 0))
                {
                    if (look.Texture(slot.TexKey) is not { } t || !seen.Add(t.Path)) continue;
                    int w = 0, h = 0; string fmt = "", state;
                    Tex2db? tx = null;
                    try { tx = Tex2db.Parse(t.Load()); w = tx.Width; h = tx.Height; fmt = tx.Describe; state = tx.FormatName == null ? "format not decoded" : tx.IsCube ? "cube: face 0" : ""; }
                    catch (Exception ex) { state = "cannot read: " + ex.Message; }
                    var keep = tx;
                    r.Add(new TextureEntry
                    {
                        Name = textures.TryGetValue(t.Path, out var st) && st != null ? st.Name : ObjExport.Clean(t.Name),
                        Width = w, Height = h, Format = fmt, Info = $"{slot.Slot} {t.Path}", State = state, UsedBy = mat.Label,
                        Pixels = () => keep?.DecodeRgba(),
                    });
                }
        return r;
    }

    public IReadOnlyList<string> Report(int lod)
    {
        var all = MeshesOf(lod).ToList();
        int sprites = 0, skipped = 0, helpers = 0;
        foreach (var m in all)
            for (int pi = 0; pi < m.Geom.Prims.Count; pi++)
            {
                var p = m.Geom.Prims[pi];
                if (p.Tris.Count == 0) continue;
                if (p.Sprite) sprites++;
                else if (p.IsHelper) helpers++;
                else if (LookRules.Skip(m, pi)) skipped++;
            }
        return new[]
        {
            $"model {entry.Short}; rim {car.RimName}, tyre {car.TireName}; interior {(interiorEntry == null ? "none" : InteriorOn ? "on" : "off")}; {paints.Count} paints, paint {Paint?.Label ?? "model default"}",
            $"left out: {sprites} sprite prims (layout 0x4008), {skipped} AMBOC / tyre cap prims; hidden by default: {helpers} helper prims, {all.Count(LookRules.IsCaustic)} caustics meshes",
            $"decoder warnings {car.Warnings.Count + (interior?.Warnings.Count ?? 0)}: {string.Join("; ", car.Warnings.Concat(interior?.Warnings ?? new()).Take(5))}",
        };
    }

    public void Dispose() { }
}
