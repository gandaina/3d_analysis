using System.Numerics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace BlurViewer;

internal sealed record CarMaterial(string Name, Vector4 Color, float Metallic, float Roughness, CarTexture? Texture = null, bool Cutout = false);

internal sealed class CarTexture
{
    public string Path { get; }
    public int Width { get; }
    public int Height { get; }
    /// <summary>Level 0 as RGBA8 rows, for the GPU renderer.</summary>
    public byte[] Rgba { get; }
    public CarTexture(string path)
    {
        Path=path;
        using var original=new Bitmap(path);
        using var bitmap=new Bitmap(original.Width,original.Height,PixelFormat.Format32bppArgb);
        using(var g=Graphics.FromImage(bitmap))g.DrawImageUnscaled(original,0,0);
        Width=bitmap.Width;Height=bitmap.Height;
        var bits=bitmap.LockBits(new Rectangle(0,0,Width,Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        var packed=new int[Width*Height];
        try{for(int y=0;y<Height;y++)Marshal.Copy(IntPtr.Add(bits.Scan0,y*bits.Stride),packed,y*Width,Width);}finally{bitmap.UnlockBits(bits);}
        Rgba=new byte[packed.Length*4];
        for(int i=0;i<packed.Length;i++){int c=packed[i];Rgba[i*4]=(byte)(c>>16);Rgba[i*4+1]=(byte)(c>>8);Rgba[i*4+2]=(byte)c;Rgba[i*4+3]=(byte)((uint)c>>24);}
    }
}

/// <summary>
/// Preview materials for every BLUR car, from the model's own data:
/// - each mesh's bindings point at value-pool entries; texture parameters hold slots (texture references);
/// - the file has no slot → texture table, so each slot is resolved by its ROLE: shader family + parameter + the
///   parts that use it (disc → breakdisc, plate → the plate texture, glass/alpha → *_alpha, livery → *liv*...);
/// - tyres: wall or tread from the geometry (sidewall normals run along the axle, X);
/// - the car's own colour atlases (_1/_2, diffuse1/2, texture_a/b...): the atlas on which the slot's UVs land on
///   painted texels rather than on the empty background.
/// Only colour maps are shown (Mesh, light sOff, livery); dent/scratch/bump maps are not drawn.
/// Paint colour, metal and glass values are preview choices, not the game's shader constants.
/// </summary>
internal sealed class CarMaterials
{
    private static readonly string[] SharedNames = ["paintdent", "smashedglass", "tyre", "breakdisc", "defaultcolour", "carbonfibre", "petrol", "underside"];
    private readonly string[] shaders;
    private readonly Dictionary<int, CarMaterial> byMesh = [];
    public string Report { get; private set; } = "";
    /// <summary>Folder of this model's decoded texture PNGs (texture-cache\&lt;sha256&gt;, list in complete-v3.txt); null when
    /// not decoded. Added for the 3d_analysis viewer (Textures tab).</summary>
    public string? CacheFolder { get; private set; }

    /// <param name="bindings">per mesh record: part, fx index, pool entries</param>
    /// <param name="lod0">LOD 0 meshes with their mesh record index (UVs and normals for the tests)</param>
    public CarMaterials(string path, byte[] bytes, string[] shaders, List<(string Part, int Fx, int[] Pool)> bindings, List<(int Index, CarMesh Mesh)> lod0)
    {
        this.shaders = shaders;
        try { Build(path, bytes, bindings, lod0); }
        catch (Exception e) { Report = "materiali non letti: " + e.Message; byMesh.Clear(); }
    }

    public CarMaterial Resolve(int meshIndex, int fx, string part) =>
        byMesh.TryGetValue(meshIndex, out var m) ? m : Solid(fx, Family(fx), null);

    private string Family(int fx) => fx >= 0 && fx < shaders.Length ? MaterialPool.Shader(shaders[fx]).ToLowerInvariant() : "default";

    private static bool IsPlate(string l) => Regex.IsMatch(l, "^[a-z]+_?[0-9]{2}$") && !l.StartsWith("tyre");

    private void Build(string path, byte[] bytes, List<(string Part, int Fx, int[] Pool)> bindings, List<(int Index, CarMesh Mesh)> lod0)
    {
        var blocks = MaterialPool.ReadBlocks(new MaterialPool.Reader(bytes), bytes);
        var pool = MaterialPool.ReadPool(bytes, blocks);
        if (pool.Count == 0) { Report = "pool materiali non trovato"; return; }

        // decoded colour images, by texture name
        string cache = Path.Combine(AppContext.BaseDirectory, "texture-cache", Convert.ToHexString(SHA256.HashData(bytes)));
        string marker = Path.Combine(cache, "complete-v3.txt");
        if (!File.Exists(marker)) { var files = BlurTextureDecoder.ExportModelTexturesSafe(path, cache); File.WriteAllLines(marker, files.Select(f => Path.GetFileName(f)!)); }
        CacheFolder = cache;
        var png = File.ReadAllLines(marker).Select(f => Path.Combine(cache, f)).Where(File.Exists)
            .ToDictionary(f => Path.GetFileNameWithoutExtension(f), f => f, StringComparer.OrdinalIgnoreCase);
        var names = MaterialPool.TextureRecords(bytes).Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Where(n => png.ContainsKey(Safe(n))).ToList();

        // colour slot of every mesh: Mesh (or light sOff) parameter of its pool entries
        var meshSlot = new Dictionary<int, (int Slot, string Family)>();
        for (int i = 0; i < bindings.Count; i++)
            foreach (int e in bindings[i].Pool.Where(e => e >= 0 && e < pool.Count))
            {
                string fam = MaterialPool.Shader(blocks[pool[e].Key].Name).ToLowerInvariant();
                foreach (var (param, slot) in pool[e].Textures)
                    if (param is "g_MeshTexture" or "g_sOffTexture" && !meshSlot.ContainsKey(i)) meshSlot[i] = (slot, fam);
            }

        var lodMesh = lod0.ToDictionary(x => x.Index, x => x.Mesh);
        var slotMeshes = meshSlot.GroupBy(kv => kv.Value.Slot).ToDictionary(g => g.Key, g => g.Select(kv => kv.Key).ToList());
        var slotTex = new Dictionary<int, string?>();
        var log = new List<(int Slot, string Line)>();
        string? Find(Func<string, bool> f) => names.FirstOrDefault(n => f(n.ToLowerInvariant()));
        bool IsShared(string n) { string l = n.ToLowerInvariant(); return SharedNames.Any(l.StartsWith) || IsPlate(l); }
        var atlases = names.Where(n => !IsShared(n)).Where(n =>
        {
            string l = n.ToLowerInvariant();
            return !(l.Contains("nrm") || l.Contains("bump") || l.Contains("normal") || l.Contains("scratch") || l.Contains("alpha") || l.Contains("glass") || l.Contains("liv"));
        }).ToList();

        var atlasSlots = new List<int>();
        var tyreSlots = new List<(int Slot, double Ax)>();
        foreach (var (slot, users) in slotMeshes.OrderBy(kv => kv.Key))
        {
            var parts = users.Select(i => MaterialPool.PartClass(bindings[i].Part)).ToHashSet();
            var fams = users.Select(i => meshSlot[i].Family).ToHashSet();
            string? tex = null; string why = "";
            if (parts.All(p => p == "wheel") && names.Any(n => n.Contains("blur", StringComparison.OrdinalIgnoreCase)))
            {
                // rim model: the alloyblur disc shows the *blur* map, the rim itself the other colour map
                bool blur = users.Any(i => bindings[i].Part.Contains("blur", StringComparison.OrdinalIgnoreCase));
                tex = blur ? Find(l => l.Contains("blur")) : Find(l => !l.Contains("blur") && !Regex.IsMatch(l, "nrm|bump|normal"));
                why = blur ? "cerchio, disco mosso" : "cerchio";
            }
            else if (parts.All(p => p == "disc")) { tex = Find(l => l.Contains("disc")); why = "disco"; }
            else if (parts.All(p => p == "plate")) { tex = names.FirstOrDefault(n => IsPlate(n.ToLowerInvariant())); why = "targa"; }
            else if (parts.Contains("tyre") && !parts.Contains("interior") && !parts.Contains("light")) // also a spare wheel classed as body
            {
                // sidewall normals point along the axle (X); tread normals are radial
                tyreSlots.Add((slot, users.Where(i => lodMesh.ContainsKey(i) && MaterialPool.PartClass(bindings[i].Part) == "tyre").SelectMany(i => lodMesh[i].Normals).DefaultIfEmpty(Vector3.UnitY).Average(n => Math.Abs(n.X))));
                continue;
            }
            else if (fams.Any(f => f is "glass" or "alpha") || parts.Contains("glass") || fams.All(f => f == "neon"))
            { tex = Find(l => l.Contains("alpha")) ?? Find(l => l.Contains("glass") && !l.StartsWith("smashed")); why = "vetri/alpha"; }
            else if (fams.All(f => f == "paint"))
            {
                // the paint shader's map is a livery decal over the colour (mostly transparent): *liv*, else the most
                // transparent car texture; none → plain paint
                tex = Find(l => l.Contains("liv"));
                tex ??= names.Where(n => !IsShared(n) && !Regex.IsMatch(n.ToLowerInvariant(), "nrm|bump|normal|scratch|alpha|glass"))
                    .Select(n => (n, z: AlphaZero(png[Safe(n)]))).Where(x => x.z > 0.3).OrderByDescending(x => x.z).Select(x => x.n).FirstOrDefault();
                why = "livrea (decal)";
            }
            else if (fams.All(f => f == "matt") && parts.All(p => p == "body")) { tex = Find(l => l.Contains("bonnet")) ?? Find(l => l.StartsWith("carbon")); why = "matt carrozzeria"; }
            if (tex == null && why != "livrea (decal)") { atlasSlots.Add(slot); continue; } // no texture by role: the atlas test decides
            slotTex[slot] = tex;
            log.Add((slot, $"T{slot}: {tex ?? "-"} ({why}; {string.Join(",", fams)} @ {string.Join(",", parts)})"));
        }

        // Tyres: with two map slots the one whose normals run most along the axle is the wall, the other the tread;
        // with one slot, a threshold.
        foreach (var (slot, ax) in tyreSlots)
        {
            bool wall = tyreSlots.Count >= 2 ? ax >= tyreSlots.Max(t => t.Ax) : ax > 0.55;
            string? tex = wall ? Find(l => l.StartsWith("tyrewall") && !l.Contains("nrm")) : Find(l => l.StartsWith("tyretred") && !l.Contains("nrm") && !l.Contains("bump"));
            tex ??= Find(l => l.StartsWith("tyre") && !l.Contains("nrm") && !l.Contains("bump"));
            slotTex[slot] = tex;
            log.Add((slot, $"T{slot}: {tex ?? "-"} ({(wall ? "fianco" : "battistrada")} |nx| {ax:0.00})"));
        }

        // The car's own colour atlases: every remaining slot gets, on its own, the atlas that matches its UVs best.
        // UV seams (same position, different UV) must show the same colour on both sides on the right atlas; when no
        // atlas gives seam information, the share of UVs that land on painted texels decides.
        if (atlasSlots.Count > 0 && atlases.Count > 0)
        {
            var cover = new Dictionary<int, double[]>(); var seam = new Dictionary<int, double[]>();
            foreach (int s in atlasSlots)
            {
                var ms = slotMeshes[s].Where(lodMesh.ContainsKey).Select(i => lodMesh[i]).Where(m => m.UV != null).ToList();
                var uvs = ms.SelectMany(m => m.UV!).ToList();
                var pairs = SeamPairs(ms);
                cover[s] = atlases.Select(n => Coverage(png[Safe(n)], uvs)).ToArray();
                seam[s] = atlases.Select(n => SeamDiff(png[Safe(n)], pairs)).ToArray();
            }
            foreach (int s in atlasSlots)
            {
                // one scale per slot: 70% seam match + 30% coverage when any atlas has informative seams (a flat or
                // seamless one then counts as no match), coverage alone otherwise
                bool informative = seam[s].Any(x => !double.IsNaN(x) && x < 0.999);
                var score = atlases.Select((_, k) => informative ? 0.7 * (1 - (double.IsNaN(seam[s][k]) ? 1 : seam[s][k])) + 0.3 * cover[s][k] : cover[s][k]).ToArray();
                int best = Array.IndexOf(score, score.Max());
                slotTex[s] = atlases[best];
                log.Add((s, $"T{s}: {atlases[best]} (atlante {string.Join(" ", atlases.Select((n, k) => $"{n}=cop {cover[s][k]:0.00} cuc {seam[s][k]:0.000}"))})"));
            }
        }

        var loaded = new Dictionary<string, CarTexture>(StringComparer.OrdinalIgnoreCase);
        CarTexture? Load(string? n) => n == null ? null : loaded.TryGetValue(n, out var t) ? t : loaded[n] = new CarTexture(png[Safe(n)]);
        for (int i = 0; i < bindings.Count; i++)
        {
            string? tex = meshSlot.TryGetValue(i, out var ms) ? slotTex.GetValueOrDefault(ms.Slot) : null;
            string fam = Family(bindings[i].Fx);
            // glass shows only a glass/alpha map; any other map in its slot belongs to the opaque meshes sharing it
            if (fam == "glass" && tex != null && !Regex.IsMatch(tex.ToLowerInvariant(), "alpha|glass")) tex = null;
            byMesh[i] = Solid(bindings[i].Fx, fam, Load(tex));
        }
        Report = string.Join("\r\n", log.OrderBy(l => l.Slot).Select(l => l.Line));
    }

    /// <summary>Preview paint colour (the game lets the player choose it).</summary>
    private static readonly Vector4 Paint = new(.32f, .43f, .53f, 1);
    private readonly Dictionary<string, CarTexture> baked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Livery composited over the paint colour (alpha = livery coverage), saved next to the livery as *_paint.png.</summary>
    private CarTexture OverPaint(CarTexture livery)
    {
        if (baked.TryGetValue(livery.Path, out var done)) return done;
        string target = Path.Combine(Path.GetDirectoryName(livery.Path)!, Path.GetFileNameWithoutExtension(livery.Path) + "_paint.png");
        if (!File.Exists(target))
        {
            using var bmp = new Bitmap(livery.Width, livery.Height, PixelFormat.Format32bppArgb);
            var px = new int[livery.Width * livery.Height];
            for (int i = 0; i < px.Length; i++)
            {
                float a = livery.Rgba[i * 4 + 3] / 255f;
                int C(int k, float p) => (int)MathF.Round((livery.Rgba[i * 4 + k] / 255f * a + p * (1 - a)) * 255);
                px[i] = unchecked((int)0xFF000000) | C(0, Paint.X) << 16 | C(1, Paint.Y) << 8 | C(2, Paint.Z);
            }
            var bits = bmp.LockBits(new Rectangle(0, 0, livery.Width, livery.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < livery.Height; y++) Marshal.Copy(px, y * livery.Width, IntPtr.Add(bits.Scan0, y * bits.Stride), livery.Width); }
            finally { bmp.UnlockBits(bits); }
            bmp.Save(target, ImageFormat.Png);
        }
        return baked[livery.Path] = new CarTexture(target);
    }

    /// <summary>Preview look per shader family; a colour map multiplies the base colour.</summary>
    private CarMaterial Solid(int fx, string fam, CarTexture? t)
    {
        string name = $"{fx}_{(fx >= 0 && fx < shaders.Length ? shaders[fx].Replace(".fx", "") : "fx")}";
        return fam switch
        {
            // the livery is a decal over the paint: baked over the paint colour, so the view and OBJ/glTF agree
            "paint" => new(name, t != null ? Vector4.One : Paint, .65f, .25f, t != null ? OverPaint(t) : null),
            "glass" => new(name, t != null ? new(1, 1, 1, .98f) : new(.12f, .19f, .22f, .38f), .05f, .12f, t),
            "alloy" => new(name, new(.72f, .74f, .77f, 1), .85f, .25f, t),
            "alpha" => new(name, t != null ? Vector4.One : new(.1f, .1f, .11f, 1), 0, .55f, t, t != null),
            "matt" => new(name, t != null ? Vector4.One : new(.08f, .08f, .09f, 1), 0, .85f, t),
            _ => new(name, t != null ? Vector4.One : new(.25f, .27f, .29f, 1), t != null ? 0 : .5f, .55f, t),
        };
    }

    /// <summary>Share of UV samples that land on painted texels (not the atlas's empty background colour).</summary>
    private static readonly Dictionary<string, (int W, int H, bool[] Content)> coverageCache = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>UV seams: vertex pairs at the same position (same mesh) with different UVs. A texture is painted to be
    /// continuous across its seams, so the right atlas shows the same colour on both sides.</summary>
    private static List<(Vector2 A, Vector2 B)> SeamPairs(List<CarMesh> meshes)
    {
        var pairs = new List<(Vector2, Vector2)>();
        foreach (var m in meshes)
        {
            var seen = new Dictionary<(int, int, int), Vector2>();
            for (int i = 0; i < m.Positions.Length; i++)
            {
                var p = m.Positions[i];
                var key = ((int)MathF.Round(p.X * 2000), (int)MathF.Round(p.Y * 2000), (int)MathF.Round(p.Z * 2000));
                if (seen.TryGetValue(key, out var uv)) { if (Vector2.DistanceSquared(uv, m.UV![i]) > 1e-4f) pairs.Add((uv, m.UV![i])); }
                else seen[key] = m.UV![i];
            }
        }
        return pairs;
    }

    private static readonly Dictionary<string, (int S, Vector3[] Rgb)> rgbCache = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Mean colour difference (0..1) across the seam pairs; NaN when there are fewer than 20 pairs.</summary>
    private static double SeamDiff(string png, List<(Vector2 A, Vector2 B)> pairs)
    {
        if (pairs.Count < 20) return double.NaN;
        if (!rgbCache.TryGetValue(png, out var map))
        {
            const int S = 256;
            using var src = new Bitmap(png);
            using var bmp = new Bitmap(S, S, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear; g.DrawImage(src, 0, 0, S, S); }
            var px = new int[S * S];
            var bits = bmp.LockBits(new Rectangle(0, 0, S, S), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < S; y++) Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), px, y * S, S); } finally { bmp.UnlockBits(bits); }
            rgbCache[png] = map = (S, px.Select(c => new Vector3((c >> 16) & 255, (c >> 8) & 255, c & 255) / 255f).ToArray());
        }
        Vector3 At(Vector2 uv)
        {
            float u = uv.X - MathF.Floor(uv.X), v = uv.Y - MathF.Floor(uv.Y);
            return map.Rgb[Math.Clamp((int)(v * map.S), 0, map.S - 1) * map.S + Math.Clamp((int)(u * map.S), 0, map.S - 1)];
        }
        static double Diff(Vector3 d) => (MathF.Abs(d.X) + MathF.Abs(d.Y) + MathF.Abs(d.Z)) / 3;
        int step = Math.Max(1, pairs.Count / 3000); double sum = 0, rnd = 0; int n = 0;
        for (int i = 0; i < pairs.Count; i += step)
        {
            sum += Diff(At(pairs[i].A) - At(pairs[i].B));
            rnd += Diff(At(pairs[i].A) - At(pairs[(i * 7919 + pairs.Count / 2) % pairs.Count].B)); // unrelated point, same UV area
            n++;
        }
        sum /= n; rnd /= n;
        // relative to the texture's own contrast under these UVs; a flat texture tells nothing (ratio 1)
        return rnd < 0.02 ? 1 : Math.Min(1, sum / rnd);
    }

    /// <summary>Share of texels with alpha 0 (a livery decal is mostly transparent).</summary>
    private static double AlphaZero(string png)
    {
        using var b = new Bitmap(png);
        var bits = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int zero = 0, n = 0; var row = new int[b.Width];
            for (int y = 0; y < b.Height; y += 4)
            {
                Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), row, 0, b.Width);
                for (int x = 0; x < b.Width; x += 4) { if ((uint)row[x] >> 24 == 0) zero++; n++; }
            }
            return zero / (double)Math.Max(1, n);
        }
        finally { b.UnlockBits(bits); }
    }

    private static double Coverage(string png, List<Vector2> uvs)
    {
        if (!coverageCache.TryGetValue(png, out var map))
        {
            using var src = new Bitmap(png);
            const int S = 128;
            using var bmp = new Bitmap(S, S, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear; g.DrawImage(src, 0, 0, S, S); }
            var px = new int[S * S];
            var bits = bmp.LockBits(new Rectangle(0, 0, S, S), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < S; y++) Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), px, y * S, S); } finally { bmp.UnlockBits(bits); }
            // background = most frequent colour (5 bits per channel)
            int bg = px.GroupBy(c => (c >> 3) & 0x1F1F1F).OrderByDescending(g => g.Count()).First().Key;
            int br = (bg >> 16) & 0x1F, bgg = (bg >> 8) & 0x1F, bb = bg & 0x1F;
            var content = px.Select(c => Math.Abs(((c >> 19) & 0x1F) - br) + Math.Abs(((c >> 11) & 0x1F) - bgg) + Math.Abs(((c >> 3) & 0x1F) - bb) > 3).ToArray();
            coverageCache[png] = map = (S, S, content);
        }
        if (uvs.Count == 0) return 0;
        int step = Math.Max(1, uvs.Count / 4000), hits = 0, n = 0;
        for (int i = 0; i < uvs.Count; i += step)
        {
            float u = uvs[i].X - MathF.Floor(uvs[i].X), v = uvs[i].Y - MathF.Floor(uvs[i].Y);
            int x = Math.Clamp((int)(u * map.W), 0, map.W - 1), y = Math.Clamp((int)(v * map.H), 0, map.H - 1);
            if (map.Content[y * map.W + x]) hits++;
            n++;
        }
        return hits / (double)n;
    }

    private static string Safe(string name) { foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_'); return name.Trim().TrimEnd('.'); }
}
