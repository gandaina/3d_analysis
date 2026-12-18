using System.Drawing;
using System.Numerics;
using Analysis3D;
using GTFormats.Mdl3;
using GTFormats.SpecDb;
using GTFormats.Txs3;

namespace GtView;

/// <summary>
/// One GT5 / GT6 car (or wheel, wing part, single file) as neutral scenes. A car is several MDL3 files (hq body, race
/// body, cockpit, wheels): every file's every LOD level is one LOD of the shell, index = file * 10 + level
/// (hq body lod0-9, race body lod10-19, cockpit lod20..., wheels after), so the standard export (all LODs) writes the
/// whole car as the old "Export the whole car" did (hq, race, cockpit, wheels, all levels), and the window shows one file
/// at a time as the old viewer did. Pickers: the GT6 paint (database colours, swatches) and the switches of the command
/// streams (op5 state switches, op54 custom parts), one picker per switch name over all the files that have it.
/// </summary>
sealed class GtCar : ICar
{
    public const int LodStride = 10;

    readonly GtSpec spec;
    readonly List<GtModel> models = [];
    readonly List<string> loadNotes = [];
    readonly List<LodInfo> lods = [];
    readonly List<CarOption> options = [];
    // per option: the paint, or the (file, selector) pairs it sets
    readonly List<List<(GtModel model, Mdl3Selector sel)>?> targets = [];
    readonly List<(string Name, Vector3 Color)> paints = [];
    int paintOption = -1;
    List<TextureEntry>? textures;

    public string Name { get; }
    public IReadOnlyList<LodInfo> Lods => lods;
    public IReadOnlyList<CarOption> Options => options;

    public GtCar(GtSpec spec)
    {
        this.spec = spec;
        Name = spec.CarName;
        foreach (var f in spec.Files)
        {
            try
            {
                var m = new GtModel(f.Path, f.Label, f.Key);
                if (!m.HasShapes) { loadNotes.Add($"{f.Label}: no shapes in {f.Path} (GT5: the cockpit is in the hq body)"); continue; }
                int mi = models.Count;
                models.Add(m);
                int n = Math.Min(m.LodCount, LodStride);
                if (m.LodCount > LodStride) loadNotes.Add($"{f.Label}: {m.LodCount} LOD levels, the first {LodStride} kept");
                for (int l = 0; l < n; l++)
                    lods.Add(new LodInfo(mi * LodStride + l, $"{f.Label} LOD{l}" + (n == 1 ? "" : l == 0 ? " (most detail)" : l == n - 1 ? " (least detail)" : "")));
            }
            catch (Exception e) { loadNotes.Add($"{f.Label}: cannot open {f.Path}: {e.Message} (MDL3 files of the old versions 1-4 are not read)"); }
        }
        if (lods.Count == 0) lods.Add(new LodInfo(0, spec.Kind == "txs3" ? "texture file (no model)" : "no model"));
        LoadPaints();
        BuildSwitches();
    }

    // ------------------------------------------------------------------ pickers

    /// <summary>
    /// GT6 paints (old ViewerDocument.LoadPaints, ROADMAP 13): the database colours of the car (VARIATION.ColorChip),
    /// the default one (MainColor) first selected. Only for files with `_CLR_VARI_` materials.
    /// </summary>
    void LoadPaints()
    {
        try
        {
            var first = models.FirstOrDefault(m => m.TextureSet.VariationCount > 0);
            if (first == null || CarCatalog.FromModelPath(first.Path) is not { } car) return;
            string? carDir = Mdl3TextureSet.CarFolder(Path.GetFullPath(first.Path));
            if (carDir == null || CarCatalog.FindGt6SpecDb(Path.GetDirectoryName(carDir)!) is not { } f) return;
            using var db = Gt6SpecDb.Open(f);
            var (list, main) = db.Paints(long.Parse(car.Code));
            foreach (var p in list) paints.Add((p.Name.Length > 0 ? p.Name : $"colour {paints.Count + 1}", new Vector3(p.R, p.G, p.B) / 255f));
            if (paints.Count == 0) return;
            paintOption = options.Count;
            options.Add(new CarOption
            {
                Name = "Paint colour",
                Values = [.. list.Select((p, i) => new OptionValue($"{i + 1}. {paints[i].Name} ({p.R:X2} {p.G:X2} {p.B:X2})", Color.FromArgb(p.R, p.G, p.B)))],
            });
            targets.Add(null);
            ApplyPaint(Math.Clamp(main, 0, paints.Count - 1));
        }
        catch (Exception e) { paints.Clear(); loadNotes.Add("paints: " + e.Message); }
    }

    /// <summary>Paint i on every file that has colour variations: variation i when the file has one per colour, else 0
    /// (old ViewerDocument.SetPaint).</summary>
    void ApplyPaint(int i)
    {
        options[paintOption].Index = i;
        foreach (var m in models)
        {
            int v = m.TextureSet.VariationCount;
            if (v == 0) continue;
            m.TextureSet.SetPaint(v == paints.Count || i < v ? i : 0, paints[i].Color);
            m.ClearMaterials();
        }
    }

