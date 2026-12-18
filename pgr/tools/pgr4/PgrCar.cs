using System.Text;

// One car .pak_hrd decoded for export and viewing: textures (RGBA), materials with their readable names, part names.
// The naming logic is the one the OBJ export always used (user rename tables in .\names, or PGR_NAMES).
sealed class PgrCar
{
    public string Name = "";
    public byte[] F = Array.Empty<byte>();
    public List<P.Stream> Streams = new();
    public List<Geo.Group> Groups = new();
    public List<Mat.Material> Materials = new();
    public int[] Slots = Array.Empty<int>();
    public List<(string file, int fmt)> TexFiles = new();   // file = <car>_NN_WxH_FMT.png (stem used for every format)
    public List<string> TexTags = new();
    public List<byte[]> TexRgba = new();
    public List<(int W, int H)> TexSize = new();
    public Dictionary<int, string> ObjNames = new();      // group index -> object name
    public Dictionary<int, string> MatNames = new();       // game material id -> readable name
    public float Scale;

    // Texture (index in TexFiles) of the main colour slot of a material, -1 when it has none in this file.
    public int MainTex(int mi) { int main = P.MainSlot(Materials[mi]); return main > 0 && main < Slots.Length ? Slots[main] : -1; }

    // Folder of the rename tables. Default (CLI): PGR_NAMES or .\names. The 3d_analysis viewer sets it once at start
    // (pgr\tools\names) and turns WriteNamesTemplate off, so opening a car never writes a file.
    public static string NamesDir { get; set; } = Environment.GetEnvironmentVariable("PGR_NAMES") ?? Path.GetFullPath("names");
    public static bool WriteNamesTemplate { get; set; } = true;

