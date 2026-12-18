using System.Text;
using Tdu2;

if (args.Length == 0)
{
    Console.WriteLine("tdu2 <command> ...\n  xmbf <file>\n  strings <file> [minLen] [filter]\n  hex <file> <offset> [len]");
    return 1;
}

switch (args[0])
{
    case "xmbf":
        Xmbf.Load(args[1]).Dump(Console.Out);
        break;
    case "strings":
    {
        var d = File.ReadAllBytes(args[1]);
        int min = args.Length > 2 ? int.Parse(args[2]) : 5;
        string? filter = args.Length > 3 ? args[3] : null;
        int start = -1;
        for (int i = 0; i <= d.Length; i++)
        {
            bool ok = i < d.Length && d[i] >= 0x20 && d[i] < 0x7F;
            if (ok) { if (start < 0) start = i; continue; }
            if (start >= 0 && i - start >= min)
            {
                var s = Encoding.ASCII.GetString(d, start, i - start);
                if (filter == null || s.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    Console.WriteLine($"{start:X8} {s}");
            }
            start = -1;
        }
        break;
    }
    case "hex":
    {
        using var f = File.OpenRead(args[1]);
        long off = Convert.ToInt64(args[2], 16);
        int len = args.Length > 3 ? Convert.ToInt32(args[3], 16) : 0x100;
        var b = new byte[len]; f.Position = off; int n = f.Read(b, 0, len);
        Hex.Dump(Console.Out, b, n, off);
        break;
    }
    case "map":
    {
        // map <bigfileN.map> : list entries + checks against the .big size
        var list = Bigfile.ReadMap(args[1]);
        long bigLen = new FileInfo(Path.ChangeExtension(args[1], ".big")).Length;
        int stored = 0, bad = 0;
        foreach (var e in list)
        {
            if (e.Packed == e.Size) stored++;
            if (e.Offset + (long)e.Packed > bigLen) bad++;
        }
        Console.WriteLine($"{list.Count} files, stored {stored}, packed {list.Count - stored}, past end {bad}, big {bigLen}");
        foreach (var e in list.OrderBy(e => e.Offset).Take(args.Length > 2 ? int.Parse(args[2]) : 20))
            Console.WriteLine($"  [{e.Index,5}] {e.Hash:X16} off {e.Offset:X8} size {e.Size,9} packed {e.Packed,9}");
        break;
    }
    case "extract":
    {
        // extract <bigfileN.map> <outDir> [maxFiles] : every file to <outDir>\<hash>.<magic>
        var list = Bigfile.ReadMap(args[1]);
        bool write = args[2] != "-";
        if (write) Directory.CreateDirectory(args[2]);
        int max = args.Length > 3 ? int.Parse(args[3]) : int.MaxValue;
        using var big = File.OpenRead(Path.ChangeExtension(args[1], ".big"));
        int ok = 0, fail = 0;
        var magics = new Dictionary<string, int>();
        foreach (var e in list.Take(max))
        {
            try
            {
                var data = Bigfile.Read(big, e);
                string m = Magic.Of(data);
                magics[m] = magics.GetValueOrDefault(m) + 1;
                if (write) File.WriteAllBytes(Path.Combine(args[2], $"{e.Hash:X16}.{m}"), data);
                ok++;
            }
            catch (Exception ex) { fail++; if (fail <= 10) Console.WriteLine($"  [{e.Index}] {e.Hash:X16}: {ex.Message}"); }
        }
        Console.WriteLine($"ok {ok} fail {fail}");
        foreach (var kv in magics.OrderByDescending(k => k.Value)) Console.WriteLine($"  {kv.Key,-8} {kv.Value}");
        break;
    }
    case "bank":
    {
        // bank <file.BANK> : header, slots, files
        var bk = Bank.Parse(File.ReadAllBytes(args[1]));
        Console.WriteLine($"count {bk.Count} year {bk.Year} flags {bk.Flags1:X}/{bk.Flags2:X} block {bk.BlockSize1:X}/{bk.BlockSize2:X} sizes@{bk.SizesAt:X} type@{bk.TypeAt:X} tree@{bk.TreeAt:X} order@{bk.OrderAt:X} unk2@{bk.Unk2At:X} data@{bk.DataAt:X} len {bk.Data.Length:X}");
        for (int i = 0; i < bk.Slots.Length; i++) Console.WriteLine($"  slot {i,3} off {bk.Slots[i].Off:X8} size {bk.Slots[i].Size:X8} tag {bk.Slots[i].Tag:X16} {bk.Slots[i].Last:X}");
        foreach (var f in bk.Files) Console.WriteLine($"  [{f.Index,3}] {f.Offset:X8} {f.Size,9} {f.Path}");
        foreach (var w in bk.Warnings) Console.WriteLine("  WARN " + w);
        break;
    }
    case "catalog":
    {
        // catalog <gameDir> <out.tsv> : every bank of every bigfile, every inner file
        using var tsv = new StreamWriter(args[2]);
        tsv.WriteLine("big\tbankHash\tbankBytes\tslot\toffset\tsize\tpath");
        int banks = 0, warned = 0, inner = 0, nested = 0;
        var ext = new Dictionary<string, (int N, long Bytes)>();
        foreach (var map in Directory.GetFiles(args[1], "bigfile*.map").Order())
        {
            using var big = File.OpenRead(Path.ChangeExtension(map, ".big"));
            string bn = Path.GetFileNameWithoutExtension(map);
            foreach (var e in Bigfile.ReadMap(map))
            {
                var data = Bigfile.Read(big, e);
                if (!Bank.IsBank(data)) { tsv.WriteLine($"{bn}\t{e.Hash:X16}\t{e.Size}\t-\t-\t{e.Size}\t<{Magic.Of(data)}>"); continue; }
                banks++;
                Bank bk;
                try { bk = Bank.Parse(data); } catch (Exception ex) { warned++; Console.WriteLine($"{bn} {e.Hash:X16}: {ex.Message}"); continue; }
                if (bk.Warnings.Count > 0) { warned++; if (warned <= 20) Console.WriteLine($"{bn} {e.Hash:X16}: {string.Join("; ", bk.Warnings)}"); }
                foreach (var f in bk.Files)
                {
                    inner++;
                    string x = Path.GetExtension(f.Path).ToLowerInvariant();
                    var v = ext.GetValueOrDefault(x); ext[x] = (v.N + 1, v.Bytes + f.Size);
                    if (f.Offset + f.Size <= data.Length && f.Size > 12 && Bank.IsBank(bk.Extract(f))) nested++;
                    tsv.WriteLine($"{bn}\t{e.Hash:X16}\t{e.Size}\t{f.Index}\t{f.Offset:X}\t{f.Size}\t{f.Path}");
                }
            }
        }
        Console.WriteLine($"banks {banks}, with warnings {warned}, inner files {inner}, nested banks {nested}");
        foreach (var kv in ext.OrderByDescending(k => k.Value.Bytes)) Console.WriteLine($"  {kv.Key,-8} {kv.Value.N,7} {kv.Value.Bytes / 1048576.0,10:F1} MB");
        break;
    }
    case "unpack":
    {
        // unpack <gameDir> <regex> <outDir> : bank inner files whose path matches, saved under <outDir>/<path after 5prepared/xenon/ or Resources/>
        var rx = new System.Text.RegularExpressions.Regex(args[2], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        int n = 0;
        foreach (var (path, data) in GameFiles.Enumerate(args[1], rx))
        {
            string rel = GameFiles.ShortPath(path);
            string dst = Path.Combine(args[3], rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.WriteAllBytes(dst, data);
            n++;
        }
        Console.WriteLine($"{n} files");
        break;
    }
    case "real":
        RealFile.Load(File.ReadAllBytes(args[1])).Dump(Console.Out);
        break;
    case "vbs":
    {
        // vbs <file.3dg> : header words of every DXVB / DXIB (study)
        var rf = RealFile.Load(File.ReadAllBytes(args[1]));
        foreach (var tag in new[] { "VBA.", "IBA." })
            foreach (var c in rf.Chunks.First(c => c.Tag == tag).Children)
            {
                var d = rf.D; int p = c.Offset + 16;
                uint n = Xmbf.U32(d, p);
                var sb = new StringBuilder($"{c.Tag} @{c.Offset:X6} size {c.Size,6:X} n {n,5} ");
                for (int i = 4; i < 0x20; i += 4) sb.Append($"{Xmbf.U32(d, p + i):X8} ");
                if (n > 0) sb.Append($" bytes/item {(c.Size - 0x30) / (double)n:F2}");
                Console.WriteLine(sb);
            }
        break;
    }
    case "geo":
    {
        // geo <file.3dg> [preview.png] : objects, prims, checks; optional flat-shaded preview of all prims
        var g = Geo3dg.Load(File.ReadAllBytes(args[1]));
        int tv = 0, tt = 0;
        var v = new List<(float x, float y, float z)>(); var tris = new List<(int a, int b, int c, int m)>();
        int gi = 0;
        foreach (var geom in g.Geoms)
        {
            var allp = geom.Prims.SelectMany(p => p.Pos).ToArray(); string bb = allp.Length == 0 ? "" : $"x {Enumerable.Range(0, allp.Length / 3).Min(i => allp[i * 3]):F2}..{Enumerable.Range(0, allp.Length / 3).Max(i => allp[i * 3]):F2} y {Enumerable.Range(0, allp.Length / 3).Min(i => allp[i * 3 + 1]):F2}..{Enumerable.Range(0, allp.Length / 3).Max(i => allp[i * 3 + 1]):F2} z {Enumerable.Range(0, allp.Length / 3).Min(i => allp[i * 3 + 2]):F2}..{Enumerable.Range(0, allp.Length / 3).Max(i => allp[i * 3 + 2]):F2}";
            Console.WriteLine($"{geom.Name,-10} {bb} prims {geom.Prims.Count} verts {geom.Prims.Sum(p => p.Pos.Length / 3)} tris {geom.Prims.Sum(p => p.Tris.Count)}  mats {string.Join(",", geom.Prims.Select(p => p.Material))}  decl {string.Join(" | ", geom.Prims.Select(p => p.Decl).Distinct())}");
            foreach (var p in geom.Prims.Where(p => !p.IsHelper && !(args.Length > 3 && System.Text.RegularExpressions.Regex.IsMatch(geom.Name, args[3]))))
            {
                int b = v.Count;
                for (int i = 0; i < p.Pos.Length; i += 3) v.Add((p.Pos[i], p.Pos[i + 1], p.Pos[i + 2]));
                foreach (var t in p.Tris) tris.Add((b + t.A, b + t.B, b + t.C, gi));
                tv += p.Pos.Length / 3; tt += p.Tris.Count;
            }
            gi++;
        }
        Console.WriteLine($"{g.Geoms.Count} objects, {g.Geoms.Sum(x => x.Prims.Count)} prims, {tv} verts, {tt} tris, warnings {g.Warnings.Count}, IB types {string.Join(",", g.Geoms.SelectMany(x => x.Prims).Select(p => p.IbType.ToString("X8")).Distinct())}");
        foreach (var w in g.Warnings.Take(30)) Console.WriteLine("  WARN " + w);
        if (args.Length > 2 && args[2] == "-prims") GeoStudy.Prims(g, Console.Out);
        else if (args.Length > 2) Render.Shaded(args[2], v, tris);
        break;
    }
    case "scene":
        Scene3dd.Load(File.ReadAllBytes(args[1])).Dump(Console.Out);
        break;
    case "car":
    {
        // car <file.3dg> [preview.png] [lod]   or   car <gameDir> <regex> [preview.png] [lod] (body + rims + tyres from the game)
        CarModel cm;
        int ai = 2;
        if (GameIndex.IsGameFolder(args[1]))
        {
            var gidx = GameIndex.Open(args[1]);
            var rxc = new System.Text.RegularExpressions.Regex(args[2], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            cm = CarLoader.Open(gidx, gidx.Models().First(e => rxc.IsMatch(e.Short)));
            Console.WriteLine($"rim {cm.RimName}, tyre {cm.TireName}");
            ai = 3;
        }
        else cm = CarModel.Load(args[1]);
        int lod = args.Length > ai + 1 ? int.Parse(args[ai + 1]) : 0;
        foreach (var pm in cm.Meshes) Console.WriteLine($"  lod {pm.Lod,2} {pm.Source,-4} {pm.Path}  ({pm.Geom.Name}, {pm.Geom.Prims.Sum(p => p.Tris.Count)} tris)");
        foreach (var w in cm.Warnings) Console.WriteLine("  WARN " + w);
        if (args.Length > ai)
        {
            var v = new List<(float x, float y, float z)>(); var tris = new List<(int a, int b, int c, int m)>();
            int gi = 0;
            foreach (var pm in cm.Meshes.Where(m => m.Lod == lod))
            {
                foreach (var p in pm.Geom.Prims)
                {
                    int b = v.Count;
                    for (int i = 0; i < p.Pos.Length; i += 3) { var t = CarModel.Transform(p.Pos[i], p.Pos[i + 1], p.Pos[i + 2], pm.World); v.Add((t.X, t.Y, t.Z)); }
                    foreach (var t in p.Tris) tris.Add((b + t.A, b + t.B, b + t.C, gi));
                }
                gi++;
            }
            Render.Shaded(args[ai], v, tris);
            Console.WriteLine($"lod {lod}: {tris.Count} tris");
        }
        break;
    }
    case "tex":
    {
        // tex <file.2db | dir> <outDir> : decode level 0 to PNG
        Directory.CreateDirectory(args[2]);
        var files = Directory.Exists(args[1]) ? Directory.GetFiles(args[1], "*.2db", SearchOption.AllDirectories) : new[] { args[1] };
        int ok = 0, skip = 0;
        foreach (var f in files)
        {
            var t = Tex2db.Parse(File.ReadAllBytes(f));
            var px = t.DecodeRgba();
            Console.WriteLine($"{Path.GetFileName(f),-40} {t.Name,-10} {t.Width}x{t.Height} fmt {t.Format:X2} mips {t.Mips} {t.W3C:X} {t.W40:X8}{(px == null ? "  (format not known)" : "")}");
            if (px == null) { skip++; continue; }
            Tex.WritePng(Path.Combine(args[2], Path.GetFileNameWithoutExtension(f) + ".png"), px, t.Width, t.Height);
            ok++;
        }
        Console.WriteLine($"png {ok}, unknown format {skip}");
        break;
    }
    case "texsurvey":
    {
        // texsurvey <gameDir> : formats of every .2db in the game, one example path per format
        var rx = new System.Text.RegularExpressions.Regex(@"\.2db$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var stats = new Dictionary<string, (int N, string Example)>();
        int bad = 0;
        foreach (var (path, data) in GameFiles.Enumerate(args[1], rx))
        {
            try
            {
                var t = Tex2db.Parse(data);
                string k = $"fmt {t.Format:X2} 3C {t.W3C:X2} 40 {t.W40:X8} known {t.FormatName != null}";
                var s = stats.GetValueOrDefault(k); stats[k] = (s.N + 1, s.Example ?? $"{GameFiles.ShortPath(path)} {t.Width}x{t.Height}");
            }
            catch { bad++; }
        }
        foreach (var kv in stats.OrderByDescending(k => k.Value.N)) Console.WriteLine($"{kv.Value.N,7}  {kv.Key}  e.g. {kv.Value.Example}");
        Console.WriteLine($"not parsed {bad}");
        break;
    }
    case "findname":
    {
        // findname <dir of .2db> <file> : where each texture's raw name8 appears in <file>
        var hay = File.ReadAllBytes(args[2]);
        foreach (var f in Directory.GetFiles(args[1], "*.2db"))
        {
            var key = File.ReadAllBytes(f).AsSpan(0x20, 8).ToArray();
            var hits = new List<string>();
            for (int i = 0; i + 8 <= hay.Length; i++) if (hay.AsSpan(i, 8).SequenceEqual(key)) hits.Add(i.ToString("X"));
            Console.WriteLine($"{Path.GetFileName(f),-40} {Convert.ToHexString(key)} {hits.Count}: {string.Join(" ", hits.Take(8))}");
        }
        break;
    }
    case "mats":
    {
        // mats <file.3dg> : material + diffuse texture of every placed prim
        var cm = CarModel.Load(args[1]); var look = cm.Meshes[0].Look;
        foreach (var m in look.Mats!.Materials.Where(x => args.Length < 3 || x.Label.Contains(args[2], StringComparison.OrdinalIgnoreCase)))
            Console.WriteLine($"MAT {m.Name,-14} {m.Label,-14} key {m.Key:X16} c0 ({m.Colors[0]:F2} {m.Colors[1]:F2} {m.Colors[2]:F2} {m.Colors[3]:F2}) c1 ({m.Colors[4]:F2} {m.Colors[5]:F2} {m.Colors[6]:F2}) c2 ({m.Colors[8]:F2} {m.Colors[9]:F2} {m.Colors[10]:F2}) slots {string.Join(", ", m.Slots.Select(s => s.Slot + (s.TexKey != 0 ? "=" + (look.Texture(s.TexKey)?.Name ?? "?" + s.TexName) : "")))}\n      params {string.Join(" ", m.Params.Select(kv => $"{kv.Key}=({kv.Value.X:F2},{kv.Value.Y:F2},{kv.Value.Z:F2},{kv.Value.W:F2})"))}");
        int miss = 0;
        foreach (var pm in cm.Meshes.Where(p => p.Lod == 0))
            for (int i = 0; i < pm.Geom.Prims.Count; i++)
            {
                var mat = pm.MaterialOf(i);
                if (mat == null) miss++;
                Console.WriteLine($"  {pm.Name,-10} prim {i,2} m{pm.Geom.Prims[i].Material,-2} -> {mat?.Label ?? "?",-14} {look.Diffuse(mat)?.Name}");
            }
        Console.WriteLine($"prims without material: {miss}");
        break;
    }
    case "index":
    {
        // index <gameDir> [carRegex] : build/load the cached game index; with a regex, resolve that car's materials from the game
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var gi = GameIndex.Open(args[1], s => Console.Error.Write("\r" + s));
        Console.WriteLine($"\n{gi.Entries.Count} files, {gi.Entries.Count(e => e.Key != 0)} textures, {sw.ElapsedMilliseconds} ms");
        if (args.Length > 2)
        {
            var rx = new System.Text.RegularExpressions.Regex(args[2], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var model = gi.Models().First(e => rx.IsMatch(e.Short));
            var cm = CarModel.Load(gi.Read(model), gi.Read(gi.Sibling(model, ".3dd")!), CarLook.For(gi, model));
            var look = CarLook.For(gi, model);
            int slots = 0, found = 0;
            foreach (var m in look.Mats!.Materials.Where(x => args.Length < 3 || x.Label.Contains(args[2], StringComparison.OrdinalIgnoreCase)))
                foreach (var s in m.Slots.Where(s => s.TexKey != 0))
                {
                    slots++; var t = look.Texture(s.TexKey);
                    if (t != null) found++;
                    Console.WriteLine($"  {m.Label,-16} {s.Slot,-9} {s.TexName,-10} -> {t?.Path ?? "NOT FOUND"}");
                }
            Console.WriteLine($"{model.Short}: {cm.Meshes.Count} placed, texture slots {slots}, found {found}");
        }
        break;
    }
    case "normtest":
        Normals.Test(Geo3dg.Load(File.ReadAllBytes(args[1])), Console.Out);
        break;
    case "obj":
    {
        // obj <gameDir> <regex> <outDir> : body + rims + tyres, LOD 0/1/2, PNG textures
        var gidx = GameIndex.Open(args[1]);
        var rxo = new System.Text.RegularExpressions.Regex(args[2], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var model = gidx.Models().First(e => rxo.IsMatch(e.Short));
        var cmo = CarLoader.Open(gidx, model);
        string nm = Path.GetFileNameWithoutExtension(model.Short);
        Console.WriteLine(ObjExport.Write(cmo, null, Path.Combine(args[3], nm), nm, new[] { 0, 1, 2 }));
        break;
    }
    case "matfloats":
    {
        // matfloats <file.2dm> <label regex> : every float-looking word of matching MAT. records (offset from the record)
        var d = File.ReadAllBytes(args[1]);
        var mm = Mat2dm.Load(d);
        var rxm = new System.Text.RegularExpressions.Regex(args[2], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (var m in mm.Materials.Where(m => rxm.IsMatch(m.Label)))
        {
            int size = (int)Xmbf.U32(d, m.Offset + 8);
            var sb = new System.Text.StringBuilder($"{m.Label} @{m.Offset:X} size {size:X}\n");
            for (int o = 0x30; o + 4 <= size; o += 4)
            {
                uint u = Xmbf.U32(d, m.Offset + o);
                if (u == 0) continue;
                float f = BitConverter.Int32BitsToSingle((int)u);
                bool isF = MathF.Abs(f) > 1e-4f && MathF.Abs(f) < 1e5f;
                if (o >= 0x110 && o < 0x110 + 0x20 * d[m.Offset + 0x10C]) continue;
                sb.Append($"  +{o:X3} {u:X8} {(isF ? f.ToString("F3") : "")}\n");
            }
            Console.Write(sb);
        }
        break;
    }
    case "paints":
    {
        // paints <file.2dm> : labels, shader parameter names and the main colour of every material
        var mm = Mat2dm.Load(File.ReadAllBytes(args[1]));
        foreach (var m in mm.Materials)
            Console.WriteLine($"{m.Label,-24} {(m.Params.ContainsKey("RAMPCLR3") ? "PAINT" : "     ")} " + string.Join(" ", m.Params.Where(kv => kv.Key.StartsWith("RAMP") || kv.Key.Contains("CLR") || kv.Key.Contains("FLAK")).Select(kv => $"{kv.Key}=({kv.Value.X:F2},{kv.Value.Y:F2},{kv.Value.Z:F2},{kv.Value.W:F2})")));
        break;
    }
    case "radii":
    {
        // radii <file.3dg> <object> : radial distance (y,z) and x of every vertex of each prim of an object
        var g = Geo3dg.Load(File.ReadAllBytes(args[1]));
        foreach (var geom in g.Geoms.Where(x => x.Name == args[2]))
            for (int pi = 0; pi < geom.Prims.Count; pi++)
            {
                var p = geom.Prims[pi];
                var r = Enumerable.Range(0, p.Pos.Length / 3).Select(i => (x: p.Pos[i * 3], r: MathF.Sqrt(p.Pos[i * 3 + 1] * p.Pos[i * 3 + 1] + p.Pos[i * 3 + 2] * p.Pos[i * 3 + 2]))).ToList();
                Console.WriteLine($"prim {pi}: r {string.Join(" ", r.Select(v => v.r.ToString("F3")).Distinct().OrderBy(s => s).Take(30))}");
                Console.WriteLine($"   x {string.Join(" ", r.Select(v => v.x.ToString("F3")).Distinct().OrderBy(s => s).Take(30))}");
            }
        break;
    }
    case "longtris":
    {
        // longtris <file.3dg> <object> <maxEdge> : triangles with an edge longer than maxEdge, with their raw index positions
        var g = Geo3dg.Load(File.ReadAllBytes(args[1]));
        float maxE = float.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture);
        foreach (var geom in g.Geoms.Where(x => x.Name == args[2]))
            for (int pi = 0; pi < geom.Prims.Count; pi++)
            {
                var p = geom.Prims[pi];
                System.Numerics.Vector3 P(int i) => new(p.Pos[i * 3], p.Pos[i * 3 + 1], p.Pos[i * 3 + 2]);
                var bad = p.Tris.Select((t, k) => (t, k)).Where(x => (P(x.t.A) - P(x.t.B)).Length() > maxE || (P(x.t.B) - P(x.t.C)).Length() > maxE || (P(x.t.A) - P(x.t.C)).Length() > maxE).ToList();
                if (bad.Count == 0) continue;
                int nv = p.Pos.Length / 3;
                Console.WriteLine($"prim {pi}: verts {nv}, tris {p.Tris.Count}, long {bad.Count}: " + string.Join(" ", bad.Take(12).Select(x => $"#{x.k}({x.t.A},{x.t.B},{x.t.C})")));
            }
        break;
    }
    case "allcars":
    {
        // allcars <gameDir> : open every car (body + rims + tyres + materials), report failures and warnings
        var gidx = GameIndex.Open(args[1]);
        var list = gidx.Models().Where(e => { var p = e.Short.Split('/'); int i = Array.FindIndex(p, x => x == "cars" || x == "bikes" && gidx.IsTdu1); return i >= 0 && p.Length == i + 4 && p[^1] == p[i + 2] + ".3dg" && p[i - 1] == "vehicules"; })
            .GroupBy(e => e.Short).Select(g => g.First()).OrderBy(e => e.Short).ToList();
        int ok = 0, fail = 0, warnCars = 0, noRim = 0, geoWarn = 0, missingMat = 0, missingTex = 0, slots = 0;
        foreach (var e in list)
        {
            try
            {
                var cm = CarLoader.Open(gidx, e);
                ok++;
                if (cm.RimName == "") noRim++;
                if (cm.Warnings.Count > 0) { warnCars++; Console.WriteLine($"  WARN {e.Short}: {string.Join("; ", cm.Warnings.Take(3))}"); }
                geoWarn += cm.Geo.Warnings.Count;
                foreach (var gw in cm.Geo.Warnings.Take(2)) Console.WriteLine($"  GEO {e.Short}: {gw}");
                if (cm.RimName == "") Console.WriteLine($"  NORIM {e.Short}");
                foreach (var pm in cm.Meshes.Where(m => m.Lod >= 0))
                    for (int i = 0; i < pm.Geom.Prims.Count; i++)
                    {
                        var mat = pm.MaterialOf(i);
                        if (mat == null) { missingMat++; continue; }
                        foreach (var s in mat.Slots.Where(s => s.TexKey != 0)) { slots++; if (pm.Look.Texture(s.TexKey) == null) missingTex++; }
                    }
            }
            catch (Exception ex) { fail++; Console.WriteLine($"  FAIL {e.Short}: {ex.Message}"); }
        }
        Console.WriteLine($"{list.Count} cars: ok {ok}, failed {fail}, with warnings {warnCars}, no rim {noRim}, geometry warnings {geoWarn}, prims without material {missingMat}, texture slots {slots}, not found {missingTex}");
        break;
    }
    case "names":
    {
        // names <gameDir> : open every car and list the 8-byte names that are neither plain text nor in Names' list
        var gidx = GameIndex.Open(args[1]);
        foreach (var e in gidx.Models().Where(e => { var p = e.Short.Split('/'); int i = Array.IndexOf(p, "cars"); return i >= 0 && p.Length == i + 4 && p[i - 1] == "vehicules"; }).GroupBy(e => e.Short).Select(g => g.First()))
            try { CarLoader.Open(gidx, e); } catch (Exception ex) { Console.WriteLine($"# {e.Short}: {ex.Message}"); }
        foreach (var (k, c) in Names.Unresolved.OrderByDescending(x => x.Value)) Console.WriteLine($"{k:X16} {c} {Names.Text(k)}");
        break;
    }
    case "vbprobe":
    {
        // vbprobe <gameDir> : for every DXVB with an unusual layout, the stream-0 strides where every position w is 1.0
        var gidx = GameIndex.Open(args[1]);
        var seen = new HashSet<string>();
        foreach (var e in gidx.Models().Where(e => e.Short.Contains("/vehicules/cars/")))
        {
            var d = gidx.Read(e);
            RealFile rf; try { rf = RealFile.Load(d); } catch { continue; }
            var vba = rf.Chunks.FirstOrDefault(c => c.Tag == "VBA.");
            if (vba == null) continue;
            foreach (var c in vba.Children)
            {
                int o = c.Offset, n = (int)Xmbf.U32(d, o + 16), layout = Xmbf.U16(d, o + 0x2C);
                string decl = string.Join(" ", Enumerable.Range(0, 8).Select(i => $"{d[o + 20 + i * 2]:X2}{d[o + 21 + i * 2]:X2}"));
                if (layout == 0x4001 && d[o + 34] == 0) continue;
                string key = layout.ToString("X4") + " " + decl;
                if (!seen.Add(key)) continue;
                var ok = new List<int>();
                for (int s0 = 8; s0 <= 64; s0 += 4)
                {
                    if (0x30 + n * s0 > c.Size) break;
                    bool all = true;
                    for (int v = 0; v < n && all; v++) all = Xmbf.U16(d, o + 0x30 + v * s0 + 6) == 0x3C00;
                    if (all) ok.Add(s0);
                }
                int total = n > 0 ? (c.Size - 0x30) / n : 0;
                Console.WriteLine($"{key}  n {n,5} bytes/vertex ~{total}  stream0 stride candidates {string.Join(",", ok)}  {e.Short}");
            }
        }
        break;
    }
    case "export":
    {
        // export <gameDir> <car regex> <outDir> [fbx|glb|obj|all] [paint search] : body + rims + tyres + interior, LOD 0/1/2
        var gidx = GameIndex.Open(args[1]);
        var rxe = new System.Text.RegularExpressions.Regex(args[2], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var model = gidx.Models().First(e => rxe.IsMatch(e.Short));
        string fmt = args.Length > 4 ? args[4] : "all";
        var car = CarLoader.Open(gidx, model);
        CarModel? inter = null;
        if (gidx.Entries.FirstOrDefault(e => e.Short == model.Short.Replace(".3dg", "_i.3dg")) is { } ie && gidx.Sibling(ie, ".3dd") != null)
        {
            inter = CarLoader.Open(gidx, ie, wheels: false);
            foreach (var m in inter.Meshes) m.Path = "INTERIOR/" + m.Path;
        }
        Material? paint = null;
        if (args.Length > 5 && gidx.Entries.FirstOrDefault(e => e.Short == model.Short.Replace(".3dg", "_color.2dm")) is { } ce)
            paint = Mat2dm.Load(gidx.Read(ce)).Materials.FirstOrDefault(m => LookRules.IsPaint(m) && m.Label.Contains(args[5], StringComparison.OrdinalIgnoreCase));
        string nm = Path.GetFileNameWithoutExtension(model.Short), dir = Path.Combine(args[3], nm);
        var lods = new[] { 0, 1, 2 };
        if (fmt is "fbx" or "all") Console.WriteLine("FBX  " + SceneExport.Write(car, inter, Path.Combine(dir, "fbx"), nm, lods, false, paint));
        if (fmt is "glb" or "all") Console.WriteLine("GLB  " + SceneExport.Write(car, inter, Path.Combine(dir, "gltf"), nm, lods, true, paint));
        if (fmt is "obj" or "all") Console.WriteLine("OBJ  " + ObjExport.Write(car, inter, Path.Combine(dir, "obj"), nm, lods, paint));
        Console.WriteLine($"paint {paint?.Label ?? "model default"}, rim {car.RimName}, tyre {car.TireName}");
        break;
    }
    case "exportall":
    {
        // exportall <gameDir> <outDir> [fbx|glb|obj|all] : every car (body + rims + tyres + interior), checked on re-read
        var gidx = GameIndex.Open(args[1]);
        string fmt = args.Length > 3 ? args[3] : "all";
        var cars = gidx.Models().Where(e => { var p = e.Short.Split('/'); int i = Array.IndexOf(p, "cars"); return i >= 0 && p.Length == i + 4 && p[^1] == p[i + 2] + ".3dg" && p[i - 1] == "vehicules"; })
            .GroupBy(e => e.Short).Select(g => g.First()).OrderBy(e => e.Short).ToList();
        int ok = 0, fail = 0;
        foreach (var model in cars)
        {
            string nm = Path.GetFileNameWithoutExtension(model.Short), dir = Path.Combine(args[2], nm);
            try
            {
                var car = CarLoader.Open(gidx, model);
                CarModel? inter = null;
                if (gidx.Entries.FirstOrDefault(e => e.Short == model.Short.Replace(".3dg", "_i.3dg")) is { } ie && gidx.Sibling(ie, ".3dd") != null)
                {
                    inter = CarLoader.Open(gidx, ie, wheels: false);
                    foreach (var m in inter.Meshes) m.Path = "INTERIOR/" + m.Path;
                }
                var lods = new[] { 0, 1, 2 };
                var r = new List<string>();
                if (fmt is "fbx" or "all") r.Add(SceneExport.Write(car, inter, Path.Combine(dir, "fbx"), nm, lods, false));
                if (fmt is "glb" or "all") r.Add(SceneExport.Write(car, inter, Path.Combine(dir, "gltf"), nm, lods, true));
                if (fmt is "obj" or "all") r.Add(ObjExport.Write(car, inter, Path.Combine(dir, "obj"), nm, lods));
                bool bad = r.Any(x => x.Contains("check:") && !(x.Contains("check: OK") || System.Text.RegularExpressions.Regex.IsMatch(x, @"(\d+) meshes, (\d+) triangles.*check: \d+ models, \1 meshes, \2 triangles")));
                if (bad) { fail++; Console.WriteLine($"  CHECK {nm}: {string.Join(" | ", r)}"); } else ok++;
            }
            catch (Exception ex) { fail++; Console.WriteLine($"  FAIL {nm}: {ex.Message}"); }
            Console.Error.Write($"\r{ok + fail}/{cars.Count} {nm}                    ");
        }
        Console.WriteLine($"\n{cars.Count} cars exported ({fmt}): ok {ok}, failed {fail}");
        break;
    }
    default:
        Console.WriteLine("unknown command"); return 1;
}
return 0;

static partial class Hex
{
    public static void Dump(TextWriter w, byte[] b, int n, long baseOff)
    {
        for (int i = 0; i < n; i += 16)
        {
            var sb = new StringBuilder($"{baseOff + i:X8}: ");
            for (int j = 0; j < 16; j++) sb.Append(i + j < n ? $"{b[i + j]:X2}" + (j % 4 == 3 ? "  " : " ") : "   ");
            for (int j = 0; j < 16 && i + j < n; j++) { byte c = b[i + j]; sb.Append(c >= 0x20 && c < 0x7F ? (char)c : '.'); }
            w.WriteLine(sb);
        }
    }
}
