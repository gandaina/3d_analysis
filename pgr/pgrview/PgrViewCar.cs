using System.Numerics;
using Analysis3D;

namespace PgrView;

/// <summary>
/// One PGR3 / PGR4 car (.pak_hrd) as neutral scenes. Geometry = PgrScene.Build of the pgr4 decoder, the code the old
/// viewer (PgrDoc) and the old FBX / glTF export (PgrFbx.Export) used: one PgrMesh per draw record (= one game material)
/// of a part. LOD 0 = range A of the draw records, LOD 1 = range B.
///
/// Axes. Game data: +X = the car's left, Y up, -Z = the front (PartNames.Name): left-handed. PgrScene.Build mirrors it by
/// negating X (the old exports: right-handed, front towards -Z, the strip winding then matches the normals, P.ObjExport).
/// Here that result is also turned 180 degrees about Y (X and Z negated: a rotation, winding and handedness kept), so the
/// net conversion is "game Z negated": front +Z, the car's left +X, the PORTING.md convention (the default camera shows
/// the front-left). Exports are therefore the old ones turned round (same shape, same handedness). Proof: the rear
/// number plate / badges read correctly in a --shot close-up (pgr\NOTES_PORT.md).
/// Units: metres, scale per car from the car bounding box of the header (Geo.DetectScale; default 288 GTO scale when no
/// box fits, said in the report). UV = (u, v) / 320 as stored, image space (v down).
///
/// The decoder keeps the per-car scale and the PGR3/PGR4 draw-record tail in statics (Geo.Scale, Geo.Tail): Load and Build
/// run under one lock, and everything is decoded in the constructor (both LODs), so a car never reads them later.
/// </summary>
sealed class PgrViewCar : ICar
{
    static readonly object DecoderLock = new();

    readonly PgrCar car;
    readonly int tail;
    readonly List<PgrMesh>[] raw = new List<PgrMesh>[2];   // as decoded (LOD 0 / LOD 1)
    List<PgrMesh>? cleanLod1;
    readonly bool[] texAlpha;
    readonly Dictionary<int, SceneMaterial> materials = new();
    readonly Dictionary<int, SceneTexture> sceneTex = new();
    readonly List<LodInfo> lods = new();
    readonly List<CarOption> options = new();
    List<TextureEntry>? textures;

    public string Name { get; }
    public IReadOnlyList<LodInfo> Lods => lods;
    public IReadOnlyList<CarOption> Options => options;

    public const string Lod1Option = "LOD 1";

    public PgrViewCar(string path)
    {
        lock (DecoderLock)
        {
            car = PgrCar.Load(path);
            tail = Geo.Tail;
            for (int l = 0; l < 2; l++) raw[l] = PgrScene.Build(car, l);
        }
        Name = car.Name;
        // texture alpha as the old viewer judged it (a pixel below 250); only DXT5 textures are alpha-tested
        texAlpha = car.TexRgba.Select(px => { for (int i = 3; i < px.Length; i += 4) if (px[i] < 250) return true; return false; }).ToArray();
        for (int l = 0; l < 2; l++)
            if (raw[l].Count > 0) lods.Add(new LodInfo(l, $"LOD {l} ({(l == 0 ? "high" : "low")}, {raw[l].Sum(m => m.Tris.Length / 3)} tris)"));
        if (lods.Count == 0) lods.Add(new LodInfo(0, "LOD 0 (empty)"));
        if (raw[1].Count > 0)
            // The game's LOD 1 is a decimation that keeps LOD 0's normals and has 7-9% of its triangles wound against the rest
            // (PgrScene.CleanLowLod, lodcheck on 10 cars). The old window showed it cleaned, the old exports wrote it as stored:
            // cleaned is the default here (view and exports), the stored one is one pick away.
            options.Add(new CarOption
            {
                Name = Lod1Option,
                Values = [new OptionValue("cleaned (winding + crease normals)"), new OptionValue("as stored in the game")],
            });
    }

    bool RawLod1 => options.Count > 0 && options[0].Index == 1;

    public void SetOption(int option, int value)
    {
        if (option == 0 && options.Count > 0) options[0].Index = Math.Clamp(value, 0, 1);
    }

