// enth - Enthusia Professional Racing (PS2, SLES-53125) research harness.
// Input folder (read-only): E:\DEV\ENTHUSIA. Output: E:\DEV\ENTHUSIA\out.
using System.Text;

static class Program
{
    static int Main(string[] args)
    {
        if (args.Length == 0) { Console.WriteLine("commands: elf <elf> | vol <D000> <D001> <outTxt>"); return 1; }
        switch (args[0])
        {
            case "elf": Elf.Dump(args[1]); return 0;
            case "vol": Vol.Survey(args[1], args[2], args[3]); return 0;
            case "pak": Vol.PakSurvey(args[1], args[2], args[3]); return 0;
            case "vif": Console.Write(Vif.Dump(File.ReadAllBytes(args[1]), (int)Hex(args[2]), args.Length > 3 ? int.Parse(args[3]) : 80)); return 0;
            case "pcobj":
                {   // pcobj <pc> <out.obj> [png|-] [slots a-b | all]
                    int a0 = 0, a1 = 999;
                    if (args.Length > 4 && args[4] != "all") { var rr = args[4].Split('-'); a0 = int.Parse(rr[0]); a1 = int.Parse(rr[^1]); }
                    int n = PcModel.ExportObj(args[1], a0, a1, args[2], args.Length > 3 && args[3] != "-" ? args[3] : null, true);
                    Console.WriteLine($"written {args[2]} ({n} tris)");
                    return 0;
                }
            case "cars":
                {   // cars <cars dir (out\vol\cars_A)> <out dir> : per car LOD0..3 OBJ (without shadow slot) + LOD0 PNG
                    Directory.CreateDirectory(args[2]);
                    var log = new StringBuilder("car\tlod0\tlod1\tlod2\tlod3\n");
                    foreach (var dir in Directory.GetDirectories(args[1]).OrderBy(d => d))
                    {
                        string pc = Path.Combine(dir, "000.pc"); if (!File.Exists(pc)) continue;
                        string name = Path.GetFileName(dir), od = Path.Combine(args[2], name); Directory.CreateDirectory(od);
                        var counts = new List<int>();
                        for (int l = 0; l < 4; l++)
                            counts.Add(PcModel.ExportObj(pc, l * 16, l * 16 + 14, Path.Combine(od, $"lod{l}.obj"), l == 0 ? Path.Combine(args[2], name + ".png") : null, false));
                        log.AppendLine($"{name}\t{string.Join('\t', counts)}");
                        Console.WriteLine($"{name}: {string.Join(' ', counts)}");
                    }
                    File.WriteAllText(Path.Combine(args[2], "cars_export.tsv"), log.ToString(), new UTF8Encoding(true));
                    return 0;
                }
            case "tracks":
                {   // tracks <tracks dir (out\vol\tracks)> <out dir> : one OBJ + top map PNG per track file
                    Directory.CreateDirectory(args[2]);
                    var log = new StringBuilder("index\ttris\tnodes\tsize_x\tsize_z\n");
                    foreach (var dir in Directory.GetDirectories(args[1]).OrderBy(d => d))
                    {
                        string pc = Path.Combine(dir, "000.pc"); if (!File.Exists(pc)) continue;
                        string name = Path.GetFileName(dir);
                        var pm = new PcModel(File.ReadAllBytes(pc));
                        if (pm.Tag != "BG06") { Console.WriteLine($"{name}: {pm.Tag} skipped"); continue; }
                        int n = PcModel.ExportObj(pc, 0, 999, Path.Combine(args[2], name + ".obj"), Path.Combine(args[2], name + ".png"), false);
                        var lo = new System.Numerics.Vector3(float.MaxValue); var hi = -lo;
                        foreach (var nd in pm.Nodes.Skip(1)) { lo = System.Numerics.Vector3.Min(lo, nd.BMin); hi = System.Numerics.Vector3.Max(hi, nd.BMax); }
                        log.AppendLine($"{name}\t{n}\t{pm.Nodes.Count}\t{hi.X - lo.X:F0}\t{hi.Z - lo.Z:F0}");
                        Console.WriteLine($"{name}: {n} tris, {pm.Nodes.Count} nodes, {hi.X - lo.X:F0} x {hi.Z - lo.Z:F0} m");
                    }
                    File.WriteAllText(Path.Combine(args[2], "tracks_export.tsv"), log.ToString());
                    return 0;
                }
            case "csl":
                {   // csl <tracks dir> : course-line block (sub-file with first u32 = 5, block 0 tag "CSL") -> length float at +0x30
                    foreach (var dir in Directory.GetDirectories(args[1]).OrderBy(d => d))
                    {
                        foreach (var f in Directory.GetFiles(dir))
                        {
                            var b = File.ReadAllBytes(f);
                            if (b.Length < 0x70 || BitConverter.ToInt32(b, 0) != 5) continue;
                            int o = BitConverter.ToInt32(b, 4);
                            if (o + 0x40 > b.Length || Encoding.ASCII.GetString(b, o, 3) != "CSL") continue;
                            Console.WriteLine($"{Path.GetFileName(dir)}\tlen {BitConverter.ToSingle(b, o + 0x30),9:F1}\tn {BitConverter.ToInt32(b, o + 0x34),4}\t{BitConverter.ToInt32(b, o + 0x38)}\t{BitConverter.ToInt32(b, o + 0x3C)}");
                        }
                    }
                    return 0;
                }
            case "gs02":
                {   // gs02 <pc> : texture table after the geometry
                    var b = File.ReadAllBytes(args[1]); var pm = new PcModel(b);
                    Console.Write(new Gs02(b, pm.GeomEnd).Dump()); return 0;
                }
            case "gspk":
                {   // gspk <pc> : DMA/GIF packets of the texture data
                    var b = File.ReadAllBytes(args[1]); var pm = new PcModel(b); var g = new Gs02(b, pm.GeomEnd);
                    var log = new StringBuilder();
                    GsPackets.Walk(b, g.Start + g.TableSize, b.Length, log);
                    Console.Write(log); return 0;
                }
            case "gshdr":
                {   // gshdr <carsdir> : GS02 header u16 +6 / +0xC / +0xE against the upload height (blocks)
                    foreach (var d in Directory.GetDirectories(args[1]).OrderBy(x => x))
                    {
                        string f = Path.Combine(d, "000.pc"); if (!File.Exists(f)) continue;
                        var b = File.ReadAllBytes(f); Gs02 g; try { g = new Gs02(b, new PcModel(b).GeomEnd); } catch { continue; }
                        int s = g.Start, h6 = BitConverter.ToUInt16(b, s + 6), hc = BitConverter.ToUInt16(b, s + 0xC), he = BitConverter.ToUInt16(b, s + 0xE);
                        var ups = GsPackets.Walk(b, s + g.TableSize, b.Length, null);
                        int upb = ups.Sum(u => u.W * u.H * 4 / 256);
                        int rt = g.Texs.Where(t => t.Tbp == 0x3FFF).Sum(t => Math.Max(1, t.Bytes / 256));
                        int End(int bpp) => g.Texs.Where(t => t.Tbp != 0x3FFF && t.Bpp == bpp).Select(t => t.Tbp + Math.Max(1, t.Bytes / 256)).DefaultIfEmpty(0).Max();
                        int e4 = End(4), e8 = End(8), other = g.Texs.Count(t => t.Bpp != 4 && t.Bpp != 8), bufs = g.Texs.Count(g.IsRuntimeBuffer);
                        int cl = g.Texs.Where(t => t.Bpp <= 8 && t.Tbp != 0x3FFF).Select(t => Gs02.ClutCbp(t, b) + 4).DefaultIfEmpty(0).Max();
                        string bad = (h6 + hc + he != upb ? " SUM" : "") + (e4 > hc ? " OVER4" : "") + (e8 > he ? " OVER8" : "") + (cl > h6 ? " CLUT" : "") + (other > 0 ? $" PSM?{other}" : "") + (bufs > 0 ? $" BUF{bufs}" : "");
                        Console.WriteLine($"{h6:X3} {hc:X3} {he:X3} upload {upb:X3} end4 {e4:X3} end8 {e8:X3} clutEnd {cl:X3} rt {rt:X3}{bad}  {Path.GetFileName(d)}");
                    }
                    return 0;
                }
            case "alphas":
                {   // alphas <pc> : per texture, PS2 alpha histogram (0x80 = opaque) in 8 bins + share of texels under 0x40
                    var b = File.ReadAllBytes(args[1]); var g2 = new Gs02(b, new PcModel(b).GeomEnd); var gm = g2.LoadMemory();
                    foreach (var t in g2.Texs)
                    {
                        var px = g2.Decode(t, gm, -1, 0); if (px == null) continue;
                        var h = new int[9]; for (int i = 3; i < px.Length; i += 4) h[Math.Min(8, px[i] / 32)]++;
                        int n = px.Length / 4;
                        Console.WriteLine($"t{t.Index:D2} {t.W}x{t.H}/{t.Bpp}  " + string.Join(' ', h.Select(c => (100 * c / n).ToString().PadLeft(3))));
                    }
                    return 0;
                }
            case "gsmap":
                {   // gsmap <pc> [tb hex] : per block: non-zero words, owner texture (tbp+tb) and CLUT users
                    var b = File.ReadAllBytes(args[1]); var pm = new PcModel(b); var g2 = new Gs02(b, pm.GeomEnd);
                    int tb = args.Length > 2 ? (int)Hex(args[2]) : g2.TexBase; var gm = g2.LoadMemory();
                    for (int blk = 0; blk < 0x400; blk++)
                    {
                        int nz = 0; for (int w = 0; w < 64; w++) if (BitConverter.ToUInt32(gm.M, blk * 256 + w * 4) != 0) nz++;
                        var own = g2.Texs.Where(t => t.Tbp != 0x3FFF && blk >= t.Tbp + tb && blk < t.Tbp + tb + Math.Max(1, t.Bytes / 256)).Select(t => "t" + t.Index);
                        var clu = g2.Texs.Where(t => t.Tbp != 0x3FFF && t.Bpp <= 8 && blk >= Gs02.ClutCbp(t, b) && blk < Gs02.ClutCbp(t, b) + 4).Select(t => "c" + t.Index);
                        string s = string.Join(' ', own.Concat(clu));
                        if (nz > 0 || s.Length > 0) Console.WriteLine($"{blk:X3} nz {nz,2} {s}");
                    }
                    return 0;
                }
            case "tex":
                {   // tex <pc> <outdir> [clutBase hex] : every texture to PNG (+ gsmem.png = uploaded area seen as CT32 64 px wide)
                    var b = File.ReadAllBytes(args[1]); var pm = new PcModel(b); var g2 = new Gs02(b, pm.GeomEnd);
                    int cb = args.Length > 3 ? (int)Hex(args[3]) : 0; int tb = args.Length > 4 ? (int)Hex(args[4]) : -1;
                    var gm = g2.LoadMemory(); Directory.CreateDirectory(args[2]);
                    var dump = new byte[64 * 736 * 4];
                    for (int y = 0; y < 736; y++) for (int x = 0; x < 64; x++) { uint c = gm.Read32(0, 1, x, y); int p = (y * 64 + x) * 4; dump[p] = (byte)c; dump[p + 1] = (byte)(c >> 8); dump[p + 2] = (byte)(c >> 16); dump[p + 3] = 255; }
                    Preview.WritePng(Path.Combine(args[2], "gsmem.png"), dump, 64, 736, 4);
                    int ok = 0, cell = 128, cols = 8, rows = (g2.Count + cols - 1) / cols;
                    var sheet = new byte[cols * cell * rows * cell * 3];
                    for (int i = 0; i < sheet.Length; i += 3) { sheet[i] = 255; sheet[i + 1] = 0; sheet[i + 2] = 255; }
                    foreach (var t in g2.Texs)
                    {
                        var px = g2.Decode(t, gm, tb, cb);
                        if (px == null) continue;
                        Preview.WritePng(Path.Combine(args[2], $"t{t.Index:D2}_{t.W}x{t.H}_{t.Bpp}.png"), px, t.W, t.H, 4); ok++;
                        int ox = (t.Index % cols) * cell, oy = (t.Index / cols) * cell;
                        for (int y = 1; y < cell - 1; y++) for (int x = 1; x < cell - 1; x++)
                            {
                                int sx = x * t.W / cell, sy = y * t.H / cell, s = (sy * t.W + sx) * 4, d = ((oy + y) * cols * cell + ox + x) * 3;
                                int a = px[s + 3], bg = ((x / 8 + y / 8) & 1) != 0 ? 200 : 120;
                                for (int k = 0; k < 3; k++) sheet[d + k] = (byte)((px[s + k] * a + bg * (255 - a)) / 255);
                            }
                    }
                    Preview.WritePng(Path.Combine(args[2], "_sheet.png"), sheet, cols * cell, rows * cell);
                    Console.WriteLine($"{ok}/{g2.Count} textures -> {args[2]}"); return 0;
                }
            case "mats":
                {   // mats <pc> : material table (chunk +0x1C, 0x40 bytes each) + every batch material header with use count
                    var b = File.ReadAllBytes(args[1]); var pm = new PcModel(b);
                    int mt = BitConverter.ToInt32(b, 0x3C) + 0x20, mc = BitConverter.ToUInt16(b, 0x32);
                    Console.WriteLine($"material table at {mt:X}, count {mc}");
                    for (int i = 0; i < mc; i++)
                    {
                        int p = mt + i * 0x40;
                        Console.WriteLine($"m{i,3}: {string.Join(' ', Enumerable.Range(0, 32).Select(k => BitConverter.ToUInt16(b, p + k * 2).ToString("X4")))}");
                    }
                    var hdr = new Dictionary<string, int>();
                    var starts = pm.Nodes.Select(n => n.DataOff).OrderBy(x => x).ToList();
                    foreach (var nd in pm.Nodes)
                    {
                        int end = starts.FirstOrDefault(s => s > nd.DataOff, pm.GeomEnd);
                        foreach (var c in Vif.Walk(b, nd.DataOff, end, out _).Where(c => c.Op == 0xFE))
                        {
                            int n = b[c.Pos + 3];
                            string k = $"id {BitConverter.ToUInt16(b, c.Pos):X4} kind {b[c.Pos + 2]} vals {string.Join(',', Enumerable.Range(0, n).Select(j => BitConverter.ToUInt16(b, c.Pos + 4 + j * 2)))}";
                            hdr[k] = hdr.GetValueOrDefault(k) + 1;
                        }
                    }
                    foreach (var kv in hdr.OrderBy(k => k.Key)) Console.WriteLine($"{kv.Value,4} x {kv.Key}");
                    return 0;
                }
            case "matuse":
                {   // matuse <pc> [slotA-slotB] : per node -> materials (all header vals) -> texture index, size, runtime?
                    var b = File.ReadAllBytes(args[1]); var pm = new PcModel(b); var g2 = new Gs02(b, pm.GeomEnd);
                    int a0 = 0, a1 = 999; if (args.Length > 2) { var rr = args[2].Split('-'); a0 = int.Parse(rr[0]); a1 = int.Parse(rr[^1]); }
                    var starts = pm.Nodes.Select(n => n.DataOff).OrderBy(x => x).ToList();
                    foreach (var nd in pm.Nodes.Where(n => n.Index >= a0 && n.Index <= a1))
                    {
                        int end = starts.FirstOrDefault(s => s > nd.DataOff, pm.GeomEnd);
                        var seen = new SortedSet<string>();
                        foreach (var c in Vif.Walk(b, nd.DataOff, end, out _).Where(c => c.Op == 0xFE))
                        {
                            int n = b[c.Pos + 3];
                            seen.Add(string.Join(" + ", Enumerable.Range(0, n).Select(j => { int mi = BitConverter.ToUInt16(b, c.Pos + 4 + j * 2), ti = pm.MaterialTexture(mi); var t = ti >= 0 && ti < g2.Count ? g2.Texs[ti] : null; return $"m{mi}->t{ti}{(t == null ? "" : $"({t.W}x{t.H}/{t.Bpp}{(t.Tbp == 0x3FFF ? " RUNTIME" : "")})")}"; })));
                        }
                        Console.WriteLine($"{PcModel.SlotName(nd.Index)}: {string.Join(" | ", seen)}");
                    }
                    return 0;
                }
            case "montage":
                {   // montage <out.png> <cols> <cell> <png...>
                    Preview.Montage(args.Skip(4).ToList(), args[1], int.Parse(args[2]), int.Parse(args[3]));
                    Console.WriteLine($"written {args[1]}"); return 0;
                }
            case "fdump":
                {   // fdump <file> [file2...] : offset, u32, float columns side by side
                    var fs = args.Skip(1).Select(File.ReadAllBytes).ToList();
                    for (int o = 0; o + 4 <= fs.Max(f => f.Length); o += 4)
                    {
                        var sbx = new StringBuilder($"{o:X3}");
                        foreach (var f in fs) sbx.Append(o + 4 <= f.Length ? $"  {BitConverter.ToUInt32(f, o):X8} {BitConverter.ToSingle(f, o),10:G5}" : "");
                        Console.WriteLine(sbx);
                    }
                    return 0;
                }
            case "pcnodes": Console.Write(new PcModel(File.ReadAllBytes(args[1])).NodeTable()); return 0;
            case "objview": ObjView.Render(args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 512); return 0; // objview <obj> <out.png> [size]
            case "paints":
                {   // paints <cars dir> : per car the colour file found (set A 005, set B 003) and its entries
                    int ok = 0, all = 0;
                    foreach (var dir in Directory.GetDirectories(args[1]).OrderBy(d => d))
                    {
                        if (!File.Exists(Path.Combine(dir, "000.pc"))) continue;
                        all++;
                        var f = PcModel.ColourFile(dir); var p = PcModel.ReadPaints(dir);
                        if (p.Count > 0) ok++;
                        Console.WriteLine($"{Path.GetFileName(dir)}\t{(f == null ? "-" : Path.GetFileName(f))}\t{p.Count}\t{string.Join(" | ", p.Select(x => $"{x.name} {x.r:X2}{x.g:X2}{x.b:X2}"))}");
                    }
                    Console.WriteLine($"{ok} of {all} cars with a colour file");
                    return 0;
                }
            case "pcmats":Console.Write(new PcModel(File.ReadAllBytes(args[1])).MaterialDump()); return 0;
            case "pcbatch": Console.Write(PcModel.BatchReport(args[1], args.Length > 2 ? int.Parse(args[2]) : 0, args.Length > 3 ? int.Parse(args[3]) : 15)); return 0;
            case "extractall": Vol.ExtractAll(args[1], args[2], args[3], args[4]); return 0;
            case "pakstr":
                {   // pakstr <D000> <D001> <first-last> <out.txt> : ASCII names inside PAK children (except child 0)
                    var e = Vol.Index(args[1]); var r = args[3].Split('-');
                    using var fs = File.OpenRead(args[2]);
                    var sb = new StringBuilder();
                    for (int i = int.Parse(r[0]); i <= int.Parse(r[1]); i++)
                    {
                        if (e[i + 1] == e[i]) continue;
                        var b = Vol.ReadFile(fs, e, i); var p = Vol.Pak(b);
                        var names = new List<string>();
                        if (p != null)
                            foreach (var (o, s) in p.Skip(1))
                            {
                                if (o < 0 || s <= 0 || o + s > b.Length) continue;
                                int st = -1;
                                for (int k = o; k <= o + s; k++)
                                {
                                    bool ok = k < o + s && b[k] >= 32 && b[k] < 127;
                                    if (ok) { if (st < 0) st = k; continue; }
                                    if (st >= 0 && k - st >= 4 && k < b.Length && b[k] == 0) names.Add(Encoding.ASCII.GetString(b, st, k - st));
                                    st = -1;
                                }
                            }
                        sb.AppendLine($"{i}\t{string.Join(" | ", names)}");
                    }
                    File.WriteAllText(args[4], sb.ToString()); Console.WriteLine($"written {args[4]}");
                    return 0;
                }
            case "extract": Vol.Extract(args[1], args[2], args[3], args.Length > 4 ? args[4] : null); return 0;
            case "strings": Strs(args[1], int.Parse(args[2]), args[3]); return 0;
            case "dis":
                {   // dis <elf> <va> <bytes|func>
                    var im = new Image(args[1]); uint va = Hex(args[2]);
                    uint end = args.Length > 3 && args[3] != "func" ? va + Hex(args[3]) : FuncEnd(im, va);
                    Console.Write(im.DisRange(va, end)); return 0;
                }
            case "xref":
                {   // xref <elf> <va> [mask]
                    var im = new Image(args[1]);
                    foreach (var l in im.Xrefs(Hex(args[2]), args.Length > 3 ? Hex(args[3]) : 0xFFFFFFFF)) Console.WriteLine(l);
                    return 0;
                }
            case "names":
                {   // names <elf> <regex>
                    var im = new Image(args[1]); var rx = new System.Text.RegularExpressions.Regex(args[2]);
                    foreach (var kv in im.Names) if (rx.IsMatch(kv.Value)) Console.WriteLine($"{kv.Key:X8} {kv.Value}");
                    return 0;
                }
            case "off":
                {   // off <elf> <hexoffset> : every load/store using that displacement, grouped by function
                    var im = new Image(args[1]); short d = (short)Hex(args[2]);
                    foreach (var s in im.Secs.Where(s => s.Type == 1 && s.Addr != 0 && (s.Name == ".text" || s.Name.StartsWith(".gnu.linkonce.t."))))
                        for (uint pc = s.Addr; pc < s.Addr + s.Size; pc += 4)
                        {
                            uint w = im.U32(pc), op = w >> 26;
                            if (op >= 32 && op <= 63 && (short)(w & 0xFFFF) == d) Console.WriteLine($"{pc:X8} {im.FnLabel(pc),-50} {Mips.Dis(w, pc)}");
                        }
                    return 0;
                }
            case "imm":
                {   // imm <elf> <decimal> : addiu/addi/ori/slti(u) with that immediate
                    var im = new Image(args[1]); int v = int.Parse(args[2]);
                    foreach (var s in im.Secs.Where(s => s.Type == 1 && s.Addr != 0 && (s.Name == ".text" || s.Name.StartsWith(".gnu.linkonce.t."))))
                        for (uint pc = s.Addr; pc < s.Addr + s.Size; pc += 4)
                        {
                            uint w = im.U32(pc), op = w >> 26;
                            if (op is >= 8 and <= 13 && (short)(w & 0xFFFF) == v) Console.WriteLine($"{pc:X8} {im.FnLabel(pc),-50} {Mips.Dis(w, pc)}");
                        }
                    return 0;
                }
            case "calls":
                {   // calls <elf> <va> : jal targets inside a function
                    var im = new Image(args[1]); uint va = Hex(args[2]); uint end = FuncEnd(im, va);
                    for (uint pc = va; pc < end; pc += 4) { uint w = im.U32(pc); if (w >> 26 == 3) { uint t = (pc & 0xF0000000) | ((w & 0x3FFFFFF) << 2); Console.WriteLine($"{pc:X8} -> {t:X8} {im.NameAt(t)}"); } }
                    return 0;
                }
            case "cartable":
                {   // cartable <elf> <va of any entry> <out.tsv> : 16-byte rows {jpName*, enName*, id, kind}
                    System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
                    var sj = System.Text.Encoding.GetEncoding(932);
                    var im = new Image(args[1]); uint va = Hex(args[2]);
                    bool Row(uint a) => im.Str(im.U32(a)) != null && im.Str(im.U32(a + 4)) != null && im.U32(a + 8) < 0x10000;
                    uint s = va; while (Row(s - 16)) s -= 16;
                    uint e = va; while (Row(e)) e += 16;
                    var sb = new System.Text.StringBuilder("row\taddr\tid\tkind\tname\tname_jp\n");
                    int i = 0;
                    for (uint a = s; a < e; a += 16, i++)
                    {
                        int o = im.Off(im.U32(a)); int z = o; while (im.File[z] != 0) z++;
                        sb.Append($"{i}\t{a:X8}\t{im.U32(a + 8)}\t{im.U32(a + 12)}\t{SjAt(im, im.U32(a + 4), sj)}\t{sj.GetString(im.File, o, z - o)}\n");
                    }
                    File.WriteAllText(args[3], sb.ToString(), new System.Text.UTF8Encoding(true));
                    Console.WriteLine($"table {s:X8}..{e:X8}, {i} rows -> {args[3]}");
                    foreach (var l in im.Xrefs(s)) Console.WriteLine("  ref start: " + l);
                    return 0;
                }
            case "words":
                {   // words <elf> <va> <count> : u32 + float + pointed string
                    var im = new Image(args[1]); uint va = Hex(args[2]); int n = int.Parse(args[3]);
                    for (int i = 0; i < n; i++) { uint a = (uint)(va + i * 4); uint v = im.U32(a); Console.WriteLine($"{a:X8}: {v:X8} {BitConverter.ToSingle(BitConverter.GetBytes(v)),12:G6}  {im.Describe(v)}"); }
                    return 0;
                }
        }
        Console.WriteLine("unknown command"); return 1;
    }

