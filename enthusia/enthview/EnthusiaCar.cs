using System.Drawing;
using System.Numerics;
using System.Text;
using Analysis3D;

namespace EnthView;

/// <summary>
/// One Enthusia car as neutral scenes. Geometry = PcModel.BuildMeshes exactly as the enth OBJ export builds it
/// (extra-pass batches and degenerate triangles left out, shadow slot left out). Axes: the source is right-handed,
/// Y up, front +Z, +X = the car's LEFT, NOT mirrored (rear plate reads correctly unmirrored, NOTES.md 2026-11-22):
/// nothing to convert. Units are the game's (the Odyssey is about 2 x 1.6 x 5 units, i.e. metres).
/// </summary>
sealed class EnthusiaCar : ICar
{
    readonly string dir;
    readonly PcModel model;
    readonly List<(byte r, byte g, byte b, string name)> paints;
    readonly List<LodInfo> lods = new();
    readonly List<CarOption> options = new();
    readonly Dictionary<int, PcModel.MeshSet> sets = new();
    readonly Dictionary<int, SceneMaterial> materials = new();   // per game material, for the current paint
    List<TextureEntry>? textures;

    public string Name { get; }
    public IReadOnlyList<LodInfo> Lods => lods;
    public IReadOnlyList<CarOption> Options => options;

    public EnthusiaCar(string carDir)
    {
        dir = carDir;
        Name = Path.GetFileName(carDir.TrimEnd('\\', '/'));
        model = PcModel.Open(Path.Combine(carDir, "000.pc"));
        paints = PcModel.ReadPaints(carDir);
        // LOD N = slots N*16 .. N*16+14 (the 16th slot, the shadow plane, is left out as by the export)
        for (int l = 0; l * 16 < model.NodeCount; l++)
        {
            var (a0, a1) = Range(l);
            if (model.Nodes.Any(n => n.Index >= a0 && n.Index <= a1))
                lods.Add(new LodInfo(l, $"LOD {l} (slots {a0}-{a1}, {Set(l).TriCount} tris)"));
        }
        if (lods.Count == 0) lods.Add(new LodInfo(0, "LOD 0 (empty)"));
        if (paints.Count > 0)
        {
            options.Add(new CarOption
            {
                Name = "Paint",
                Values = paints.Select((p, i) => new OptionValue($"{i + 1}. {(p.name.Length > 0 ? p.name : "colour")} ({p.r:X2} {p.g:X2} {p.b:X2})", Color.FromArgb(p.r, p.g, p.b))).ToList(),
            });
            ApplyPaint(0);
        }
    }

    public static (int a0, int a1) Range(int lod) => (lod * 16, lod * 16 + 14);

    PcModel.MeshSet Set(int l)
    {
        if (!sets.TryGetValue(l, out var s)) { var (a0, a1) = Range(l); sets[l] = s = model.BuildMeshes(a0, a1); }
        return s;
    }

    void ApplyPaint(int i)
    {
        model.Paint = paints[i];
        model.PaintIndex = i;
        options[0].Index = i;
        materials.Clear();   // painted textures (paint layer 0) change: new SceneTexture objects
    }

    public void SetOption(int option, int value)
    {
        if (option == 0 && paints.Count > 0) ApplyPaint(Math.Clamp(value, 0, paints.Count - 1));
    }

    /// <summary>The look of a game material (rules of the old enthview CarDoc.Look / FlatColor):
    /// w28 bit 0x1000 off, or paint layer 0 = opaque (texture alpha there is a reflection mask, MaterialImage makes it 255);
    /// ALPHA register 0x48 = additive (lamps); other blending ones = blend (glass, decals, badges).
    /// Paint layer 0 = body colour: texture x colour / 0x80 (MaterialImage), or the flat colour when the texture is runtime.
    /// TBP 3FFF (runtime texture, not in the file) = flat grey 0.7.</summary>
    SceneMaterial Material(int mi)
    {
        if (materials.TryGetValue(mi, out var m)) return m;
        var (ti, paint, areg, blend) = model.MaterialInfo(mi);
        var img = model.MaterialImage(mi);
        var flat = model.FlatImage(mi);
        AlphaMode mode = !blend || paint == 0 ? AlphaMode.Opaque : areg == 0x48 ? AlphaMode.Additive : AlphaMode.Blend;
        string texNote = ti < 0 ? "no texture" : img != null ? $"texture t{ti:D2}" : flat != null ? $"texture t{ti:D2} not in the file, body colour" : $"texture t{ti:D2} loaded at runtime from a shared file (tyre/env/plate), grey";
        var color = img != null ? Vector4.One : flat != null ? new Vector4(flat.Rgba[0] / 255f, flat.Rgba[1] / 255f, flat.Rgba[2] / 255f, 1) : new Vector4(0.7f, 0.7f, 0.7f, 1);
        m = new SceneMaterial
        {
            Name = $"m{mi:D3}",
            BaseColor = color,
            Texture = img == null ? null : new SceneTexture { Name = $"t{ti:D2}{img.Value.suffix}", Width = img.Value.img.W, Height = img.Value.img.H, Rgba = img.Value.img.Rgba },
            Alpha = mode,
            // gloss of the old viewer: body colour 1 (clear coat), other opaque 0.3, blend 0.5, additive 0
            Metallic = 0,
            Roughness = mode switch { AlphaMode.Additive => 1f, AlphaMode.Blend => 0.25f, _ => paint == 0 ? 0.22f : 0.6f },
            Note = $"game material {mi}, {texNote}, paint layer {(paint == 0xFF ? "-" : paint.ToString())}, ALPHA {areg:X2}, blend {(blend ? "on" : "off")}",
        };
        return materials[mi] = m;
    }