    List<PgrMesh> Meshes(int lod)
    {
        if (lod != 1) return raw[0];
        if (RawLod1) return raw[1];
        return cleanLod1 ??= raw[1].Select(PgrScene.CleanLowLod).ToList();
    }

    /// <summary>X and Z negated: see the class comment (game Z negated overall).</summary>
    static Vector3 Turn(Vector3 v) => new(-v.X, v.Y, -v.Z);

    public Scene BuildScene(int lod)
    {
        var scene = new Scene { Lod = lod };
        var nodes = new Dictionary<string, SceneNode>();
        var parts = new Dictionary<string, ScenePart>();
        // pieces of one (part, game material): draw records of the same material in a part become one mesh
        var pieces = new Dictionary<ScenePart, List<(int mat, List<PgrMesh> list)>>();
        foreach (var m in Meshes(lod))
        {
            // hierarchy of the old FBX / tree: [wheel_FL.. | lamp_overlays >] part > meshes (PgrFbx.GroupOf)
            string group = PgrFbx.GroupOf(m);
            var parent = scene.Root;
            if (group != "" && !nodes.TryGetValue(group, out parent!))
            {
                nodes[group] = parent = new SceneNode { Name = group };
                scene.Root.Children.Add(parent);
            }
            if (!parts.TryGetValue(m.Part, out var part))
            {
                // lamp overlays (PartNames.IsOverlay: parts 0x28-0x2B, lamp atlas lying on the body, additive in game) look like
                // smeared decals drawn plainly: unticked at the start, so neither drawn nor exported until ticked (the old OBJ
                // export put them in <car>_LODn_lights.obj, the old window hid its lamp_overlays node)
                parts[m.Part] = part = new ScenePart { Name = m.Part, HiddenByDefault = m.Overlay };
                parent.Parts.Add(part);
                pieces[part] = new();
            }
            var pl = pieces[part];
            int i = pl.FindIndex(x => x.mat == m.MatId);
            if (i < 0) pl.Add((m.MatId, new List<PgrMesh> { m })); else pl[i].list.Add(m);
        }
        foreach (var (part, pl) in pieces)
            foreach (var (mat, list) in pl)
                part.Meshes.Add(Mesh(mat, list));
        return scene;
    }

    SceneMesh Mesh(int mat, List<PgrMesh> list)
    {
        int nv = list.Sum(m => m.Pos.Length), ni = list.Sum(m => m.Tris.Length);
        var pos = new Vector3[nv]; var nrm = new Vector3[nv]; var uv = new Vector2[nv]; var idx = new int[ni];
        int v0 = 0, i0 = 0;
        foreach (var m in list)
        {
            for (int k = 0; k < m.Pos.Length; k++) { pos[v0 + k] = Turn(m.Pos[k]); nrm[v0 + k] = Turn(m.Nrm[k]); uv[v0 + k] = m.Uv[k]; }
            for (int k = 0; k < m.Tris.Length; k++) idx[i0 + k] = m.Tris[k] + v0;
            v0 += m.Pos.Length; i0 += m.Tris.Length;
        }
        return new SceneMesh { Name = list[0].Material, Positions = pos, Normals = nrm, Uvs = uv, Indices = idx, Material = Material(mat) };
    }

    SceneTexture Texture(int ti) => sceneTex.TryGetValue(ti, out var t) ? t : sceneTex[ti] = new SceneTexture
    {
        Name = Path.GetFileNameWithoutExtension(car.TexFiles[ti].file),
        Width = car.TexSize[ti].W, Height = car.TexSize[ti].H, Rgba = car.TexRgba[ti],
    };

    static Vector3 Rgb(uint argb) => new((argb >> 16 & 255) / 255f, (argb >> 8 & 255) / 255f, (argb & 255) / 255f);

