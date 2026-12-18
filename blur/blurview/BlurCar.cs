using System.Buffers.Binary;
using Analysis3D;
using BlurViewer;

namespace BlurView;

/// <summary>
/// One BLUR car as neutral scenes. Geometry = BlurGeometry.OpenWithWheels(model).GetLod(n) exactly as the old viewer
/// drew and exported it: element matrices applied, rims of the wheels\ model placed on the e_wheel_* elements (the
/// motion-blur disc left out), one part per mesh record (the old PARTI list).
/// Axes: the game is left-handed (front +Z, the parts named "left" and the left-hand-drive steering wheel at -X); the
/// decoder (BlurGeometry.BuildLod) already mirrors X once and aligns the winding with the stored normals, so its output
/// is right-handed, Y up, front +Z, the car's left at +X = the common convention: nothing to convert here.
/// Proof: _check\blur\audi_rear_close.png, the rear plate "2GAT123" / "California" reads left to right (PORTING.md).
/// Units: game units (metres by the car sizes: audi_s3_stock is about 1.8 x 1.4 x 4.2).
/// Materials = CarMaterials (the old preview look): textures chosen by ROLE (shader family + parameter + parts: disc,
/// plate, glass/alpha, livery over paint, tyre wall/tread by normals, the car's own colour atlas by UV seams and
/// coverage); cut-out for the "alpha" family with a map, blend when the colour alpha is below 1 (glass), opaque otherwise.
/// </summary>
sealed class BlurCar : ICar
{
    readonly BlurGeometry source;
    readonly Dictionary<int, CarGeometry> geo = new();
    readonly List<LodInfo> lods = new();
    readonly List<string> notes = new();
    readonly Dictionary<(CarMaterial, bool), SceneMaterial> materials = new();
    readonly HashSet<string> materialNames = new(StringComparer.Ordinal);
    readonly Dictionary<string, SceneTexture> textures = new(StringComparer.OrdinalIgnoreCase);   // by PNG path
    readonly HashSet<string> textureNames = new(StringComparer.OrdinalIgnoreCase);
    readonly string? wheelName;
    List<TextureEntry>? textureList;

    public string Name { get; }
    public IReadOnlyList<LodInfo> Lods => lods;
    public IReadOnlyList<CarOption> Options => Array.Empty<CarOption>();

    public BlurCar(string modelPath, string name)
    {
        Name = name;
        lock (BlurGame.DecodeLock)
        {
            source = BlurGeometry.OpenWithWheels(modelPath);
            wheelName = source.Wheel != null ? FindWheelName(modelPath, name) : null;
            // the old LOD combo always offered LOD 0-3 and showed an error for a LOD that does not decode: here only
            // the LODs that decode with triangles are listed, the others are noted in the report
            for (int l = 0; l < 4; l++)
            {
                try
                {
                    var g = source.GetLod(l);
                    if (g.TriangleCount == 0) { notes.Add($"LOD {l}: no triangles"); continue; }
                    geo[l] = g;
                    lods.Add(new LodInfo(l, $"LOD {l} ({g.TriangleCount:N0} tris)"));
                }
                catch (Exception ex) { notes.Add($"LOD {l} not available: {ex.Message}"); }
            }
        }
        if (lods.Count == 0) throw new InvalidDataException($"{name}: no LOD could be read ({string.Join("; ", notes)})");
    }

