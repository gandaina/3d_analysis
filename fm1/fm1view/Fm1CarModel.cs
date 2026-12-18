using System.Drawing;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Analysis3D;

namespace Fm1View;

/// <summary>
/// One FM1 .carbin (a car or a wheel) as an ICar. The rules are the old fm1studio's (fm1\fm1\*.cs, Fm1_CAB notes):
/// <list type="bullet">
/// <item>LODs: the Lod numbers of the subparts (1-5 on the cars; LOD1 is the best and the one fm1studio checked).
/// LodInfo.Index = that number, so the exports are &lt;car&gt;_lod1.obj... like fm1obj's car_lod1.obj.</item>
/// <item>Parts: the carbin parts that have subparts in the LOD, with Turn10's stored names (body_LOD1, hood_LOD1...;
/// the name is the same in every LOD, so it is the key). Part v1 stores no name: "Part", as fm1studio.</item>
/// <item>Meshes: one per subpart, named by the Turn10 material enum (Fm1Materials), triangles from the strip with the
/// even/odd rule of fm1studio (Fm1Car.Triangles(strip, false)).</item>
/// <item>Textures: livery0hi.xpr (clean atlas) on every material of a car; Body gets the atlas with the paint colour
/// filled under its alpha, CarbonFiber the atlas over dark grey (carbonfibervolume.xpr is not in the archives).
/// Window, BlackGlass, RedGlass and HeadlightGlass are alpha blended at 0.55. Without a livery: flat colours.</item>
/// <item>Paint picker: livery0..n.livery of the car ("override red= green= blue="); fm1studio used livery0 only, which
/// stays the default.</item>
/// </list>
/// Axes: FM1 is left-handed with the front at +Z (Y up, metres; fm1obj header). fm1studio negated z (front -Z). The
/// common frame is right-handed with the front at +Z, so here x is negated instead: (x, y, z) -> (-x, y, z). That is
/// fm1studio's output turned 180 degrees about Y (a rotation, no mirror), and one axis flip keeps fm1studio's winding
/// (counter-clockwise against the stored normals). Proof: the --shot close-ups in fm1\NOTES_PORT.md (badge text and
/// licence plates read left to right, the driver sits on the side the car's country drives from).
/// </summary>
sealed class Fm1CarModel : ICar
{
    public sealed record XprSource(string Path, string Source, Func<byte[]?> Read);

    readonly string source;
    readonly Fm1Car car;
    readonly bool isCar;
    readonly List<LodInfo> lods = new();
    readonly List<CarOption> options = new();
    readonly List<(string File, Color Rgb, string Shader)> paints = new();
    readonly Dictionary<int, SceneMaterial> materials = new();
    readonly List<TextureEntry> textures = new();
    readonly List<string> notes = new();

    // livery0hi top level as ARGB (fm1xpr DecodeTop), and its variants for the current paint
    int[]? livery;
    int liveryW, liveryH;
    SceneTexture? raw, painted, carbon;

    public string Name { get; }
    public IReadOnlyList<LodInfo> Lods => lods;
    public IReadOnlyList<CarOption> Options => options;
    public IReadOnlyList<TextureEntry> Textures => textures;

    public Fm1CarModel(string name, string source, byte[] carbin, bool isCar, Func<string, byte[]?> readNearby, IEnumerable<XprSource> xprs)
    {
        Name = name;
        this.source = source;
        this.isCar = isCar;
        car = Fm1Car.Parse(carbin);

        foreach (int lod in car.Parts.SelectMany(p => p.Subparts).Select(s => s.Lod).Distinct().OrderBy(l => l))
        {
            int tris = car.Parts.SelectMany(p => p.Subparts).Where(s => s.Lod == lod).Sum(s => Fm1Car.Triangles(s.Strip, false).Count());
            lods.Add(new LodInfo(lod, $"LOD{lod} ({tris:N0} tris)"));
        }
        if (lods.Count == 0) lods.Add(new LodInfo(1, "LOD1 (empty)"));

        if (isCar) LoadLivery(readNearby);
        BuildTextureList(xprs);
    }

    // ---- livery (fm1studio LoadLivery) ----

    static readonly Regex Override = new(@"override\s+red=(\d+)\s+green=(\d+)\s+blue=(\d+)", RegexOptions.Compiled);
    static readonly Regex Shader = new(@"<shaders\s+name=""([^""]*)""", RegexOptions.Compiled);