    // Shift-JIS string at va; full-width roman numerals/letters folded to ASCII (Ⅱ -> II, Ｒ -> R).
    static string SjAt(Image im, uint va, Encoding sj)
    {
        int o = im.Off(va), z = o; while (im.File[z] != 0) z++;
        var s = sj.GetString(im.File, o, z - o).Normalize(NormalizationForm.FormKC);
        return s;
    }

    static uint Hex(string s) => Convert.ToUInt32(s.StartsWith("0x") ? s[2..] : s, 16);

    // Function end = first "jr ra" + delay slot after which the next word looks like a new prologue / name.
    static uint FuncEnd(Image im, uint va)
    {
        var f = im.FdeOf(va); if (f != null) return f.Value.start + f.Value.size;
        for (uint pc = va; pc < va + 0x10000; pc += 4)
        {
            if (pc != va && im.Names.ContainsKey(pc)) return pc;
            if (im.U32(pc) == 0x03E00008)
            {
                uint nx = pc + 8, w = im.U32(nx);
                if (im.Names.ContainsKey(nx) || (w & 0xFFFF0000) == 0x27BD0000 && (short)(w & 0xFFFF) < 0) return nx;
            }
        }
        return va + 0x400;
    }

    // ASCII strings with file offset (and ELF vaddr when the file is an ELF).
    static void Strs(string path, int min, string outTxt)
    {
        var b = File.ReadAllBytes(path);
        List<Elf.Sec>? secs = b.Length > 4 && b[0] == 0x7F && b[1] == 'E' ? Elf.Sections(b) : null;
        var sb = new StringBuilder();
        int start = -1;
        for (int i = 0; i <= b.Length; i++)
        {
            bool ok = i < b.Length && b[i] >= 32 && b[i] < 127;
            if (ok) { if (start < 0) start = i; continue; }
            if (start >= 0 && i - start >= min)
            {
                string va = "";
                if (secs != null)
                {
                    var s = secs.FirstOrDefault(s => s.Addr != 0 && s.Type == 1 && start >= s.Off && start < s.Off + s.Size);
                    if (s != null) va = $" va {s.Addr + (start - s.Off):X8} {s.Name}";
                    if (s != null && s.Name.StartsWith(".gnu.linkonce")) { start = -1; continue; }
                }
                sb.AppendLine($"{start:X8}{va} {Encoding.ASCII.GetString(b, start, i - start)}");
            }
            start = -1;
        }
        File.WriteAllText(outTxt, sb.ToString());
        Console.WriteLine($"written {outTxt}");
    }
}