    /// <summary>The look rules of the old viewer (PgrDoc.DrawItems) and of the old exports (PgrFbx / P.ObjExport):
    /// main colour texture = slot C for type 9 (lamp off), else A, else C (P.MainSlot); without one in the file the colour is
    /// col1; type 4 (glass) = blended, 0.4 see-through without a texture (the MTL's d 0.4); a DXT5 texture with alpha =
    /// alpha test 0.5; the rest opaque. Every item had gloss 1 in the old renderer: roughness 0.2, not metallic.</summary>
    SceneMaterial Material(int mi)
    {
        if (materials.TryGetValue(mi, out var sm)) return sm;
        var mat = car.Materials[mi];
        int ti = car.MainTex(mi);
        var tex = ti >= 0 && ti < car.TexRgba.Count ? Texture(ti) : null;
        var color = tex != null ? Vector4.One : new Vector4(Rgb(mat.Col1), 1);
        var mode = AlphaMode.Opaque;
        if (mat.Type == 4) { mode = AlphaMode.Blend; color.W = tex != null ? 1 : 0.4f; }
        else if (tex != null && texAlpha[ti] && car.TexFiles[ti].fmt == 7) mode = AlphaMode.Cutout;
        int main = P.MainSlot(mat);
        string texNote = tex != null ? $"texture {car.TexFiles[ti].file} (slot {main})"
            : main != 0 ? $"main texture slot {main} not in this file, colour {mat.Col1 & 0xFFFFFF:X6}" : $"no texture, colour {mat.Col1 & 0xFFFFFF:X6}";
        sm = new SceneMaterial
        {
            Name = car.MatNames.GetValueOrDefault(mi, $"m{mi}"),
            BaseColor = color,
            Texture = tex,
            Alpha = mode,
            AlphaCutoff = 0.5f,
            Metallic = 0,
            Roughness = 0.2f,
            Note = $"game material {mi}, type {mat.Type} ({PartNames.Class(mat.Type)}), flags {mat.Flags:X}, slots A {mat.A} B {mat.B} C {mat.C}, {texNote}",
        };
        return materials[mi] = sm;
    }

    public IReadOnlyList<TextureEntry> Textures => textures ??= BuildTextures();

    List<TextureEntry> BuildTextures()
    {
        // texture -> materials using it, by slot (A / C colour, B = DXN normal map; * = the main colour map that is drawn)
        var use = new Dictionary<int, List<string>>();
        foreach (var m in car.Materials)
        {
            if (!car.MatNames.TryGetValue(m.Index, out var mn)) continue;   // not used by any draw
            int main = P.MainSlot(m);
            foreach (var (slot, letter) in new[] { (m.A, "A"), (m.B, "B"), (m.C, "C") })
            {
                if (slot <= 0 || slot >= car.Slots.Length || car.Slots[slot] < 0) continue;
                int t = car.Slots[slot];
                if (!use.TryGetValue(t, out var l)) use[t] = l = new();
                l.Add($"{mn} ({letter}{(slot == main ? "*" : "")})");
            }
        }
        var list = new List<TextureEntry>();
        for (int i = 0; i < car.TexFiles.Count; i++)
        {
            int ti = i;
            var (file, fmt) = car.TexFiles[i];
            list.Add(new TextureEntry
            {
                Name = Path.GetFileNameWithoutExtension(file),
                Width = car.TexSize[i].W, Height = car.TexSize[i].H,
                Format = P.FmtName(fmt),
                Info = $"#{i:D2}, {car.TexTags[i]}{(texAlpha[i] ? ", alpha" : "")}",
                State = "decoded",
                UsedBy = use.TryGetValue(i, out var u) ? string.Join(", ", u.Distinct()) : "-",
                Pixels = () => car.TexRgba[ti],
            });
        }
        return list;
    }

    public IReadOnlyList<string> Report(int lod)
    {
        bool defScale = car.Scale == Geo.DefaultScale;
        int overlays = Meshes(lod).Where(m => m.Overlay).Select(m => m.Part).Distinct().Count();
        var r = new List<string>
        {
            $"pgr4: draw-record tail {tail} ({(tail == 4 ? "PGR3" : "PGR4")} layout), scale {car.Scale * 1000:0.######} mm/unit{(defScale ? " (DEFAULT: no car bounding box found in the header)" : " (car bounding box)")}",
            $"pgr4: {car.Materials.Count} game materials ({car.MatNames.Count} used), {car.TexFiles.Count} textures, {overlays} lamp overlay parts (hidden by default)",
        };
        if (lod == 1) r.Add($"pgr4: LOD 1 mesh {(RawLod1 ? "as stored in the game" : "cleaned (PgrScene.CleanLowLod)")}");
        return r;
    }

    public void Dispose() { }
}