    public Scene BuildScene(int lod)
    {
        var scene = new Scene { Lod = lod };
        foreach (var part in Set(lod).Parts)
        {
            // key = slot name without the lodN_ prefix: ticks survive LOD changes (old enthview: slot within the LOD)
            string key = part.Name.StartsWith("lod") && part.Name.IndexOf('_') is int u and > 0 ? part.Name[(u + 1)..] : part.Name;
            var sp = new ScenePart { Name = part.Name, Key = key };
            foreach (var (mat, tris) in Groups(part)) sp.Meshes.Add(Mesh(mat, tris));
            scene.Root.Parts.Add(sp);
        }
        return scene;
    }

    /// <summary>Material groups of a part in first-use order.</summary>
    static List<(int mat, List<PcModel.Tri> tris)> Groups(PcModel.Part p)
    {
        var r = new List<(int, List<PcModel.Tri>)>();
        foreach (var t in p.Tris)
        {
            int i = r.FindIndex(x => x.Item1 == t.Material);
            if (i < 0) { r.Add((t.Material, new List<PcModel.Tri>())); i = r.Count - 1; }
            r[i].Item2.Add(t);
        }
        return r;
    }

    /// <summary>Indexed mesh of one material group: corners in Tri.Ord order (the export's winding), vertices welded on
    /// exact (position, normal, uv). Tri.T is image-space UV (v down) already.</summary>
    SceneMesh Mesh(int mat, List<PcModel.Tri> tris)
    {
        // bit-exact key: Vector3 equality merges -0 and +0, the OBJ text does not (would weld 2 vertices fewer than enth)
        var index = new Dictionary<(Vector3, Vector3, Vector2), int>(new BitwiseKey());
        var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>();
        var idx = new int[tris.Count * 3];
        int k = 0;
        foreach (var t in tris)
            foreach (int o in t.Ord)
            {
                var key = (t.P[o], t.N[o], t.T[o]);
                if (!index.TryGetValue(key, out int i)) { i = pos.Count; index[key] = i; pos.Add(t.P[o]); nrm.Add(t.N[o]); uv.Add(t.T[o]); }
                idx[k++] = i;
            }
        return new SceneMesh { Name = $"m{mat:D3}", Positions = pos.ToArray(), Normals = nrm.ToArray(), Uvs = uv.ToArray(), Indices = idx, Material = Material(mat) };
    }

    sealed class BitwiseKey : IEqualityComparer<(Vector3 p, Vector3 n, Vector2 t)>
    {
        static int B(float f) => BitConverter.SingleToInt32Bits(f);
        public bool Equals((Vector3 p, Vector3 n, Vector2 t) a, (Vector3 p, Vector3 n, Vector2 t) b) =>
            B(a.p.X) == B(b.p.X) && B(a.p.Y) == B(b.p.Y) && B(a.p.Z) == B(b.p.Z) && B(a.n.X) == B(b.n.X) && B(a.n.Y) == B(b.n.Y) && B(a.n.Z) == B(b.n.Z) && B(a.t.X) == B(b.t.X) && B(a.t.Y) == B(b.t.Y);
        public int GetHashCode((Vector3 p, Vector3 n, Vector2 t) k) => HashCode.Combine(B(k.p.X), B(k.p.Y), B(k.p.Z), B(k.n.X), B(k.n.Y), B(k.n.Z), B(k.t.X), B(k.t.Y));
    }

    /// <summary>The GS02 texture table, decoded on demand (Gs02.Decode, base -1 = the group base from the header).</summary>
    public IReadOnlyList<TextureEntry> Textures => textures ??= BuildTextures();

    List<TextureEntry> BuildTextures()
    {
        var list = new List<TextureEntry>();
        var m = model;
        if (m.GeomEnd + 4 > m.B.Length || Encoding.ASCII.GetString(m.B, m.GeomEnd, 4) != "GS02") return list;
        var g2 = new Gs02(m.B, m.GeomEnd);
        var mem = g2.LoadMemory();
        // texture -> parts that use it (all LODs)
        var use = new Dictionary<int, SortedSet<string>>();
        foreach (var l in lods)
            foreach (var p in Set(l.Index).Parts)
                foreach (int mat in p.Tris.Select(t => t.Material).Distinct())
                {
                    int ti = m.MaterialTexture(mat);
                    if (!use.TryGetValue(ti, out var s)) use[ti] = s = new SortedSet<string>();
                    s.Add(p.Name.Replace("lod", "L"));
                }
        var cache = new Dictionary<int, byte[]?>();
        foreach (var t in g2.Texs)
        {
            var tex = t;
            string state = t.Tbp == 0x3FFF ? "runtime (TBP 3FFF, not in the file)" : g2.IsRuntimeBuffer(t) ? "runtime buffer (paint)" : "decoded";
            list.Add(new TextureEntry
            {
                Name = $"t{t.Index:D2}", Width = t.W, Height = t.H,
                Format = t.Bpp switch { 4 => "4-bit", 8 => "8-bit", 32 => "32-bit", _ => $"psm {t.Psm:X2}" },
                Info = $"TBP {(t.Tbp == 0x3FFF ? "3FFF" : t.Tbp.ToString("X"))} CLUT {Gs02.ClutCbp(t, m.B):X}",
                State = state,
                UsedBy = use.TryGetValue(t.Index, out var s) ? string.Join(" ", s) : "-",
                Pixels = () => cache.TryGetValue(tex.Index, out var px) ? px : cache[tex.Index] = g2.Decode(tex, mem, -1, 0),
            });
        }
        return list;
    }

    public IReadOnlyList<string> Report(int lod)
    {
        var s = Set(lod);
        return [$"enth: {s.Passes} extra-pass batches and {s.Dropped} degenerate triangles left out (as the export); colour file entries {paints.Count}"];
    }

    public void Dispose() { }
}