    /// <summary>One picker per switch name: the same switch in the hq and race bodies is one picker; a switch only some
    /// files have says which in brackets. Branch labels from Mdl3Scene (DAYTIME / NIGHT, *_ON / *_OFF, custom options).</summary>
    void BuildSwitches()
    {
        var byName = new Dictionary<string, List<(GtModel, Mdl3Selector)>>();
        var order = new List<string>();
        foreach (var m in models)
            foreach (var s in m.Scene.Selectors)
            {
                if (!byName.TryGetValue(s.Name, out var l)) { byName[s.Name] = l = []; order.Add(s.Name); }
                l.Add((m, s));
            }
        foreach (var name in order)
        {
            var l = byName[name];
            var widest = l.OrderByDescending(x => x.Item2.Branches).First().Item2;
            var files = l.Select(x => x.Item1.Label).Distinct().ToList();
            // the readable words first (the picker label column is narrow): "rear wing (custom_c0)", "DAYTIME / NIGHT (switch 7)"
            string shown = System.Text.RegularExpressions.Regex.Match(name, @"^(custom_\w+|switch \d+) \((.+)\)$") is { Success: true } x ? $"{x.Groups[2].Value} ({x.Groups[1].Value})" : name;
            string label = models.Count > 1 && files.Count < models.Count ? $"{shown} [{string.Join(", ", files)}]" : shown;
            var values = Enumerable.Range(0, widest.Branches).Select(b => new OptionValue(b < widest.Options.Length ? widest.Options[b] : $"{b}")).ToList();
            if (values.Count == 0) continue;
            options.Add(new CarOption { Name = label, Values = values, Index = Math.Clamp(widest.Default, 0, values.Count - 1) });
            targets.Add(l);
        }
    }

    public void SetOption(int option, int value)
    {
        if (option < 0 || option >= options.Count) return;
        value = Math.Clamp(value, 0, options[option].Values.Count - 1);
        if (option == paintOption) { ApplyPaint(value); return; }
        options[option].Index = value;
        foreach (var (m, s) in targets[option]!) m.State[s.Id] = Math.Min(value, Math.Max(0, s.Branches - 1));
    }

    // ------------------------------------------------------------------ scenes

    public Scene BuildScene(int lod)
    {
        var scene = new Scene { Lod = lod };
        int mi = lod / LodStride, level = lod % LodStride;
        if (mi < models.Count)
        {
            var m = models[mi];
            scene.Root.Children.Add(m.BuildNode(level, $"{m.Key}_lod{level}"));
        }
        return scene;
    }

    // ------------------------------------------------------------------ textures

    public IReadOnlyList<TextureEntry> Textures => textures ??= BuildTextures();

    List<TextureEntry> BuildTextures()
    {
        var list = new List<TextureEntry>();
        // the car's thumbnail (the old car list showed it next to the list)
        if (spec.Thumbnail != null && File.Exists(spec.Thumbnail))
        {
            byte[]? px = null; int w = 0, h = 0;
            try { px = Txs3Image.DecodeFile(File.ReadAllBytes(spec.Thumbnail), out w, out h); } catch { }
            var thumbPx = px;
            list.Add(new TextureEntry { Name = "thumbnail_" + GtModel.Safe(Path.GetFileName(spec.Thumbnail)), Width = w, Height = h, Format = "TXS3", Info = spec.Thumbnail, State = px == null ? "not decodable" : "decoded", UsedBy = "car list thumbnail", Pixels = () => thumbPx });
        }
        if (spec.Kind == "txs3")
            AddSet(list, new Mdl3TextureSet(File.ReadAllBytes(spec.Files[0].Path)), "txs3", Path.GetFileName(spec.Files[0].Path), null);
        foreach (var m in models) AddSet(list, m.TextureSet, m.Key, m.Label, m);
        return list;
    }

    static void AddSet(List<TextureEntry> list, Mdl3TextureSet set, string key, string label, GtModel? m)
    {
        foreach (var e in set.Entries)
        {
            var entry = e;
            string name = m != null ? m.TextureName(e.Image) : $"{key}_{e.Image:D3}";
            string where = e.SharedFrom != null ? "shared from " + e.SharedFrom : string.Join(", ", e.Where);
            list.Add(new TextureEntry
            {
                Name = name,
                Width = e.Record.Width,
                Height = e.Record.Height,
                Format = e.FormatText,
                Info = $"{label}, image {e.Image}" + (e.Names.Count > 0 ? ", " + string.Join(" ", e.Names) : "") + (where.Length > 0 ? $" ({where})" : ""),
                State = e.Record.Offset != 0 || e.Where.Count > 0 ? "in the file" : "pixels not found",
                UsedBy = e.Users.Count == 0 ? "-" : string.Join(" ", e.Users.Select(u => $"{u.MaterialName}:{u.Sampler}").Distinct().Take(8)),
                Pixels = () =>
                {
                    if (m != null) return m.Pixels(entry.Image)?.rgba;
                    try { return set.Decode(entry.Image); } catch { return null; }
                },
            });
        }
    }

    // ------------------------------------------------------------------ report

    public IReadOnlyList<string> Report(int lod)
    {
        var r = new List<string> { spec.Describe() };
        r.AddRange(loadNotes);
        r.Add("files: " + string.Join("; ", models.Select(m => $"{m.Label} {m.LodCount} level(s) {Path.GetFileName(Path.GetDirectoryName(m.Path))}\\{Path.GetFileName(m.Path)}")));
        int mi = lod / LodStride;
        if (mi < models.Count)
        {
            var m = models[mi];
            r.AddRange(m.Scene.Notes.Take(5).Select(n => $"{m.Label}: {n}"));
            r.AddRange(m.Failures(lod % LodStride).Take(10).Select(f => $"{m.Label} not decoded: {f}"));
        }
        return r;
    }

    public void Dispose() { }
}