static class Elf
{
    public record Sec(string Name, uint Type, uint Addr, uint Off, uint Size, uint Link, uint EntSize);

    public static List<Sec> Sections(byte[] b)
    {
        uint shoff = BitConverter.ToUInt32(b, 0x20);
        int shentsize = BitConverter.ToUInt16(b, 0x2E), shnum = BitConverter.ToUInt16(b, 0x30), shstr = BitConverter.ToUInt16(b, 0x32);
        var raw = new List<(uint name, uint type, uint addr, uint off, uint size, uint link, uint es)>();
        for (int i = 0; i < shnum; i++)
        {
            int o = (int)shoff + i * shentsize;
            raw.Add((BitConverter.ToUInt32(b, o), BitConverter.ToUInt32(b, o + 4), BitConverter.ToUInt32(b, o + 12),
                     BitConverter.ToUInt32(b, o + 16), BitConverter.ToUInt32(b, o + 20), BitConverter.ToUInt32(b, o + 24), BitConverter.ToUInt32(b, o + 36)));
        }
        uint strOff = raw[shstr].off;
        return raw.Select(r => new Sec(CStr(b, (int)(strOff + r.name)), r.type, r.addr, r.off, r.size, r.link, r.es)).ToList();
    }

    public static string CStr(byte[] b, int o)
    {
        int e = o; while (e < b.Length && b[e] != 0) e++;
        return Encoding.ASCII.GetString(b, o, e - o);
    }