    static string? FindWheelName(string modelPath, string name)
    {
        string dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modelPath))!, "wheels");
        return Directory.Exists(dir) ? BlurGeometry.WheelModelName(name, Directory.GetFiles(dir, "*.model").Select(f => Path.GetFileNameWithoutExtension(f)!)) : null;
    }

    public void SetOption(int option, int value) { }

    public Scene BuildScene(int lod)
    {
        if (!geo.TryGetValue(lod, out var g)) g = geo[lods[0].Index];
        var scene = new Scene { Lod = lod };
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var m in g.Meshes)
        {
            // Name = the old part/mesh name (e_body_012, rim_FL_..._003): the running number differs between LODs, so the
            // key drops it and numbers the repeats of the same element instead (ticks survive a LOD change)
            string baseKey = StripNumber(m.Name);
            int k = seen[baseKey] = seen.GetValueOrDefault(baseKey) + 1;
            var part = new ScenePart { Name = m.Name, Key = k == 1 ? baseKey : $"{baseKey}#{k}" };
            var mat = Material(m);
            part.Meshes.Add(new SceneMesh { Name = mat.Name, Positions = m.Positions, Normals = m.Normals, Uvs = m.UV, Indices = m.Indices, Material = mat });
            scene.Root.Parts.Add(part);
        }
        return scene;
    }

    static string StripNumber(string n)
    {
        int u = n.LastIndexOf('_');
        return u > 0 && u < n.Length - 1 && n[(u + 1)..].All(char.IsDigit) ? n[..u] : n;
    }

    /// <summary>The old CarPreview draw rule: Cutout when CarMaterial.Cutout, Blend when its colour alpha is below 1,
    /// Opaque otherwise; the texture only on a mesh with UVs; colour, metal and roughness as CarMaterials set them.</summary>
    SceneMaterial Material(CarMesh m)
    {
        var cm = m.Surface;
        bool textured = cm.Texture != null && m.UV != null;
        if (materials.TryGetValue((cm, textured), out var sm)) return sm;
        string texName = cm.Texture != null ? Path.GetFileNameWithoutExtension(cm.Texture.Path) : "";
        string name = cm.Name + (texName.Length > 0 ? "_" + texName : "") + (cm.Texture != null && !textured ? "_nouv" : "");
        string unique = name;
        for (int i = 2; !materialNames.Add(unique); i++) unique = $"{name}_{i}";   // rim model materials may share an fx name
        sm = new SceneMaterial
        {
            Name = unique,
            BaseColor = cm.Color,
            Texture = textured ? Texture(cm.Texture!) : null,
            Alpha = cm.Cutout ? AlphaMode.Cutout : cm.Color.W < 1 ? AlphaMode.Blend : AlphaMode.Opaque,
            AlphaCutoff = 0.5f,   // old renderer: clip(base.a - 0.5)
            Metallic = cm.Metallic,
            Roughness = cm.Roughness,
            Note = $"BLUR shader {cm.Name}; colour map by role: {(texName.Length > 0 ? texName : "none")}" +
                   (cm.Texture != null && !textured ? " (mesh without UV: not drawn)" : "") + "; paint colour and glass are preview choices",
        };
        return materials[(cm, textured)] = sm;
    }

    SceneTexture Texture(CarTexture t)
    {
        if (textures.TryGetValue(t.Path, out var st)) return st;
        string name = Path.GetFileNameWithoutExtension(t.Path), unique = name;
        for (int i = 2; !textureNames.Add(unique); i++) unique = $"{name}_{i}";   // same file name in the car and rim caches
        return textures[t.Path] = new SceneTexture { Name = unique, Width = t.Width, Height = t.Height, Rgba = t.Rgba };
    }

    /// <summary>The decoded colour maps of the model (and of its rim model): the PNGs of the texture cache
    /// (texture-cache\&lt;sha256&gt;, decoded by BlurTextureDecoder in a child process), as the old TEXTURE tab.</summary>
    public IReadOnlyList<TextureEntry> Textures => textureList ??= BuildTextures();

    List<TextureEntry> BuildTextures()
    {
        var list = new List<TextureEntry>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // texture PNG path -> parts that draw it (all LODs)
        var use = new Dictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in geo.Values)
            foreach (var m in g.Meshes.Where(x => x.Surface.Texture != null && x.UV != null))
            {
                string p = m.Surface.Texture!.Path;
                // a livery is drawn baked over the paint colour (<livery>_paint.png beside it): count it for the livery
                if (p.EndsWith("_paint.png", StringComparison.OrdinalIgnoreCase)) p = p[..^"_paint.png".Length] + ".png";
                if (!use.TryGetValue(p, out var s)) use[p] = s = new SortedSet<string>(StringComparer.Ordinal);
                s.Add(StripNumber(m.Name));
            }
        void Add(string? folder, string from)
        {
            string marker = folder == null ? "" : Path.Combine(folder, "complete-v3.txt");
            if (folder == null || !File.Exists(marker)) return;
            foreach (var file in File.ReadAllLines(marker).Select(f => Path.Combine(folder, f)).Where(File.Exists).OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileNameWithoutExtension(file), unique = name;
                for (int i = 2; !names.Add(unique); i++) unique = $"{name}_{i}";
                var (w, h) = PngSize(file);
                string path = file;
                list.Add(new TextureEntry
                {
                    Name = unique, Width = w, Height = h, Format = "PNG (decoded)",
                    Info = $"{from}, {Path.GetFileName(folder)}",
                    State = use.ContainsKey(file) ? "used" : "not drawn",
                    UsedBy = use.TryGetValue(file, out var s) ? string.Join(" ", s) : "-",
                    Pixels = () => new CarTexture(path).Rgba,
                });
            }
        }
        lock (BlurGame.DecodeLock)
        {
            Add(source.Materials().CacheFolder, "car model");
            if (source.Wheel != null) Add(source.Wheel.Materials().CacheFolder, "rim model " + (wheelName ?? "?"));
        }
        return list;
    }

    static (int, int) PngSize(string png)
    {
        try
        {
            using var f = File.OpenRead(png);
            Span<byte> h = stackalloc byte[24];
            if (f.Read(h) == 24) return ((int)BinaryPrimitives.ReadUInt32BigEndian(h[16..]), (int)BinaryPrimitives.ReadUInt32BigEndian(h[20..]));
        }
        catch (IOException) { }
        return (0, 0);
    }

    /// <summary>The old DETTAGLI panel: counts, rim model and the slot -> texture choices of CarMaterials.</summary>
    public IReadOnlyList<string> Report(int lod)
    {
        var r = new List<string>();
        if (geo.TryGetValue(lod, out var g)) r.Add($"blur: LOD {lod}: {g.Meshes.Count} meshes, {g.TriangleCount} triangles; rims: {(source.Wheel != null ? "wheels\\" + (wheelName ?? "?") : "no rim model")}");
        r.AddRange(notes);
        r.Add("texture slots (shader role + parts; atlases chosen by UV seams and coverage):");
        string rep;
        lock (BlurGame.DecodeLock) rep = source.Materials().Report;
        r.AddRange(rep.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries).Select(l => "  " + l));
        return r;
    }

    public void Dispose() { }
}