    public static PgrCar Load(string path)
    {
        var car = new PgrCar();
        var f = File.ReadAllBytes(path);
        var streams = P.FindStreams(f);
        var groups = P.QuietRead(f, streams);
        var materials = Mat.Read(f);
        var slots = Mat.Slots(f, streams);
        string name = Path.GetFileNameWithoutExtension(path);
        car.F = f; car.Streams = streams; car.Groups = groups; car.Materials = materials; car.Slots = slots; car.Name = name; car.Scale = Geo.Scale;
        var texFiles = car.TexFiles; var texTags = car.TexTags;
        // textures, in file order
        foreach (var s in streams)
        {
            var t = P.ReadTexHeader(f, s.Offset);
            if (t == null) continue;
            string fmt = P.FmtName(t.Fmt), file = $"{name}_{texFiles.Count:D2}_{t.W}x{t.H}_{fmt}.png";
            var rgba = Tex.Decode(Tex.Untile(s.Data, Math.Max(1, t.W / 4), Math.Max(1, t.H / 4), fmt == "DXT1" ? 8 : 16), t.W, t.H, fmt);
            car.TexRgba.Add(rgba); car.TexSize.Add((t.W, t.H));
            texTags.Add(fmt == "DXN" ? "normal" : P.TexTag(rgba, t.W, t.H));
            texFiles.Add((file, t.Fmt));
        }
        // object names: part name, numbered when repeated
        var names = car.ObjNames;
        foreach (var grp in groups.Where(g => g.Info != null).GroupBy(g => { var (c, s) = P.GroupBox(g); return global::PartNames.Name(g.Info!.Part, c, s); }))
        {
            var list = grp.ToList();
            for (int i = 0; i < list.Count; i++) names[list[i].Index] = list.Count == 1 ? grp.Key : $"{grp.Key}_{i + 1}";
        }
        // material names: <dominant part>_<shader class>, numbered when several materials share the prefix.
        // Dominant part = the part with most index data using the material (game files hold no material names).
        var weight = new Dictionary<int, Dictionary<string, int>>();
        foreach (var g in groups.Where(g => g.Draws != null && g.Info != null))
        {
            string bp = global::PartNames.Base(g.Info!.Part, P.GroupBox(g).s);
            for (int i = 0; i < g.Draws!.Count; i++)
            {
                var w = weight.TryGetValue(g.Info.Mats[i], out var x) ? x : weight[g.Info.Mats[i]] = new();
                w[bp] = w.GetValueOrDefault(bp) + g.Draws[i].ACount;
            }
        }
        static string ColorName(uint argb)
        {
            float r = (argb >> 16 & 255) / 255f, g = (argb >> 8 & 255) / 255f, b = (argb & 255) / 255f, mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)), d = mx - mn;
            if (mx < 0.12f) return "black";
            if (d < 0.1f) return mx > 0.85f ? "white" : mx > 0.55f ? "lightgrey" : mx > 0.3f ? "grey" : "darkgrey";
            float h = (mx == r ? ((g - b) / d + 6) % 6 : mx == g ? (b - r) / d + 2 : (r - g) / d + 4) * 60;
            string hue = h < 20 || h >= 340 ? "red" : h < 45 ? "orange" : h < 70 ? "yellow" : h < 170 ? "green" : h < 260 ? "blue" : "purple";
            return mx < 0.45f ? "dark" + hue : hue;
        }
        string Prefix(int mi, string part)
        {
            var m = materials[mi]; string cls = global::PartNames.Class(m.Type);
            string head = part == cls ? part : $"{part}_{cls}";
            int main = P.MainSlot(m);
            string tail = main > 0 && main < slots.Length && slots[main] >= 0
                ? (texTags[slots[main]] is "tex" ? "" : texTags[slots[main]] + "_") + $"tex{slots[main]:D2}" : ColorName(m.Col1);
            return $"{head}_{tail}";
        }
        var prefix = weight.ToDictionary(k => k.Key, k => Prefix(k.Key, k.Value.OrderByDescending(p => p.Value).First().Key));
        var matNames = car.MatNames;
        foreach (var grp in prefix.GroupBy(p => p.Value))
        {
            var list = grp.OrderBy(p => p.Key).ToList();
            for (int i = 0; i < list.Count; i++) matNames[list[i].Key] = list.Count == 1 ? grp.Key : $"{grp.Key}_{i + 1}";
        }
        // user rename table names\<car>.txt: "auto_name = new_name   # m<game material id>"; the id wins over the name
        string namesFile = Path.Combine(NamesDir, name + ".txt");
        if (WriteNamesTemplate) Directory.CreateDirectory(NamesDir);
        if (WriteNamesTemplate && !File.Exists(namesFile))
        {
            var tpl = new StringBuilder($"# {name}: rename materials. Format: auto_name = new_name   # m<id>. Keep the # m<id> comment. Delete a line to keep the auto name.\n");
            foreach (var (mi, nm) in matNames.OrderBy(k => k.Key))
            {
                var m = materials[mi]; int main = P.MainSlot(m);
                string tx = main > 0 && main < slots.Length && slots[main] >= 0 ? $"{texFiles[slots[main]].file}" : $"colour {m.Col1 & 0xFFFFFF:X6}";
                tpl.AppendLine($"{nm} = {nm}   # m{mi}  type {m.Type}  {tx}");
            }
            File.WriteAllText(namesFile, tpl.ToString(), new UTF8Encoding(false));
        }
        int renamed = 0;
        foreach (var line in File.Exists(namesFile) ? File.ReadAllLines(namesFile) : Array.Empty<string>())
        {
            var rm = System.Text.RegularExpressions.Regex.Match(line, @"^\s*([A-Za-z0-9_\-]+)\s*=\s*([A-Za-z0-9_\-]+)\s*(#\s*m(\d+))?");
            if (!rm.Success) continue;
            int id = rm.Groups[4].Success ? int.Parse(rm.Groups[4].Value) : matNames.FirstOrDefault(k => k.Value == rm.Groups[1].Value, new(-1, "")).Key;
            if (id < 0 || !matNames.ContainsKey(id) || matNames[id] == rm.Groups[2].Value) continue;
            matNames[id] = rm.Groups[2].Value; renamed++;
        }
        foreach (var dup in matNames.GroupBy(k => k.Value).Where(g => g.Count() > 1).ToList())
            { int n2 = 1; foreach (var k in dup.OrderBy(k => k.Key)) matNames[k.Key] = $"{dup.Key}_{n2++}"; }
        if (renamed > 0) Console.WriteLine($"renamed {renamed} materials from {namesFile}");
        return car;
    }
}