    void LoadLivery(Func<string, byte[]?> read)
    {
        byte[]? x = read("liveries\\standard\\livery0hi.xpr");
        if (x == null) { notes.Add("no liveries\\standard\\livery0hi.xpr: flat colours"); return; }
        var t = XprTexture.Parse(x);
        int[] px = t.DecodeTop(out int w, out int h);
        if (t.Depth > 1) { w /= t.Depth; var s0 = new int[w * h]; for (int y = 0; y < h; y++) Array.Copy(px, y * w * t.Depth, s0, y * w, w); px = s0; }
        livery = px; liveryW = w; liveryH = h;
        notes.Add($"livery0hi.xpr {t.Describe()}");

        for (int n = 0; n < 64; n++)
        {
            byte[]? lv = read($"liveries\\standard\\livery{n}.livery");
            if (lv == null) { if (n == 0) continue; break; }
            string txt = Encoding.ASCII.GetString(lv);
            var m = Override.Match(txt);
            if (!m.Success) continue;
            var s = Shader.Match(txt);
            paints.Add(($"livery{n}", Color.FromArgb(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)),
                s.Success ? Path.GetFileNameWithoutExtension(s.Groups[1].Value) : ""));
        }
        if (paints.Count == 0) paints.Add(("default", Color.FromArgb(140, 140, 140), ""));   // fm1studio's ModelInfo.Paint
        options.Add(new CarOption
        {
            Name = "Paint",
            Values = paints.Select(p => new OptionValue($"{p.File}{(p.Shader.Length > 0 ? " " + p.Shader : "")} ({p.Rgb.R:X2} {p.Rgb.G:X2} {p.Rgb.B:X2})", p.Rgb)).ToList()
        });
        raw = Texture("livery0hi", px);
        carbon = Texture("livery0hi_carbon", FillUnder(px, Color.FromArgb(38, 38, 42)));
        ApplyPaint(0);
    }

    void ApplyPaint(int i)
    {
        options[0].Index = i;
        painted = Texture("livery0hi_" + paints[i].File, FillUnder(livery!, paints[i].Rgb));
        materials.Clear();
    }

    public void SetOption(int option, int value)
    {
        if (option == 0 && paints.Count > 0) ApplyPaint(Math.Clamp(value, 0, paints.Count - 1));
    }

    // fm1studio FillUnder: the colour shows where the atlas is transparent (the paint areas of the body).
    static int[] FillUnder(int[] px, Color under)
    {
        var o = new int[px.Length];
        for (int i = 0; i < px.Length; i++)
        {
            int c = px[i], a = (c >> 24) & 255;
            int r = (((c >> 16) & 255) * a + under.R * (255 - a)) / 255, g = (((c >> 8) & 255) * a + under.G * (255 - a)) / 255, b = ((c & 255) * a + under.B * (255 - a)) / 255;
            o[i] = unchecked((int)0xFF000000) | r << 16 | g << 8 | b;
        }
        return o;
    }

    SceneTexture Texture(string name, int[] argb) => new() { Name = name, Width = liveryW, Height = liveryH, Rgba = Rgba(argb) };

    static byte[] Rgba(int[] argb)
    {
        var b = new byte[argb.Length * 4];
        for (int i = 0; i < argb.Length; i++)
        {
            int c = argb[i];
            b[i * 4] = (byte)(c >> 16); b[i * 4 + 1] = (byte)(c >> 8); b[i * 4 + 2] = (byte)c; b[i * 4 + 3] = (byte)(c >> 24);
        }
        return b;
    }

    // ---- materials (fm1studio TextureKey / MaterialColour / Utilities / Transparent) ----

    static Vector3 Utilities(int m)
    {
        if (m == 1) return new Vector3(0.6f);
        if (m == 2 || m == 28) return new Vector3(0.55f, 0.65f, 0.75f);
        if (m == 7 || m == 17 || m == 22 || m == 23) return new Vector3(0.85f);
        if (m == 8 || m == 9 || m == 10 || m == 21) return new Vector3(0.12f);
        if (m == 3 || m == 16 || m == 30) return new Vector3(0.8f, 0.1f, 0.1f);
        return new Vector3(0.55f);
    }

    SceneMaterial Material(int m)
    {
        if (materials.TryGetValue(m, out var mat)) return mat;
        SceneTexture? tex = raw == null ? null : m == 1 ? painted : m == 19 ? carbon : raw;
        bool glass = Fm1Materials.Transparent(m);
        Vector3 rgb = tex != null ? Vector3.One
            : m == 1 && paints.Count > 0 ? new Vector3(paints[options[0].Index].Rgb.R, paints[options[0].Index].Rgb.G, paints[options[0].Index].Rgb.B) / 255f
            : m == 1 ? new Vector3(140 / 255f) : Utilities(m);   // fm1studio ModelInfo.Paint default
        bool chrome = m == 7 || m == 17 || m == 22 || m == 23;
        bool rubber = m == 8 || m == 9 || m == 10 || m == 21;
        // Metallic / roughness are preview hints only (FM1's own values are in GlobalMaterialSettings.xml, not read).
        mat = new SceneMaterial
        {
            Name = Fm1Materials.Name(m),
            BaseColor = new Vector4(rgb, glass ? 0.55f : 1f),
            Texture = tex,
            Alpha = glass ? AlphaMode.Blend : AlphaMode.Opaque,
            Metallic = chrome ? 1f : 0f,
            Roughness = m == 1 ? 0.25f : chrome ? 0.15f : glass ? 0.1f : rubber ? 0.85f : 0.6f,
            Note = $"FM1 material {m} ({Fm1Materials.Name(m)})" + (tex == null ? "" : ", texture " + tex.Name) + (glass ? ", see-through 0.55 (fm1studio)" : ""),
        };
        materials[m] = mat;
        return mat;
    }

    // ---- scene ----

    public Scene BuildScene(int lod)
    {
        var scene = new Scene { Lod = lod };
        var keys = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var part in car.Parts)
        {
            var subs = part.Subparts.Where(s => s.Lod == lod).ToList();
            if (subs.Count == 0) continue;
            string name = part.Name ?? "Part";
            // Same name twice in one carbin (Part v1 "Part"): the key gets #2, #3... so the ticks stay apart.
            keys[name] = keys.TryGetValue(name, out int k) ? k + 1 : 1;
            var sp = new ScenePart { Name = name, Key = keys[name] == 1 ? name : name + "#" + keys[name] };
            var meshNames = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var s in subs)
            {
                var mesh = Mesh(part, s, meshNames);
                if (mesh != null) sp.Meshes.Add(mesh);
            }
            if (sp.Meshes.Count > 0) scene.Root.Parts.Add(sp);
        }
        return scene;
    }

    SceneMesh? Mesh(Fm1Part part, Fm1Subpart s, Dictionary<string, int> names)
    {
        var map = new Dictionary<int, int>();
        var idx = new List<int>();
        foreach (var t in Fm1Car.Triangles(s.Strip, false))
            foreach (int v in t)
            {
                if (v >= part.Count) throw new InvalidDataException($"{part.Name}: strip index {v} >= {part.Count} vertices");
                if (!map.TryGetValue(v, out int n)) map[v] = n = map.Count;
                idx.Add(n);
            }
        if (idx.Count == 0) return null;
        var pos = new Vector3[map.Count];
        var nrm = new Vector3[map.Count];
        var uv = new Vector2[map.Count];
        foreach (var (v, n) in map)
        {
            pos[n] = new Vector3(-part.Pos[v * 3], part.Pos[v * 3 + 1], part.Pos[v * 3 + 2]);
            var nv = new Vector3(-part.Nrm[v * 3], part.Nrm[v * 3 + 1], part.Nrm[v * 3 + 2]);
            nrm[n] = nv.LengthSquared() > 1e-12f ? Vector3.Normalize(nv) : nv;
            uv[n] = new Vector2(part.Uv[v * 2], part.Uv[v * 2 + 1]);       // image space already (fm1studio drew it as is)
        }
        string mname = Fm1Materials.Name(s.Material);
        names[mname] = names.TryGetValue(mname, out int c) ? c + 1 : 1;
        return new SceneMesh
        {
            Name = names[mname] == 1 ? mname : mname + "_" + names[mname],
            Positions = pos, Normals = nrm, Uvs = uv, Indices = idx.ToArray(), Material = Material(s.Material),
        };
    }

    // ---- textures tab (fm1studio Textures tab: the .xpr files) ----

    void BuildTextureList(IEnumerable<XprSource> xprs)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in xprs.OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase))
        {
            string stem = Path.GetFileNameWithoutExtension(x.Path), name = stem;
            for (int i = 2; !used.Add(name); i++) name = stem + "_" + i;
            XprTexture? t = null;
            string err = "";
            try { t = XprTexture.Parse(x.Read() ?? throw new FileNotFoundException(x.Path)); } catch (Exception ex) { err = ex.Message; }
            var cache = t;
            textures.Add(new TextureEntry
            {
                Name = name,
                Width = t == null ? 0 : t.Width * t.Depth,
                Height = t?.Height ?? 0,
                Format = t == null ? "?" : $"XPR 0x{t.Format:X2}" + (t.Depth > 1 ? $" volume x{t.Depth}" : t.Cube ? " cube" : ""),
                Info = $"{x.Source} {x.Path}" + (t == null ? "" : "  " + t.Describe()),
                State = t == null ? "not decoded: " + err : t.Depth > 1 ? $"decoded, {t.Depth} slices side by side" : "decoded",
                UsedBy = isCar && stem.Equals("livery0hi", StringComparison.OrdinalIgnoreCase) && livery != null ? "every material (atlas)" : "",
                Pixels = () =>
                {
                    if (cache == null) return null;
                    try { return Rgba(cache.DecodeTop(out _, out _)); } catch { return null; }
                },
            });
        }
    }

    public IReadOnlyList<string> Report(int lod)
    {
        var r = new List<string>
        {
            $"fm1: {source}: Car v{car.Version}, {car.Parts.Count} parts, LODs {string.Join(",", lods.Select(l => l.Index))}" +
            (car.Attribs is { Length: >= 12 } a ? $", wheel centres (Attribs, FM1 axes) {string.Join(" ", Enumerable.Range(0, 4).Select(i => $"({a[i * 3]:0.###},{a[i * 3 + 1]:0.###},{a[i * 3 + 2]:0.###})"))}" : ""),
        };
        if (paints.Count > 0) r.Add($"fm1: paint {paints[options[0].Index].File} = {paints[options[0].Index].Rgb.R} {paints[options[0].Index].Rgb.G} {paints[options[0].Index].Rgb.B}");
        r.AddRange(notes.Select(n => "fm1: " + n));
        return r;
    }

    public void Dispose() { }
}