    public static void Dump(string path)
    {
        var b = File.ReadAllBytes(path);
        Console.WriteLine($"entry 0x{BitConverter.ToUInt32(b, 0x18):X8}");
        var secs = Sections(b);
        for (int i = 0; i < secs.Count; i++)
        {
            var s = secs[i];
            Console.WriteLine($"{i,2} {s.Name,-24} type {s.Type,-10:X} addr {s.Addr:X8} off {s.Off:X8} size {s.Size:X8} link {s.Link}");
        }
        var sym = secs.FirstOrDefault(s => s.Type == 2);
        if (sym == null) { Console.WriteLine("no .symtab"); return; }
        int n = (int)(sym.Size / 16), funcs = 0;
        for (int i = 0; i < n; i++) { int o = (int)sym.Off + i * 16; if ((b[o + 12] & 0xF) == 2) funcs++; }
        Console.WriteLine($"symtab: {n} symbols, {funcs} functions");
    }
}

static class Vol
{
    public static uint[] Index(string idx)
    {
        var ib = File.ReadAllBytes(idx);
        var e = new uint[ib.Length / 4];
        for (int i = 0; i < e.Length; i++) e[i] = BitConverter.ToUInt32(ib, i * 4);
        return e;
    }

    public static byte[] ReadFile(FileStream fs, uint[] e, int i)
    {
        var b = new byte[((long)e[i + 1] - e[i]) * 2048];
        fs.Position = (long)e[i] * 2048; fs.ReadExactly(b); return b;
    }

    /// 87FC0010 container: +8 count, then (offset,size) pairs from +0xC.
    public static List<(int off, int size)>? Pak(byte[] b)
    {
        if (b.Length < 16 || BitConverter.ToUInt32(b, 0) != 0x1000FC87) return null;
        int n = BitConverter.ToInt32(b, 8);
        if (n <= 0 || 12 + n * 8 > b.Length) return null;
        var r = new List<(int, int)>();
        for (int k = 0; k < n; k++) r.Add((BitConverter.ToInt32(b, 12 + k * 8), BitConverter.ToInt32(b, 16 + k * 8)));
        return r;
    }

    public static string Tag(byte[] b, int o)
    {
        if (o + 4 > b.Length) return "????";
        var s = new string(Enumerable.Range(o, 4).Select(i => b[i] >= 32 && b[i] < 127 ? (char)b[i] : '.').ToArray());
        return s.Count(c => c != '.') >= 2 ? s : BitConverter.ToUInt32(b, o).ToString("X8");
    }

    public static void PakSurvey(string idx, string dat, string outTxt)
    {
        var e = Index(idx);
        using var fs = File.OpenRead(dat);
        var sb = new StringBuilder();
        for (int i = 0; i + 1 < e.Length; i++)
        {
            if (e[i + 1] == e[i]) continue;
            var b = ReadFile(fs, e, i);
            var p = Pak(b);
            if (p == null) { sb.AppendLine($"{i,5} {b.Length,10} {Tag(b, 0)}"); continue; }
            sb.Append($"{i,5} {b.Length,10} PAK{p.Count,4}:");
            foreach (var (o, s) in p.Take(24)) sb.Append($" {(o >= 0 && o < b.Length ? Tag(b, o) : "OOB")}/{s}");
            if (p.Count > 24) sb.Append(" ...");
            sb.AppendLine();
        }
        File.WriteAllText(outTxt, sb.ToString());
        Console.WriteLine($"written {outTxt}");
    }

    /// Category + readable name per VOL index (cars from the ELF car table: file = 1435/1657 + row).
    public static (string cat, string name) Classify(int i, byte[] head, string[]? cars)
    {
        string car(int row) => cars != null && row < cars.Length ? cars[row] : "test car (Unknown Name Color)";
        if (i >= 1435 && i <= 1645) return ("cars_A", car(i - 1435));
        if (i >= 1657 && i <= 1867) return ("cars_B", car(i - 1657));
        if (i >= 1236 && i <= 1314) return ("tracks", "");
        string t = Tag(head, 0);
        return t switch
        {
            "45FEFFFF" => ("movies", ""),
            "LP  " => ("music_LP", ""),
            "AP  " or "LEP " => ("audio_AP", ""),
            "SDAT" => ("sdat", ""),
            "TUTO" => ("tuto", ""),
            "00000000" => ("raw_zero_header", ""),
            _ => (Pak(head) != null ? "pak_other" : "other", "")
        };
    }

    public static string[]? CarNames(string tsv)
    {
        if (!File.Exists(tsv)) return null;
        return File.ReadAllLines(tsv).Skip(1).Select(l => l.Split('\t')[4]).ToArray();
    }

    static string Safe(string s) => new string(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim();

    /// extractall <D000> <D001> <outDir> <cars_elf.tsv> : every file into <outDir>/<category>/, PAKs also split; writes vol_map.tsv
    public static void ExtractAll(string idx, string dat, string outDir, string carsTsv)
    {
        var e = Index(idx); var cars = CarNames(carsTsv);
        using var fs = File.OpenRead(dat);
        var map = new StringBuilder("index\tsector\tsize\tcategory\tname\tchildren\n");
        for (int i = 0; i + 1 < e.Length; i++)
        {
            if (e[i + 1] == e[i]) continue;
            var b = ReadFile(fs, e, i);
            var (cat, name) = Classify(i, b, cars);
            var p = Pak(b);
            string baseName = $"{i:D4}" + (name != "" ? "_" + Safe(name) : "");
            string dir = Path.Combine(outDir, cat); Directory.CreateDirectory(dir);
            string ext = p != null ? "pak" : new string(Tag(b, 0).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            File.WriteAllBytes(Path.Combine(dir, $"{baseName}.{ext}"), b);
            var kids = new List<string>();
            if (p != null)
            {
                string sub = Path.Combine(dir, baseName); Directory.CreateDirectory(sub);
                for (int k = 0; k < p.Count; k++)
                {
                    var (o, s) = p[k];
                    if (o < 0 || s <= 0 || o + s > b.Length) continue;
                    string t = new string(Tag(b, o).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
                    File.WriteAllBytes(Path.Combine(sub, $"{k:D3}.{t}"), b.AsSpan(o, s).ToArray());
                    kids.Add($"{k}:{t}:{s}");
                }
            }
            map.Append($"{i}\t{e[i]}\t{b.Length}\t{cat}\t{name}\t{string.Join(' ', kids)}\n");
        }
        File.WriteAllText(Path.Combine(outDir, "vol_map.tsv"), map.ToString(), new UTF8Encoding(true));
        Console.WriteLine($"done -> {outDir}");
    }

    /// extract <D000> <D001> <outDir> [first-last] : raw files as NNNN.<tag>, PAK children as NNNN/kk.<tag>
    public static void Extract(string idx, string dat, string outDir, string? range)
    {
        var e = Index(idx);
        int a = 0, z = e.Length - 2;
        if (range != null) { var p = range.Split('-'); a = int.Parse(p[0]); z = int.Parse(p[^1]); }
        using var fs = File.OpenRead(dat);
        Directory.CreateDirectory(outDir);
        for (int i = a; i <= z; i++)
        {
            if (e[i + 1] == e[i]) continue;
            var b = ReadFile(fs, e, i);
            string tag = new string(Tag(b, 0).Where(char.IsLetterOrDigit).ToArray());
            var p = Pak(b);
            File.WriteAllBytes(Path.Combine(outDir, $"{i:D4}.{(p != null ? "pak" : tag.ToLowerInvariant())}"), b);
            if (p == null) continue;
            string sub = Path.Combine(outDir, $"{i:D4}"); Directory.CreateDirectory(sub);
            for (int k = 0; k < p.Count; k++)
            {
                var (o, s) = p[k];
                if (o < 0 || s <= 0 || o + s > b.Length) continue;
                string t = new string(Tag(b, o).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
                File.WriteAllBytes(Path.Combine(sub, $"{k:D3}.{t}"), b.AsSpan(o, s).ToArray());
            }
        }
        Console.WriteLine($"extracted {a}-{z} to {outDir}");
    }

    public static void Survey(string idx, string dat, string outTxt)
    {
        var ib = File.ReadAllBytes(idx);
        int n = ib.Length / 4;
        var e = new uint[n];
        for (int i = 0; i < n; i++) e[i] = BitConverter.ToUInt32(ib, i * 4);
        using var fs = File.OpenRead(dat);
        long sectors = fs.Length / 2048;
        var sb = new StringBuilder();
        sb.AppendLine($"entries {n}, data sectors {sectors}, last entry {e[n - 1]}");
        var head = new byte[32];
        var magics = new Dictionary<string, int>();
        for (int i = 0; i + 1 < n; i++)
        {
            long size = ((long)e[i + 1] - e[i]) * 2048;
            if (size <= 0) continue;
            fs.Position = (long)e[i] * 2048;
            fs.ReadExactly(head);
            string hex = Convert.ToHexString(head, 0, 16);
            string asc = new string(head.Take(16).Select(c => c >= 32 && c < 127 ? (char)c : '.').ToArray());
            sb.AppendLine($"{i,5} sec {e[i],7} size {size,11} {hex} {asc}");
            string m = asc.Substring(0, 4);
            magics[m] = magics.GetValueOrDefault(m) + 1;
        }
        sb.AppendLine("--- first-4-byte counts");
        foreach (var kv in magics.OrderByDescending(k => k.Value)) sb.AppendLine($"{kv.Value,6} '{kv.Key}'");
        File.WriteAllText(outTxt, sb.ToString());
        Console.WriteLine($"written {outTxt}");
    }
}
