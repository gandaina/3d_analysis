using System.IO.Compression;
using System.Text;

static class P
{
    static int Main(string[] a)
    {
        if (a.Length == 0 || a[0] is "help" or "-h" or "--help")
        {
            Console.WriteLine(@"pgr4 0.1.0 - PGR3 / PGR4 car extractor (.pak_hrd)

Export:
  pgr4 fbx <car.pak_hrd> <outDir> [all|lod0|lod1]   one car -> FBX (+ TGA textures)
  pgr4 fbxall <carsDir> <outDir>                     every car in a folder -> FBX
  pgr4 gltf <car.pak_hrd> <outDir> [all|lod0|lod1]  one car -> glTF .glb (same hierarchy, PNG textures inside)
  pgr4 gltfall <carsDir> <outDir>                    every car in a folder -> glTF .glb
  pgr4 gltfcheck <file.glb|dir>...                  reread .glb files and check them
  pgr4 obj <car.pak_hrd> <outDir>                    one car -> OBJ + MTL + PNG
  pgr4 objall <carsDir> <outDir>                     every car in a folder -> OBJ
  pgr4 tga <car.pak_hrd> <outDir>                    textures only, TGA
  pgr4 tex <car.pak_hrd> <outDir>                    textures only, PNG

Research commands (scan, dump, geo, draws, onex, hex, ...): see docs/ and Program.cs.

Environment: PGR_NAMES = folder of material rename tables (default .\names)");
            return a.Length == 0 ? 1 : 0;
        }
        switch (a[0])
        {
            case "scan": Scan(a[1], a.Length > 2 ? int.Parse(a[2]) : 48); break;
            case "tex": Textures(a[1], a[2], a.Length > 3 ? a[3] : ""); break;
            case "census": Census(a[1], a.Length > 2 ? a[2] : "*"); break;
            case "dump": Dump(a[1], a[2]); break;
            case "inflate": Inflate(a[1], Convert.ToInt32(a[2], 16), a[3]); break;
            case "gaps": Gaps(a[1], a.Length > 2 ? int.Parse(a[2]) : 0, a.Length > 3 ? int.Parse(a[3]) : 9999); break;
            case "verts": Verts(a[1], int.Parse(a[2]), int.Parse(a[3]), int.Parse(a[4])); break;
            case "geo": GeoCmd(a[1], a[2]); break;
            case "find": Find(a[1], int.Parse(a[2]), a.Skip(3).Select(x => Convert.ToUInt32(x, 16)).ToArray()); break;
            case "ibscan": IbScan(a[1], int.Parse(a[2])); break;
            case "draws": DrawsCmd(a[1]); break;
            case "onex": { var f = File.ReadAllBytes(a[1]); var st = Onex.Strings(f, out int ds, out int de); var root = Onex.Parse(f, st, ds, de); Onex.Print(root, 0, Console.Out, a.Length > 2 ? int.Parse(a[2]) : 99); break; }
            case "onexobj": { var f = File.ReadAllBytes(a[1]); var st = Onex.Strings(f, out int ds, out int de); OnexDump.Run(Onex.Parse(f, st, ds, de), st, a.Length > 2 ? a[2] : ""); break; }
            case "chain": { var f = File.ReadAllBytes(a[1]); int o = Convert.ToInt32(a[2], 16); for (int i = 0; i < 12; i++) { var d = Geo.DrawAt(f, o); if (d == null) { Console.WriteLine($"@{o:X}: not a draw"); break; } Console.WriteLine($"@{o:X} A {d.AStart}+{d.ACount} B {d.BStart}+{d.BCount} k {d.Kind} e {d.Extra:X8}"); o += d.Size; } break; }
            case "ib": { var d = FindStreams(File.ReadAllBytes(a[1]))[int.Parse(a[2])].Data; int s0 = int.Parse(a[3]), n0 = int.Parse(a[4]); Console.WriteLine(string.Join(" ", Enumerable.Range(s0, n0).Where(k => k * 2 < d.Length).Select(k => BE16(d, k * 2) == 0xFFFF ? "R" : BE16(d, k * 2).ToString()))); break; }
            case "floats":
                {
                    var f = File.ReadAllBytes(a[1]); int lim = FindStreams(f)[0].Offset;
                    float lo = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture), hi = float.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture);
                    var hits = new Dictionary<uint, List<int>>();
                    for (int o = 0; o + 4 <= lim; o++) { float v = BitConverter.Int32BitsToSingle((int)BE32(f, o)); if (Math.Abs(v) >= lo && Math.Abs(v) <= hi) { if (!hits.ContainsKey(BE32(f, o))) hits[BE32(f, o)] = new(); hits[BE32(f, o)].Add(o); } }
                    foreach (var h in hits.OrderByDescending(h => h.Value.Count).Take(25)) Console.WriteLine($"{BitConverter.Int32BitsToSingle((int)h.Key):G6} x{h.Value.Count} @{string.Join(",", h.Value.Take(6).Select(x => x.ToString("X")))}");
                    break;
                }
            case "words":
                {
                    var f = File.ReadAllBytes(a[1]); int s0 = Convert.ToInt32(a[2], 16), n0 = int.Parse(a[3]);
                    for (int o = s0; o < s0 + n0 * 4 && o + 4 <= f.Length; o += 4)
                        Console.WriteLine($"{o:X5} {Hex(f, o, 4)} {BitConverter.Int32BitsToSingle((int)BE32(f, o)),14:G6} {(short)BE16(f, o),7} {(short)BE16(f, o + 2),7}");
                    break;
                }
            case "rungaps":
                {
                    // bytes between consecutive draw runs (study of the scene node records)
                    var f = File.ReadAllBytes(a[1]); var runs = Geo.ReadDraws(f, FindStreams(f)[0].Offset);
                    int from = a.Length > 2 ? int.Parse(a[2]) : 0, cnt = a.Length > 3 ? int.Parse(a[3]) : 5;
                    for (int r = from; r < Math.Min(runs.Count, from + cnt); r++)
                    {
                        int s = runs[r][^1].At + runs[r][^1].Size, e = r + 1 < runs.Count ? runs[r + 1][0].At : s + 256;
                        Console.WriteLine($"run {r} @{runs[r][0].At:X5} draws {runs[r].Count} -> gap {e - s} bytes @{s:X5}");
                        for (int o = s; o < e; o += 32) Console.WriteLine("   " + Hex(f, o, Math.Min(32, e - o)));
                    }
                    break;
                }
            case "runmats":
                {
                    var f = File.ReadAllBytes(a[1]); var st = FindStreams(f); var runs = Geo.ReadDraws(f, st[0].Offset);
                    var all = new SortedDictionary<int, int>();
                    for (int r = 0; r < runs.Count; r++)
                    {
                        int s = runs[r][^1].At + runs[r][^1].Size;
                        uint one = BE32(f, s), n = BE32(f, s + 4);
                        var m = Enumerable.Range(0, (int)n).Select(i => ((int)BE32(f, s + 8 + i * 20), (int)BE32(f, s + 12 + i * 20))).ToList();
                        int p = s + 8 + (int)n * 20;
                        foreach (var x in m) all[x.Item2] = all.GetValueOrDefault(x.Item2) + 1;
                        Console.WriteLine($"run {r,2} draws {runs[r].Count} hdr {one} n {n} mats [{string.Join(" ", m.Select(x => x.Item1 == 0 ? x.Item2.ToString() : $"{x.Item1}:{x.Item2}"))}] node {BE32(f, p)} {Hex(f, p + 4, 10)}");
                    }
                    Console.WriteLine($"materials used: {all.Count}, max {all.Keys.Max()}, textures {st.Count(x => ReadTexHeader(f, x.Offset) != null)}");
                    break;
                }
            case "mattypes": MatTypes(a[1]); break;
            case "objall": ObjAll(a[1], a[2]); break;
            case "fbx": { var car = PgrCar.Load(a[1]); string mode = a.Length > 3 ? a[3] : "all"; var r = PgrFbx.Export(car, a[2], mode == "lod0" ? new[] { 0 } : mode == "lod1" ? new[] { 1 } : new[] { 0, 1 }); Console.WriteLine(r); Console.WriteLine("check: " + PgrFbx.Check(Path.Combine(a[2], car.Name + ".fbx"))); break; }
            case "fbxall": PgrFbxAll(a[1], a[2]); break;
            case "gltf": { var car = PgrCar.Load(a[1]); string mode = a.Length > 3 ? a[3] : "all"; Console.WriteLine(PgrFbx.Export(car, a[2], mode == "lod0" ? new[] { 0 } : mode == "lod1" ? new[] { 1 } : new[] { 0, 1 }, true, true)); Console.WriteLine("check: " + Analysis3D.Writers.GltfBuilder.Check(File.ReadAllBytes(Path.Combine(a[2], car.Name + ".glb")))); break; }
            case "gltfall": PgrFbxAll(a[1], a[2], true); break;
            case "gltfcheck": foreach (var f in a.Skip(1).SelectMany(p => Directory.Exists(p) ? Directory.GetFiles(p, "*.glb", SearchOption.AllDirectories) : new[] { p })) Console.WriteLine(f + ": " + Analysis3D.Writers.GltfBuilder.Check(File.ReadAllBytes(f))); break;
            case "tga": { var car = PgrCar.Load(a[1]); PgrFbx.WriteTextures(car, a[2]); Console.WriteLine($"{car.TexFiles.Count} textures in {a[2]}"); break; }
            case "fbxcheck": Console.WriteLine(PgrFbx.Check(a[1])); break;
            case "fbxbox": foreach (var p in a.Skip(1)) Console.WriteLine(Path.GetFileName(p) + ": " + PgrFbx.Box(p)); break;
            case "fbxtree": Console.WriteLine(PgrFbx.Tree(a[1], a.Length > 2 ? int.Parse(a[2]) : 3)); break;
            case "bboxscale":
                {
                    int none = 0, zbad = 0, offbad = 0, n = 0;
                    foreach (var path in Directory.GetFiles(a[1], a.Length > 2 ? a[2] : "*.pak_hrd").OrderBy(x => x))
                    {
                        var f = File.ReadAllBytes(path); var st = FindStreams(f); var groups = QuietRead(f, st);
                        var bs = Geo.DetectScale(f, groups, st[0].Offset); n++;
                        if (bs == null) { none++; Console.WriteLine($"{Path.GetFileNameWithoutExtension(path),-34} NO BOX"); continue; }
                        bool zb = Math.Abs(bs.ScaleZ / bs.Scale - 1) > 0.01f, ob = bs.OffsetErr > 0.02f; if (zb) zbad++; if (ob) offbad++;
                        Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0,-34} scale {1:E4} (x{2:F3} of 288) @{3:X} z {4:F4} offset err {5:F3} m{6}{7}", Path.GetFileNameWithoutExtension(path), bs.Scale, bs.Scale / Geo.DefaultScale, bs.Offset, bs.ScaleZ / bs.Scale, bs.OffsetErr, zb ? " Z?" : "", ob ? " OFFSET?" : ""));
                    }
                    Console.WriteLine($"cars {n}, no box {none}, z mismatch {zbad}, offset mismatch {offbad}");
                    break;
                }
            case "wheelbase":
                foreach (var path in Directory.GetFiles(a[1], "*.pak_hrd").OrderBy(x => x))
                {
                    var f = File.ReadAllBytes(path); var gs = QuietRead(f, FindStreams(f)).Where(g => g.Info != null && g.Info.Part >= 1 && g.Info.Part <= 4).ToList();
                    var cs = gs.Select(g => GroupBox(g)).ToList();
                    if (cs.Count == 0) { Console.WriteLine($"{Path.GetFileNameWithoutExtension(path),-34} no tyres"); continue; }
                    var front = cs.Where(c => c.c.z < 0).ToList(); var rear = cs.Where(c => c.c.z >= 0).ToList();
                    float zf = front.Count > 0 ? front.Average(c => c.c.z) : float.NaN, zr = rear.Count > 0 ? rear.Average(c => c.c.z) : float.NaN;
                    float track = cs.Max(c => c.c.x) - cs.Min(c => c.c.x), dia = cs.Max(c => c.s.y), w = cs.Max(c => c.s.x);
                    Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0,-34} tyres {1} wheelbase {2:F3} m  track {3:F3} m  tyre dia {4:F3} m width {5:F3} m", Path.GetFileNameWithoutExtension(path), cs.Count, zr - zf, track, dia, w));
                }
                break;
            case "lodb": LodB(a[1], int.Parse(a[2])); break;
            case "declod": DecLod(a[1], int.Parse(a[2]), double.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture), a[4]); break;
            case "parts": Parts(a[1]); break;
            case "lodcheck": LodCheck.Run(a[1], a.Length > 2 && !a[2].StartsWith("-") ? a[2] : "*.pak_hrd", a.Contains("-v")); break;
            case "matcheck": MatCheck(a[1]); break;
            case "uvhand":
                {
                    // per group: sign of (dP/du x dP/dv)·N with v image-down, raw coords read as right-handed.
                    // An unmirrored texture seen from outside gives a negative sign.
                    var f = File.ReadAllBytes(a[1]); var groups = QuietRead(f, FindStreams(f));
                    static float Dn(uint b) { int i = (int)(b & 1023); if (i >= 512) i -= 1024; return i / 511f; }
                    foreach (var g in groups.Where(g => g.Info != null))
                    {
                        var map = Geo.AssignVbs(g); int neg = 0, pos = 0;
                        foreach (var d in g.Draws!)
                        {
                            if (!map.TryGetValue(d.Kind, out var vb)) continue;
                            var pe = vb.Decl.First(e => e.Usage == 1); var ne = vb.Decl.First(e => e.Usage == 2); var te = vb.Decl.Where(e => e.Usage == 3).OrderBy(e => e.Index).FirstOrDefault();
                            if (te == null) continue;
                            foreach (var (i0, i1, i2) in Geo.Triangles(g.Ib, d.AStart, d.ACount))
                            {
                                if (i0 >= vb.Count || i1 >= vb.Count || i2 >= vb.Count) continue;
                                float[] P(int v, int off, int n) => Enumerable.Range(0, n).Select(c => (float)(short)BE16(vb.Data, v * vb.Stride + off + c * 2)).ToArray();
                                var p0 = P(i0, pe.Offset, 3); var p1 = P(i1, pe.Offset, 3); var p2 = P(i2, pe.Offset, 3);
                                var t0 = P(i0, te.Offset, 2); var t1 = P(i1, te.Offset, 2); var t2 = P(i2, te.Offset, 2);
                                float du1 = t1[0] - t0[0], dv1 = t1[1] - t0[1], du2 = t2[0] - t0[0], dv2 = t2[1] - t0[1];
                                float det = du1 * dv2 - du2 * dv1; if (Math.Abs(det) < 1e-3) continue;
                                var e1 = Enumerable.Range(0, 3).Select(c => p1[c] - p0[c]).ToArray(); var e2 = Enumerable.Range(0, 3).Select(c => p2[c] - p0[c]).ToArray();
                                var T = Enumerable.Range(0, 3).Select(c => (e1[c] * dv2 - e2[c] * dv1) / det).ToArray();
                                var B = Enumerable.Range(0, 3).Select(c => (e2[c] * du1 - e1[c] * du2) / det).ToArray();
                                float cx = T[1] * B[2] - T[2] * B[1], cy = T[2] * B[0] - T[0] * B[2], cz = T[0] * B[1] - T[1] * B[0];
                                uint nb = BE32(vb.Data, i0 * vb.Stride + ne.Offset);
                                float dot = cx * Dn(nb) + cy * Dn(nb >> 10) + cz * Dn(nb >> 20);
                                if (dot < 0) neg++; else pos++;
                            }
                        }
                        if (neg + pos > 0) Console.WriteLine($"g{g.Index,2} part {g.Info!.Part:X2}  unmirrored {neg,5}  mirrored {pos,5}");
                    }
                    break;
                }
            case "hex":
                {
                    var f = File.ReadAllBytes(a[1]); int s0 = Convert.ToInt32(a[2], 16), n0 = Convert.ToInt32(a[3], 16), w = a.Length > 4 ? int.Parse(a[4]) : 32;
                    for (int o = s0; o < s0 + n0 && o < f.Length; o += w)
                    {
                        var asc = new string(f.Skip(o).Take(w).Select(b => b >= 32 && b < 127 ? (char)b : '.').ToArray());
                        Console.WriteLine($"{o:X5} {Hex(f, o, w)} {asc}");
                    }
                    break;
                }
            case "strings":
                {
                    // ASCII and UTF-16 (LE/BE) strings matching a regex, in every file under a folder
                    var rx = new System.Text.RegularExpressions.Regex(a[2], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    foreach (var file in Directory.GetFiles(a[1], "*", SearchOption.AllDirectories))
                    {
                        var f = File.ReadAllBytes(file); int hits = 0;
                        void Emit(int at, string s, string kind) { if (rx.IsMatch(s) && hits++ < 40) Console.WriteLine($"{file} @{at:X} {kind} {s}"); }
                        var sb = new StringBuilder(); int st = 0;
                        for (int i = 0; i <= f.Length; i++)
                        {
                            if (i < f.Length && f[i] >= 32 && f[i] < 127) { if (sb.Length == 0) st = i; sb.Append((char)f[i]); continue; }
                            if (sb.Length >= 4) Emit(st, sb.ToString(), "a");
                            sb.Clear();
                        }
                        for (int ph = 0; ph < 2; ph++)
                        {
                            sb.Clear();
                            for (int i = ph; i + 1 < f.Length; i += 2)
                            {
                                bool ok = (f[i] == 0 && f[i + 1] >= 32 && f[i + 1] < 127) || (f[i + 1] == 0 && f[i] >= 32 && f[i] < 127);
                                if (ok) { if (sb.Length == 0) st = i; sb.Append((char)(f[i] | f[i + 1])); continue; }
                                if (sb.Length >= 4) Emit(st, sb.ToString(), "w");
                                sb.Clear();
                            }
                        }
                        if (hits > 40) Console.WriteLine($"{file}: {hits} hits");
                    }
                    break;
                }
            case "mattable":
                {
                    var f = File.ReadAllBytes(a[1]); int n = (int)BE32(f, 0x66);
                    for (int i = 0; i < n; i++)
                    {
                        int o = 0x6A + i * 42;
                        Console.WriteLine($"m{i,3} @{o:X4} {BE16(f, o):X4} a {BE16(f, o + 2),3} b {BE32(f, o + 4),3} c {BE32(f, o + 8),3} fl {BE32(f, o + 12):X} {BE16(f, o + 16)} col {BE32(f, o + 18):X8} {BE32(f, o + 22):X8} {BE32(f, o + 26):X8} {BE32(f, o + 30):X8} d {BE32(f, o + 34):X} t {BE32(f, o + 38)}");
                    }
                    int e = 0x6A + n * 42;
                    Console.WriteLine($"end @{e:X4}: {Hex(f, e, 64)}");
                    break;
                }
            case "geocheck": GeoCheck(a[1]); break;
            case "vstat": VStat(a[1]); break;
            case "obj": ObjExport(a[1], a[2]); break;
            case "uvplot": UvPlot(a[1], int.Parse(a[2]), int.Parse(a[3]), a[4]); break;
            case "raw": Raw(a[1], Convert.ToInt32(a[2], 16), int.Parse(a[3]), int.Parse(a[4]), a[5], a[6], a.Length > 7 && a[7] == "lin"); break;
            default: Console.WriteLine("unknown"); return 1;
        }
        return 0;
    }

    public static uint BE32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
    public static uint LE32(byte[] b, int o) => BitConverter.ToUInt32(b, o);
    public static string Hex(byte[] b, int o, int n) { var sb = new StringBuilder(); for (int i = 0; i < n && o + i < b.Length; i++) { if (o + i < 0) { sb.Append("   "); continue; } sb.Append(b[o + i].ToString("X2")).Append(' '); } return sb.ToString(); }

    public record Stream(int Offset, int CompLen, byte[] Data);

    // zlib streams: 0x78 0xDA preceded by a big-endian u32 = compressed length
    public static List<Stream> FindStreams(byte[] f)
    {
        var res = new List<Stream>();
        for (int i = 4; i < f.Length - 2; i++)
        {
            if (f[i] != 0x78 || (f[i + 1] != 0xDA && f[i + 1] != 0x9C && f[i + 1] != 0x01)) continue;
            uint len = BE32(f, i - 4);
            if (len < 8 || i + len > f.Length) continue;
            try
            {
                using var z = new ZLibStream(new MemoryStream(f, i, (int)len), CompressionMode.Decompress);
                var ms = new MemoryStream(); z.CopyTo(ms);
                res.Add(new Stream(i, (int)len, ms.ToArray()));
                i += (int)len - 1;
            }
            catch { }
        }
        return res;
    }

    public record TexHeader(int W, int H, int Fmt, int Mips, uint Flags, int Size);

    // 47 bytes before the compressed length: u8 1, u32 w h w h, u16 fmt, u32 mips, 0, flags, 1, size, 0, size
    public static TexHeader? ReadTexHeader(byte[] f, int zOffset)
    {
        int o = zOffset - 4 - 47;
        if (o < 0 || f[o] != 1) return null;
        int w = (int)BE32(f, o + 1), h = (int)BE32(f, o + 5);
        if (w != BE32(f, o + 9) || h != BE32(f, o + 13) || w == 0 || h == 0 || w > 8192 || h > 8192) return null;
        int fmt = f[o + 17] << 8 | f[o + 18];
        return new TexHeader(w, h, fmt, (int)BE32(f, o + 19), BE32(f, o + 27), (int)BE32(f, o + 35));
    }

    public static string FmtName(int fmt) => fmt switch { 4 => "DXT1", 7 => "DXT5", 10 => "DXN", _ => "?" + fmt };

    static void Textures(string path, string outDir, string opts)
    {
        var f = File.ReadAllBytes(path);
        Directory.CreateDirectory(outDir);
        string name = Path.GetFileNameWithoutExtension(path);
        int n = 0;
        foreach (var s in FindStreams(f))
        {
            var t = ReadTexHeader(f, s.Offset);
            if (t == null) continue;
            string fmt = FmtName(t.Fmt);
            Console.WriteLine($"{n:D2} @{s.Offset:X6} {t.W}x{t.H} fmt {t.Fmt} {fmt} mips {t.Mips} flags {t.Flags:X8} size {t.Size} dec {s.Data.Length}");
            if (fmt.StartsWith("?")) { n++; continue; }
            int bpb = fmt == "DXT1" ? 8 : 16;
            int bw = Math.Max(1, t.W / 4), bh = Math.Max(1, t.H / 4);
            var variants = new List<(string tag, string f, bool tiled)> { ("", fmt, true) };
            if (opts.Contains("lin")) variants.Add(("_lin", fmt, false));
            if (opts.Contains("alt") && fmt == "DXN") variants.Add(("_asDXT5", "DXT5", true));
            foreach (var v in variants)
            {
                var lin = Tex.Untile(s.Data, bw, bh, bpb, v.tiled);
                var px = Tex.Decode(lin, t.W, t.H, v.f);
                Tex.WritePng(Path.Combine(outDir, $"{name}_{n:D2}_{t.W}x{t.H}_{v.f}{v.tag}.png"), px, t.W, t.H, v.f != "DXN");
            }
            n++;
        }
    }

    // Per file: streams, textures by format, header-size check, uncovered bytes.
    static void Census(string dir, string pattern)
    {
        var fmts = new Dictionary<string, int>();
        var dims = new Dictionary<string, int>();
        int files = 0, tex = 0, bad = 0;
        foreach (var path in Directory.GetFiles(dir, pattern))
        {
            var f = File.ReadAllBytes(path);
            var s = FindStreams(f);
            int t = 0;
            foreach (var x in s)
            {
                var h = ReadTexHeader(f, x.Offset);
                if (h == null) continue;
                t++;
                string k = FmtName(h.Fmt);
                fmts[k] = fmts.GetValueOrDefault(k) + 1;
                dims[$"{h.W}x{h.H}"] = dims.GetValueOrDefault($"{h.W}x{h.H}") + 1;
                if (h.Size != x.Data.Length || h.Flags != 0x80000000) { bad++; Console.WriteLine($"  odd {Path.GetFileName(path)} @{x.Offset:X} size {h.Size} dec {x.Data.Length} flags {h.Flags:X}"); }
            }
            int covered = s.Sum(x => x.CompLen + 4);
            Console.WriteLine($"{Path.GetFileName(path),-45} {f.Length,10} streams {s.Count,4} tex {t,3} first@{(s.Count > 0 ? s[0].Offset : 0),7:X} uncovered {f.Length - covered,8}");
            files++; tex += t;
        }
        Console.WriteLine($"files {files} textures {tex} odd {bad}");
        Console.WriteLine(string.Join(", ", fmts.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}")));
        Console.WriteLine(string.Join(", ", dims.OrderByDescending(k => k.Value).Select(k => $"{k.Key}={k.Value}")));
    }

    // Writes every zlib stream as <index>_<offset>.bin (study only).
    static void Dump(string path, string outDir)
    {
        var f = File.ReadAllBytes(path);
        Directory.CreateDirectory(outDir);
        int n = 0;
        foreach (var s in FindStreams(f))
            File.WriteAllBytes(Path.Combine(outDir, $"{n++:D4}_{s.Offset:X8}.bin"), s.Data);
        Console.WriteLine($"{n} streams");
    }

    // Inflates a zlib stream at a given offset without a length prefix.
    static void Inflate(string path, int offset, string outPath)
    {
        var f = File.ReadAllBytes(path);
        var src = new MemoryStream(f, offset, f.Length - offset);
        using var z = new ZLibStream(src, CompressionMode.Decompress);
        var ms = new MemoryStream(); z.CopyTo(ms);
        File.WriteAllBytes(outPath, ms.ToArray());
        Console.WriteLine($"in {src.Position} bytes (of {f.Length - offset}) -> {ms.Length}");
    }

    // Renders raw GPU data at an offset: fmt DXT1/DXT5/DXN/ARGB.
    static void Raw(string path, int offset, int w, int h, string fmt, string outPng, bool linear)
    {
        var f = File.ReadAllBytes(path);
        var src = f.AsSpan(offset).ToArray();
        bool blocks = fmt != "ARGB";
        int bpb = fmt == "DXT1" ? 8 : fmt == "ARGB" ? 4 : 16;
        int bw = blocks ? Math.Max(1, w / 4) : w, bh = blocks ? Math.Max(1, h / 4) : h;
        var lin = Tex.Untile(src, bw, bh, bpb, !linear, fmt != "ARGB");
        Tex.WritePng(outPng, Tex.Decode(lin, w, h, fmt), w, h, fmt != "DXN");
    }

    // Full bytes between the previous stream end and this stream's length prefix.
    static void Gaps(string path, int from, int count)
    {
        var f = File.ReadAllBytes(path);
        var s = FindStreams(f);
        int prevEnd = 0;
        for (int i = 0; i < s.Count; i++)
        {
            var x = s[i];
            int g0 = prevEnd, g1 = x.Offset - 4;
            prevEnd = x.Offset + x.CompLen;
            if (i < from || i >= from + count) continue;
            if (g1 - g0 > 400) { Console.WriteLine($"#{i} @{x.Offset:X6} dec {x.Data.Length} gap {g1 - g0} (long)"); continue; }
            Console.WriteLine($"#{i} @{x.Offset:X6} dec {x.Data.Length} gap {g1 - g0}: {Hex(f, g0, g1 - g0)}");
        }
    }

    public static float Half(int h)
    {
        int s = h >> 15 & 1, e = h >> 10 & 31, m = h & 1023;
        float v = e == 0 ? m / 1024f * MathF.Pow(2, -14) : (1 + m / 1024f) * MathF.Pow(2, e - 15);
        return s == 1 ? -v : v;
    }
    public static int BE16(byte[] b, int o) => b[o] << 8 | b[o + 1];

    // Prints the first vertices of stream #idx with stride as u16 words, halves and signed shorts.
    static void Verts(string path, int idx, int stride, int n)
    {
        var f = File.ReadAllBytes(path);
        var d = FindStreams(f)[idx].Data;
        int cnt = d.Length / stride;
        for (int c = 0; c < 4; c++)
        {
            float hmin = 1e9f, hmax = -1e9f; int smin = int.MaxValue, smax = int.MinValue;
            for (int v = 0; v < cnt; v++)
            {
                int w = BE16(d, v * stride + c * 2);
                hmin = Math.Min(hmin, Half(w)); hmax = Math.Max(hmax, Half(w));
                smin = Math.Min(smin, (short)w); smax = Math.Max(smax, (short)w);
            }
            Console.WriteLine($"comp {c}: half {hmin:F4}..{hmax:F4}  short {smin}..{smax}");
        }
        for (int v = 0; v < n && (v + 1) * stride <= d.Length; v++)
        {
            int o = v * stride;
            var hx = Hex(d, o, stride);
            var half = string.Join(" ", Enumerable.Range(0, 4).Select(i => Half(BE16(d, o + i * 2)).ToString("F3")));
            var sh = string.Join(" ", Enumerable.Range(0, 4).Select(i => ((short)BE16(d, o + i * 2)).ToString()));
            Console.WriteLine($"{v,4}: {hx}| h {half} | s {sh}");
        }
    }

    static void GeoCmd(string path, string outDir)
    {
        var f = File.ReadAllBytes(path);
        var groups = Geo.Read(f, FindStreams(f));
        Directory.CreateDirectory(outDir);
        string name = Path.GetFileNameWithoutExtension(path);
        foreach (var range in new[] { "A", "B" })
        {
            var obj = new StringBuilder();
            var allV = new List<(float x, float y, float z)>();
            var allT = new List<(int a, int b, int c, int m)>();
            // vertex base of every VB in the global list
            var vbBase = new Dictionary<int, int>();
            foreach (var g in groups)
                foreach (var vb in g.Vbs)
                {
                    vbBase[vb.Stream] = allV.Count;
                    var pe = vb.Decl.First(e => e.Usage == 1);
                    for (int v = 0; v < vb.Count; v++)
                    {
                        int o = v * vb.Stride + pe.Offset;
                        float x = (short)BE16(vb.Data, o), y = (short)BE16(vb.Data, o + 2), z = (short)BE16(vb.Data, o + 4);
                        allV.Add((x, y, z));
                        obj.AppendLine($"v {x * Geo.Scale} {y * Geo.Scale} {z * Geo.Scale}".Replace(',', '.'));
                    }
                }
            int id = 0, unresolved = 0;
            foreach (var g in groups)
            {
                if (range == "A")
                    Console.WriteLine($"group {g.Index} IB #{g.IbStream} idx {g.Ib.Length} VBs {string.Join(" ", g.Vbs.Select(v => $"#{v.Stream}:{v.Count}x{v.Stride}:{v.Sig}"))} draws {g.Draws?.Count ?? 0}");
                if (g.Draws == null) continue;
                for (int di = 0; di < g.Draws.Count; di++)
                {
                    var d = g.Draws[di];
                    int s = range == "A" ? d.AStart : d.BStart, c = range == "A" ? d.ACount : d.BCount;
                    var vb = Geo.VbFor(g, d, Geo.MaxIndex(g.Ib, d.AStart, d.ACount));
                    if (vb == null) { unresolved++; continue; }
                    obj.AppendLine($"o g{g.Index:D2}_d{di:D2}_k{d.Kind}");
                    int bad = 0;
                    foreach (var (a, b, cc) in Geo.Triangles(g.Ib, s, c))
                    {
                        if (a >= vb.Count || b >= vb.Count || cc >= vb.Count) { bad++; continue; }
                        int bs = vbBase[vb.Stream];
                        obj.AppendLine($"f {a + bs + 1} {b + bs + 1} {cc + bs + 1}");
                        allT.Add((a + bs, b + bs, cc + bs, id));
                    }
                    if (bad > 0) Console.WriteLine($"  g{g.Index} d{di} {range}: {bad} triangles out of range of VB #{vb.Stream}");
                    id++;
                }
            }
            Console.WriteLine($"{range}: {allT.Count} triangles, unresolved draws {unresolved}");
            File.WriteAllText(Path.Combine(outDir, $"{name}_{range}.obj"), obj.ToString());
            Render.Shaded(Path.Combine(outDir, $"{name}_{range}_shaded.png"), allV, allT);
        }
    }

    static readonly string NamesDir = Environment.GetEnvironmentVariable("PGR_NAMES") ?? Path.GetFullPath("names");

    // Every car: obj export into <outRoot>\<car>. Errors are listed, one car does not stop the others.
    static void ObjAll(string carsDir, string outRoot)
    {
        int ok = 0, fail = 0;
        foreach (var path in Directory.GetFiles(carsDir, "*.pak_hrd").OrderBy(x => x))
        {
            string car = Path.GetFileNameWithoutExtension(path);
            var sw = new StringWriter(); var old = Console.Out; Console.SetOut(sw);
            try { ObjExport(path, Path.Combine(outRoot, car)); ok++; Console.SetOut(old); Console.WriteLine($"{car,-40} {sw.ToString().Split('\n').FirstOrDefault(l => l.StartsWith("LOD0"))?.Trim()}"); }
            catch (Exception e) { Console.SetOut(old); fail++; Console.WriteLine($"{car,-40} ERROR {e.Message}"); }
        }
        Console.WriteLine($"cars {ok + fail}, exported {ok}, failed {fail}");
    }

    // Every car: FBX + TGA into <outRoot><car>. Errors are listed, one car does not stop the others.
    static void PgrFbxAll(string carsDir, string outRoot, bool gltf = false)
    {
        int ok = 0, fail = 0;
        foreach (var path in Directory.GetFiles(carsDir, "*.pak_hrd").OrderBy(x => x))
        {
            string name = Path.GetFileNameWithoutExtension(path);
            var sw = new StringWriter(); var old = Console.Out; Console.SetOut(sw);
            try { var car = PgrCar.Load(path); string dir = Path.Combine(outRoot, name); var r = PgrFbx.Export(car, dir, new[] { 0, 1 }, true, gltf); var c = gltf ? Analysis3D.Writers.GltfBuilder.Check(File.ReadAllBytes(Path.Combine(dir, name + ".glb"))) : PgrFbx.Check(Path.Combine(dir, name + ".fbx")); Console.SetOut(old); ok++; Console.WriteLine($"{name,-40} {c}"); }
            catch (Exception e) { Console.SetOut(old); fail++; Console.WriteLine($"{name,-40} ERROR {e.Message}"); }
        }
        Console.WriteLine($"cars {ok + fail}, exported {ok}, failed {fail}");
    }

    // Main colour texture slot of a material: the only one of A/C, else C for type 9 (A = broken lamp), else A.
    public static int MainSlot(Mat.Material m) => m.A != 0 && m.C != 0 ? (m.Type == 9 ? m.C : m.A) : m.A != 0 ? m.A : m.C;

    // Coarse content class of a colour texture (RGBA, mip 0, sampled on a 64 x 64 grid): plain, dark, weave
    // (strong regular high-frequency detail: carbon, mesh, fabric), colour (saturated), grad (smooth shading), mixed, or tex.
    public static string TexTag(byte[] rgba, int w, int h)
    {
        const int N = 64; var lum = new float[N * N]; double sat = 0, alpha = 0;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                int p = ((y * h / N) * w + x * w / N) * 4; float r = rgba[p] / 255f, g = rgba[p + 1] / 255f, b = rgba[p + 2] / 255f;
                lum[y * N + x] = 0.299f * r + 0.587f * g + 0.114f * b;
                float mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)); sat += mx > 0.05f ? (mx - mn) / mx : 0; alpha += rgba[p + 3] / 255.0;
            }
        // full-resolution detail: mean absolute difference of neighbours
        double hf = 0; int cnt = 0;
        var blk = new double[16]; var blkN = new int[16];
        for (int y = 0; y < h; y++)
            for (int x = 0; x + 1 < w; x++)
            {
                int p = (y * w + x) * 4; double dv = Math.Abs(rgba[p + 1] - rgba[p + 5]) / 255.0; hf += dv; cnt++;
                int bi = (y * 4 / h) * 4 + x * 4 / w; blk[bi] += dv; blkN[bi]++;
            }
        hf /= Math.Max(1, cnt); sat /= N * N; alpha /= N * N;
        double minBlk = Enumerable.Range(0, 16).Min(i => blk[i] / Math.Max(1, blkN[i]));
        double mean = lum.Average(), sd = Math.Sqrt(lum.Select(v => (v - mean) * (v - mean)).Average());
        if (alpha < 0.5) return "alpha";
        if (sd < 0.04) return mean < 0.15 ? "dark" : sat > 0.35 ? "colour" : "plain";
        if (hf > 0.06 && sd < 0.3 && minBlk > 0.5 * hf) return "weave";
        if (sat > 0.45 && mean > 0.25) return "colour";
        if (mean < 0.15) return "dark";
        if (hf < 0.02) return "grad";
        return "tex";
    }

    // OBJ per LOD (A = LOD0, B = LOD1): one named object per group, one material per draw, textures as PNG + .mtl.
    // Game data is left-handed (+x = car's left, -z = front): x is negated so the OBJ is right-handed and not mirrored.
    // Positions in metres, normals DEC3N (x low bits), uv0 = short / 320 with v flipped.
    public static void ObjExport(string path, string outDir)
    {
        var car = PgrCar.Load(path);
        var f = car.F; var streams = car.Streams; var groups = car.Groups; var materials = car.Materials; var slots = car.Slots;
        string name = car.Name; var texFiles = car.TexFiles; var names = car.ObjNames; var matNames = car.MatNames;
        Directory.CreateDirectory(outDir);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        static float Dec(uint b) { int i = (int)(b & 1023); if (i >= 512) i -= 1024; return i / 511f; }
        for (int i = 0; i < texFiles.Count; i++)
            Tex.WritePng(Path.Combine(outDir, texFiles[i].file), car.TexRgba[i], car.TexSize[i].W, car.TexSize[i].H, texFiles[i].fmt != 10);
        var mats = new SortedSet<int>();
        foreach (var (lod, useA, overlay) in new[] { ("LOD0", true, false), ("LOD1", false, false), ("LOD0_lights", true, true), ("LOD1_lights", false, true) })
        {
            var sb = new StringBuilder();
            sb.AppendLine($"# {name} {lod} - pgr4 tool");
            sb.AppendLine($"mtllib {name}.mtl");
            int vBase = 1, tris = 0, objects = 0;
            foreach (var g in groups.Where(g => g.Draws != null && g.Info != null && PartNames.IsOverlay(g.Info.Part, g.Info.Mats.Select(m => materials[m].Type)) == overlay))
            {
                var map = Geo.AssignVbs(g);
                var draws = g.Draws!.Select((d, i) => (d, i)).Where(x => (useA ? x.d.ACount : x.d.BCount) > 0 && map.ContainsKey(x.d.Kind)).ToList();
                if (draws.Count == 0) continue;
                // vertices of every VB used by this group's draws
                var vbStart = new Dictionary<Geo.Vb, int>();
                var lines = new StringBuilder();
                foreach (var vb in draws.Select(x => map[x.d.Kind]).Distinct())
                {
                    vbStart[vb] = vBase;
                    var pe = vb.Decl.First(e => e.Usage == 1);
                    var ne = vb.Decl.FirstOrDefault(e => e.Usage == 2);
                    var te = vb.Decl.Where(e => e.Usage == 3).OrderBy(e => e.Index).FirstOrDefault();
                    for (int v = 0; v < vb.Count; v++)
                    {
                        int o = v * vb.Stride;
                        float x = (short)BE16(vb.Data, o + pe.Offset), y = (short)BE16(vb.Data, o + pe.Offset + 2), z = (short)BE16(vb.Data, o + pe.Offset + 4);
                        lines.Append(string.Format(inv, "v {0:0.######} {1:0.######} {2:0.######}\n", -x * Geo.Scale, y * Geo.Scale, z * Geo.Scale));
                        if (te != null)
                        {
                            float u = (short)BE16(vb.Data, o + te.Offset) / 320f, w = (short)BE16(vb.Data, o + te.Offset + 2) / 320f;
                            lines.Append(string.Format(inv, "vt {0:0.#####} {1:0.#####}\n", u, 1 - w));
                        }
                        else lines.Append("vt 0 0\n");
                        if (ne != null)
                        {
                            uint n = BE32(vb.Data, o + ne.Offset);
                            lines.Append(string.Format(inv, "vn {0:0.####} {1:0.####} {2:0.####}\n", -Dec(n), Dec(n >> 10), Dec(n >> 20)));
                        }
                        else lines.Append("vn 0 1 0\n");
                    }
                    vBase += vb.Count;
                }
                sb.Append(lines);
                sb.AppendLine($"o {names[g.Index]}");
                sb.AppendLine($"g {names[g.Index]}");
                foreach (var (d, i) in draws)
                {
                    var vb = map[d.Kind];
                    int mi = g.Info!.Mats[i];
                    mats.Add(mi);
                    sb.AppendLine($"usemtl {matNames[mi]}");
                    int b0 = vbStart[vb];
                    foreach (var (a, b, c) in Geo.Triangles(g.Ib, useA ? d.AStart : d.BStart, useA ? d.ACount : d.BCount))
                    {
                        if (a >= vb.Count || b >= vb.Count || c >= vb.Count) continue;
                        int A = a + b0, B = b + b0, C = c + b0; // strip winding: matches the normals once x is negated
                        sb.AppendLine($"f {A}/{A}/{A} {B}/{B}/{B} {C}/{C}/{C}");
                        tris++;
                    }
                }
                objects++;
            }
            if (overlay && objects == 0) continue;
            File.WriteAllText(Path.Combine(outDir, $"{name}_{lod}.obj"), sb.ToString());
            Console.WriteLine($"{lod}: {objects} parts, {tris} triangles, {vBase - 1} vertices");
        }
        // .mtl: Kd = colour 1 (white when textured), map_Kd = main colour texture, map_d = same for DXT5 (alpha),
        // map_bump = slot B (DXN normal map), glass (type 4) d 0.4. Raw values kept in a comment.
        var mtl = new StringBuilder();
        mtl.AppendLine($"# {name} - pgr4 tool. Material = record in the scene header; texture slots A/B/C.");
        int textured = 0, external = 0;
        string? Tf(int slot) => slot > 0 && slot < slots.Length && slots[slot] >= 0 ? texFiles[slots[slot]].file : null;
        foreach (var mi in mats)
        {
            var m = materials[mi];
            mtl.AppendLine($"newmtl {matNames[mi]}");
            mtl.AppendLine($"# game material {mi}, type {m.Type} flags {m.Flags:X} A {m.A} B {m.B} C {m.C} col {m.Col1:X8} {m.Col2:X8} {m.Col3:X8} {m.Col4:X8} D {m.D:X}");
            int main = MainSlot(m);
            string? kd = Tf(main);
            if (main != 0 && kd == null) { external++; mtl.AppendLine($"# main texture slot {main} is not in this file"); }
            if (kd != null) { textured++; mtl.AppendLine("Kd 1 1 1"); mtl.AppendLine($"map_Kd {kd}"); if (texFiles[slots[main]].fmt == 7) mtl.AppendLine($"map_d {kd}"); }
            else mtl.AppendLine(string.Format(inv, "Kd {0:0.###} {1:0.###} {2:0.###}", (m.Col1 >> 16 & 255) / 255.0, (m.Col1 >> 8 & 255) / 255.0, (m.Col1 & 255) / 255.0));
            int other = main == m.A ? m.C : m.A;
            if (other != 0 && Tf(other) is string ot) mtl.AppendLine($"# other colour texture: {ot}");
            if (Tf(m.B) is string bump) mtl.AppendLine($"map_bump {bump}");
            if (m.Type == 4) mtl.AppendLine("d 0.4");
            mtl.AppendLine();
        }
        File.WriteAllText(Path.Combine(outDir, $"{name}.mtl"), mtl.ToString());
        Console.WriteLine($"materials {mats.Count} (textured {textured}, main texture outside the file {external}), textures {texFiles.Count}");
        Console.WriteLine("objects: " + string.Join(" ", names.Values));
    }

    // Draws the uv0 wireframe of a group (A range) over texture #tex (scaled to 512 px), uv = short / 320.
    static void UvPlot(string path, int group, int tex, string outPng)
    {
        var f = File.ReadAllBytes(path);
        var streams = FindStreams(f);
        var sw = new StringWriter(); var old = Console.Out; Console.SetOut(sw);
        var g = Geo.Read(f, streams)[group];
        Console.SetOut(old);
        const int S = 512;
        var px = new byte[S * S * 4];
        int ti = 0;
        foreach (var s in streams)
        {
            var t = ReadTexHeader(f, s.Offset);
            if (t == null) continue;
            if (ti++ != tex) continue;
            string fmt = FmtName(t.Fmt);
            var rgba = Tex.Decode(Tex.Untile(s.Data, Math.Max(1, t.W / 4), Math.Max(1, t.H / 4), fmt == "DXT1" ? 8 : 16), t.W, t.H, fmt);
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
                {
                    int sp = ((y * t.H / S) * t.W + x * t.W / S) * 4, dp = (y * S + x) * 4;
                    px[dp] = rgba[sp]; px[dp + 1] = rgba[sp + 1]; px[dp + 2] = rgba[sp + 2]; px[dp + 3] = 255;
                }
            Console.WriteLine($"texture {tex}: {t.W}x{t.H} {fmt}");
        }
        var map = Geo.AssignVbs(g);
        void Line(float x0, float y0, float x1, float y1)
        {
            int n = (int)Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) + 1;
            for (int i = 0; i <= n; i++)
            {
                int x = (int)(x0 + (x1 - x0) * i / n), y = (int)(y0 + (y1 - y0) * i / n);
                if (x < 0 || y < 0 || x >= S || y >= S) continue;
                int p = (y * S + x) * 4; px[p] = 0; px[p + 1] = 255; px[p + 2] = 0; px[p + 3] = 255;
            }
        }
        foreach (var d in g.Draws!)
        {
            var vb = map[d.Kind];
            var te = vb.Decl.Where(e => e.Usage == 3).OrderBy(e => e.Index).First();
            (float, float) Uv(int v) { int o = v * vb.Stride + te.Offset; return ((short)BE16(vb.Data, o) / 320f * S, (short)BE16(vb.Data, o + 2) / 320f * S); }
            foreach (var (a, b, c) in Geo.Triangles(g.Ib, d.AStart, d.ACount))
            {
                var A = Uv(a); var B = Uv(b); var C = Uv(c);
                Line(A.Item1, A.Item2, B.Item1, B.Item2); Line(B.Item1, B.Item2, C.Item1, C.Item2); Line(C.Item1, C.Item2, A.Item1, A.Item2);
            }
        }
        Tex.WritePng(outPng, px, S, S, false);
    }

    // Per VB: distinct w values, normal decode candidates scored against face normals, UV short ranges.
    static void VStat(string path)
    {
        var f = File.ReadAllBytes(path);
        var sw = new StringWriter(); var old = Console.Out; Console.SetOut(sw);
        var groups = Geo.Read(f, FindStreams(f));
        Console.SetOut(old);
        // normal candidates: 10:10:10 signed, x low bits / x high bits
        (float, float, float) DecLow(uint v) { float S(uint b) { int i = (int)(b & 1023); if (i >= 512) i -= 1024; return i / 511f; } return (S(v), S(v >> 10), S(v >> 20)); }
        (float, float, float) DecHigh(uint v) { float S(uint b) { int i = (int)(b & 1023); if (i >= 512) i -= 1024; return i / 511f; } return (S(v >> 22), S(v >> 12), S(v >> 2)); }
        (float, float, float) Ub4(uint v) => (((v >> 24) & 255) / 127.5f - 1, ((v >> 16) & 255) / 127.5f - 1, ((v >> 8) & 255) / 127.5f - 1);
        // 11:11:10 signed (x low)
        (float, float, float) Dhen(uint v) { float S(int b, int bits) { int m = (1 << bits) - 1, i = b & m; if (i >= (m + 1) / 2) i -= m + 1; return i / (float)((m - 1) / 2); } return (S((int)v, 11), S((int)(v >> 11), 11), S((int)(v >> 22), 10)); }
        var cands = new (string n, Func<uint, (float, float, float)> fn)[] { ("dec3n-xlow", DecLow), ("dec3n-xhigh", DecHigh), ("ubyte4n", Ub4), ("hend3n-xlow", Dhen) };
        foreach (var g in groups.Where(g => g.Draws != null))
        {
            var map = Geo.AssignVbs(g);
            foreach (var vb in g.Vbs)
            {
                var pe = vb.Decl.First(e => e.Usage == 1);
                var ws = new SortedDictionary<int, int>();
                for (int v = 0; v < vb.Count; v++) { int w = (short)BE16(vb.Data, v * vb.Stride + pe.Offset + 6); ws[w] = ws.GetValueOrDefault(w) + 1; }
                (float x, float y, float z) Pos(int v) { int o = v * vb.Stride + pe.Offset; return ((short)BE16(vb.Data, o), (short)BE16(vb.Data, o + 2), (short)BE16(vb.Data, o + 4)); }
                var ne = vb.Decl.First(e => e.Usage == 2);
                var tris = g.Draws!.Where(d => map.GetValueOrDefault(d.Kind) == vb).SelectMany(d => Geo.Triangles(g.Ib, d.AStart, d.ACount)).ToList();
                var score = new List<string>();
                foreach (var c in cands)
                {
                    double sum = 0; int pos = 0, n = 0; double len = 0;
                    foreach (var (a, b, cc) in tris.Take(3000))
                    {
                        var A = Pos(a); var B = Pos(b); var C = Pos(cc);
                        float ux = B.x - A.x, uy = B.y - A.y, uz = B.z - A.z, vx = C.x - A.x, vy = C.y - A.y, vz = C.z - A.z;
                        float fx = uy * vz - uz * vy, fy = uz * vx - ux * vz, fz = ux * vy - uy * vx;
                        float fl = MathF.Sqrt(fx * fx + fy * fy + fz * fz); if (fl == 0) continue;
                        var (nx, ny, nz) = c.fn(BE32(vb.Data, a * vb.Stride + ne.Offset));
                        float nl = MathF.Sqrt(nx * nx + ny * ny + nz * nz); if (nl == 0) continue;
                        double dot = (fx * nx + fy * ny + fz * nz) / fl / nl;
                        sum += Math.Abs(dot); if (dot > 0) pos++; n++; len += nl;
                    }
                    if (n > 0) score.Add($"{c.n} |dot| {sum / n:F2} pos {100.0 * pos / n:F0}% len {len / n:F2}");
                }
                var uvs = vb.Decl.Where(e => e.Usage == 3).Select(e =>
                {
                    int mn0 = int.MaxValue, mx0 = int.MinValue, mn1 = int.MaxValue, mx1 = int.MinValue;
                    for (int v = 0; v < vb.Count; v++) { int o = v * vb.Stride + e.Offset; int s0 = (short)BE16(vb.Data, o), s1 = (short)BE16(vb.Data, o + 2); mn0 = Math.Min(mn0, s0); mx0 = Math.Max(mx0, s0); mn1 = Math.Min(mn1, s1); mx1 = Math.Max(mx1, s1); }
                    return $"uv{e.Index} u {mn0}..{mx0} v {mn1}..{mx1}";
                });
                Console.WriteLine($"g{g.Index} VB#{vb.Stream} {vb.Count}x{vb.Stride} w[{string.Join(" ", ws.Take(12).Select(k => $"{k.Key}:{k.Value}"))}{(ws.Count > 12 ? $" ..{ws.Count}" : "")}] {string.Join("; ", uvs)}");
                Console.WriteLine("    " + string.Join(" | ", score));
            }
        }
    }

    public static List<Geo.Group> QuietRead(byte[] f, List<Stream> streams)
    {
        var sw = new StringWriter(); var old = Console.Out; Console.SetOut(sw);
        try { return Geo.Read(f, streams); } finally { Console.SetOut(old); }
    }

    // LOD0 bounding box of a group in metres: (centre, size).
    public static ((float x, float y, float z) c, (float x, float y, float z) s) GroupBox(Geo.Group g)
    {
        var map = Geo.AssignVbs(g);
        float[] mn = { float.MaxValue, float.MaxValue, float.MaxValue }, mx = { float.MinValue, float.MinValue, float.MinValue };
        foreach (var d in g.Draws!)
        {
            if (!map.TryGetValue(d.Kind, out var vb)) continue;
            var pe = vb.Decl.First(e => e.Usage == 1);
            for (int k = d.AStart; k < d.AStart + d.ACount; k++)
            {
                int v = g.Ib[k]; if (v == 0xFFFF || v >= vb.Count) continue;
                for (int c = 0; c < 3; c++) { float q = (short)BE16(vb.Data, v * vb.Stride + pe.Offset + c * 2) * Geo.Scale; mn[c] = Math.Min(mn[c], q); mx[c] = Math.Max(mx[c], q); }
            }
        }
        return (((mn[0] + mx[0]) / 2, (mn[1] + mx[1]) / 2, (mn[2] + mx[2]) / 2), (mx[0] - mn[0], mx[1] - mn[1], mx[2] - mn[2]));
    }

    // Census over all cars: for each material type (and slot pattern) which named parts use it.
    static void MatTypes(string dir)
    {
        var stat = new SortedDictionary<string, (int n, int cars, Dictionary<string, int> parts, Dictionary<uint, int> flags, Dictionary<uint, int> d)>();
        foreach (var path in Directory.GetFiles(dir, "*.pak_hrd"))
        {
            var f = File.ReadAllBytes(path); var streams = FindStreams(f); var groups = QuietRead(f, streams);
            var mats = Mat.Read(f); var slots = Mat.Slots(f, streams);
            var seen = new HashSet<string>();
            foreach (var g in groups.Where(g => g.Info != null))
            {
                var (c, s) = GroupBox(g); string pn = PartNames.Name(g.Info!.Part, c, s);
                pn = System.Text.RegularExpressions.Regex.Replace(pn, "_(F|R|C)?(L|R|C)(_\\d+)?$|_\\d+$|_(front|rear)_(L|R|C)(_\\d+)?$", "");
                foreach (int mi in g.Info.Mats.Distinct())
                {
                    var m = mats[mi];
                    string pat = $"{(m.A != 0 ? "A" : "-")}{(m.B != 0 ? "B" : "-")}{(m.C != 0 ? "C" : "-")}";
                    string key = $"type {m.Type,2} {pat}";
                    if (!stat.TryGetValue(key, out var e)) e = (0, 0, new(), new(), new());
                    e.n++; if (seen.Add(key)) e.cars++;
                    e.parts[pn] = e.parts.GetValueOrDefault(pn) + 1; e.flags[m.Flags] = e.flags.GetValueOrDefault(m.Flags) + 1; e.d[m.D == 0 ? 0u : 1u] = e.d.GetValueOrDefault(m.D == 0 ? 0u : 1u) + 1;
                    stat[key] = e;
                }
            }
        }
        foreach (var (k, e) in stat.Where(x => x.Value.n > 30))
            Console.WriteLine($"{k}  uses {e.n} cars {e.cars} flags [{string.Join(" ", e.flags.OrderByDescending(x => x.Value).Take(4).Select(x => $"{x.Key:X}:{x.Value}"))}] D!=0 {e.d.GetValueOrDefault(1u)}\n     {string.Join(" ", e.parts.OrderByDescending(x => x.Value).Take(10).Select(x => $"{x.Key}:{x.Value}"))}");
    }

    // Mesh of one group: range A or B, all draws, vertices of the VBs used (game coordinates, metres; uv = short / 320).
    static (List<Decimate.V>, List<Decimate.Tri>) GroupMesh(Geo.Group g, bool useA)
    {
        static float Dec(uint b) { int i = (int)(b & 1023); if (i >= 512) i -= 1024; return i / 511f; }
        var map = Geo.AssignVbs(g);
        var verts = new List<Decimate.V>(); var tris = new List<Decimate.Tri>(); var start = new Dictionary<Geo.Vb, int>();
        for (int i = 0; i < g.Draws!.Count; i++)
        {
            var d = g.Draws[i];
            if ((useA ? d.ACount : d.BCount) == 0 || !map.TryGetValue(d.Kind, out var vb)) continue;
            if (!start.ContainsKey(vb))
            {
                start[vb] = verts.Count;
                var pe = vb.Decl.First(e => e.Usage == 1); var ne = vb.Decl.First(e => e.Usage == 2); var te = vb.Decl.Where(e => e.Usage == 3).OrderBy(e => e.Index).First();
                for (int k = 0; k < vb.Count; k++)
                {
                    int o = k * vb.Stride; uint nb = BE32(vb.Data, o + ne.Offset);
                    verts.Add(new Decimate.V((short)BE16(vb.Data, o + pe.Offset) * Geo.Scale, (short)BE16(vb.Data, o + pe.Offset + 2) * Geo.Scale, (short)BE16(vb.Data, o + pe.Offset + 4) * Geo.Scale,
                        Dec(nb), Dec(nb >> 10), Dec(nb >> 20), (short)BE16(vb.Data, o + te.Offset) / 320f, (short)BE16(vb.Data, o + te.Offset + 2) / 320f));
                }
            }
            int b0 = start[vb];
            foreach (var (a, b, c) in Geo.Triangles(g.Ib, useA ? d.AStart : d.BStart, useA ? d.ACount : d.BCount))
                if (a < vb.Count && b < vb.Count && c < vb.Count) tris.Add(new Decimate.Tri(a + b0, b + b0, c + b0, g.Info!.Mats[i]));
        }
        return (verts, tris);
    }

    // OBJ of a decimation test: x negated like the car export, material per triangle, only used vertices.
    static void WriteMesh(string path, string name, List<Decimate.V> v, List<Decimate.Tri> t, string mtl)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var used = new SortedSet<int>(t.SelectMany(x => new[] { x.A, x.B, x.C }));
        var map = new Dictionary<int, int>(); int n = 1;
        var sb = new StringBuilder($"# {name}\nmtllib {mtl}\no {name}\ng {name}\n");
        foreach (var i in used)
        {
            map[i] = n++; var p = v[i];
            sb.Append(string.Format(inv, "v {0:0.######} {1:0.######} {2:0.######}\nvt {3:0.#####} {4:0.#####}\nvn {5:0.####} {6:0.####} {7:0.####}\n", -p.X, p.Y, p.Z, p.U, 1 - p.W, -p.Nx, p.Ny, p.Nz));
        }
        foreach (var grp in t.GroupBy(x => x.M).OrderBy(x => x.Key))
        {
            sb.AppendLine($"usemtl m{grp.Key:D3}");
            foreach (var x in grp) sb.AppendLine($"f {map[x.A]}/{map[x.A]}/{map[x.A]} {map[x.B]}/{map[x.B]}/{map[x.B]} {map[x.C]}/{map[x.C]}/{map[x.C]}");
        }
        File.WriteAllText(path, sb.ToString());
    }

    // Distance from points sampled on mesh `from` to the surface of mesh `to`: mean, p95, max in centimetres.
    static string SurfaceError(List<Decimate.V> vf, List<Decimate.Tri> tf, List<Decimate.V> vt, List<Decimate.Tri> tt, int samples = 4000)
    {
        var rnd = new Random(7);
        var area = new double[tf.Count]; double total = 0;
        double[] Pt(Decimate.V v) => new double[] { v.X, v.Y, v.Z };
        for (int i = 0; i < tf.Count; i++)
        {
            var a = Pt(vf[tf[i].A]); var b = Pt(vf[tf[i].B]); var c = Pt(vf[tf[i].C]);
            double ux = b[0] - a[0], uy = b[1] - a[1], uz = b[2] - a[2], wx = c[0] - a[0], wy = c[1] - a[1], wz = c[2] - a[2];
            double cx = uy * wz - uz * wy, cy = uz * wx - ux * wz, cz = ux * wy - uy * wx;
            total += area[i] = Math.Sqrt(cx * cx + cy * cy + cz * cz) / 2; area[i] = total;
        }
        var tp = tt.Select(t => (Pt(vt[t.A]), Pt(vt[t.B]), Pt(vt[t.C]))).Where(t =>
        {
            double ux = t.Item2[0] - t.Item1[0], uy = t.Item2[1] - t.Item1[1], uz = t.Item2[2] - t.Item1[2], wx = t.Item3[0] - t.Item1[0], wy = t.Item3[1] - t.Item1[1], wz = t.Item3[2] - t.Item1[2];
            double cx = uy * wz - uz * wy, cy = uz * wx - ux * wz, cz = ux * wy - uy * wx;
            return cx * cx + cy * cy + cz * cz > 1e-16;
        }).ToArray();
        static double PointTri(double[] p, double[] a, double[] b, double[] c)
        {
            // Ericson, closest point on triangle
            double[] Sub(double[] x, double[] y) => new[] { x[0] - y[0], x[1] - y[1], x[2] - y[2] };
            double Dot(double[] x, double[] y) => x[0] * y[0] + x[1] * y[1] + x[2] * y[2];
            var ab = Sub(b, a); var ac = Sub(c, a); var ap = Sub(p, a);
            double d1 = Dot(ab, ap), d2 = Dot(ac, ap);
            double[] q;
            if (d1 <= 0 && d2 <= 0) q = a;
            else
            {
                var bp = Sub(p, b); double d3 = Dot(ab, bp), d4 = Dot(ac, bp);
                if (d3 >= 0 && d4 <= d3) q = b;
                else
                {
                    double vc = d1 * d4 - d3 * d2;
                    if (vc <= 0 && d1 >= 0 && d3 <= 0) { double v = d1 / (d1 - d3); q = new[] { a[0] + v * ab[0], a[1] + v * ab[1], a[2] + v * ab[2] }; }
                    else
                    {
                        var cp = Sub(p, c); double d5 = Dot(ab, cp), d6 = Dot(ac, cp);
                        if (d6 >= 0 && d5 <= d6) q = c;
                        else
                        {
                            double vb = d5 * d2 - d1 * d6;
                            if (vb <= 0 && d2 >= 0 && d6 <= 0) { double w = d2 / (d2 - d6); q = new[] { a[0] + w * ac[0], a[1] + w * ac[1], a[2] + w * ac[2] }; }
                            else
                            {
                                double va = d3 * d6 - d5 * d4;
                                if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) { double w = (d4 - d3) / ((d4 - d3) + (d5 - d6)); q = new[] { b[0] + w * (c[0] - b[0]), b[1] + w * (c[1] - b[1]), b[2] + w * (c[2] - b[2]) }; }
                                else { double den = 1 / (va + vb + vc), v = vb * den, w = vc * den; q = new[] { a[0] + ab[0] * v + ac[0] * w, a[1] + ab[1] * v + ac[1] * w, a[2] + ab[2] * v + ac[2] * w }; }
                            }
                        }
                    }
                }
            }
            return Math.Sqrt((p[0] - q[0]) * (p[0] - q[0]) + (p[1] - q[1]) * (p[1] - q[1]) + (p[2] - q[2]) * (p[2] - q[2]));
        }
        var ds = new double[samples];
        for (int s = 0; s < samples; s++)
        {
            double r = rnd.NextDouble() * total; int lo = 0, hi = tf.Count - 1;
            while (lo < hi) { int mid = (lo + hi) / 2; if (area[mid] < r) lo = mid + 1; else hi = mid; }
            var t = tf[lo]; double u = rnd.NextDouble(), w = rnd.NextDouble(); if (u + w > 1) { u = 1 - u; w = 1 - w; }
            var a = Pt(vf[t.A]); var b = Pt(vf[t.B]); var c = Pt(vf[t.C]);
            var p = new[] { a[0] + u * (b[0] - a[0]) + w * (c[0] - a[0]), a[1] + u * (b[1] - a[1]) + w * (c[1] - a[1]), a[2] + u * (b[2] - a[2]) + w * (c[2] - a[2]) };
            double best = double.MaxValue;
            foreach (var (x, y, z) in tp) best = Math.Min(best, PointTri(p, x, y, z));
            ds[s] = best * 100;
        }
        Array.Sort(ds);
        return $"mean {ds.Average():F2} cm, p95 {ds[(int)(samples * 0.95)]:F2} cm, max {ds[^1]:F1} cm";
    }

    static void RenderMesh(string path, List<Decimate.V> v, List<Decimate.Tri> t)
        => Render.Shaded(path, v.Select(p => (p.X, p.Y, p.Z)).ToList(), t.Select(x => (x.A, x.B, x.C, x.M)).ToList());

    // Test: LOD A of one group, the game's LOD B of the same group, and our decimation of A to <ratio> of A's triangles.
    static void DecLod(string path, int group, double ratio, string outDir)
    {
        var f = File.ReadAllBytes(path);
        var g = QuietRead(f, FindStreams(f))[group];
        string name = Path.GetFileNameWithoutExtension(path), mtl = $"{name}.mtl";
        Directory.CreateDirectory(outDir);
        var (va, ta) = GroupMesh(g, true);
        var (vb, tb) = GroupMesh(g, false);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (vo, to, rep) = Decimate.Run(va, ta, ratio);
        Console.WriteLine($"A {ta.Count} triangles, game B {tb.Count} ({100.0 * tb.Count / ta.Count:F1}%), ours: {rep} in {sw.ElapsedMilliseconds} ms");
        foreach (var (label, vv, tt) in new[] { ("game B", vb, tb), ("ours  ", vo, to) })
            Console.WriteLine($"  {label} {tt.Count,5} tris: A->B {SurfaceError(va, ta, vv, tt)} | B->A {SurfaceError(vv, tt, va, ta)}");
        string tag = $"g{group:D2}";
        WriteMesh(Path.Combine(outDir, $"{name}_{tag}_A.obj"), $"{tag}_A", va, ta, mtl);
        WriteMesh(Path.Combine(outDir, $"{name}_{tag}_B_game.obj"), $"{tag}_B_game", vb, tb, mtl);
        WriteMesh(Path.Combine(outDir, $"{name}_{tag}_B_ours.obj"), $"{tag}_B_ours", vo, to, mtl);
        RenderMesh(Path.Combine(outDir, $"{name}_{tag}_A.png"), va, ta);
        RenderMesh(Path.Combine(outDir, $"{name}_{tag}_B_game.png"), vb, tb);
        RenderMesh(Path.Combine(outDir, $"{name}_{tag}_B_ours.png"), vo, to);
    }

    // Quality of range A and B of one group, read as strip and as triangle list: triangle count, share of edges used
    // by one triangle only (open edges, after welding equal positions), share of edges used by 3+ triangles,
    // long-edge share, mean edge length, and how many vertices B uses that A does not.
    static void LodB(string path, int group)
    {
        var f = File.ReadAllBytes(path);
        var g = QuietRead(f, FindStreams(f))[group];
        var map = Geo.AssignVbs(g);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var d in g.Draws!)
        {
            var vb = map[d.Kind]; var pe = vb.Decl.First(e => e.Usage == 1);
            (short, short, short) Pos(int v) => ((short)BE16(vb.Data, v * vb.Stride + pe.Offset), (short)BE16(vb.Data, v * vb.Stride + pe.Offset + 2), (short)BE16(vb.Data, v * vb.Stride + pe.Offset + 4));
            List<(int, int, int)> Tris(int s, int c, bool list)
            {
                if (!list) return Geo.Triangles(g.Ib, s, c);
                var r = new List<(int, int, int)>();
                for (int k = s; k + 2 < s + c; k += 3) if (g.Ib[k] != 0xFFFF && g.Ib[k + 1] != 0xFFFF && g.Ib[k + 2] != 0xFFFF) r.Add((g.Ib[k], g.Ib[k + 1], g.Ib[k + 2]));
                return r;
            }
            string Stat(List<(int, int, int)> t)
            {
                var ec = new Dictionary<((short, short, short), (short, short, short)), int>();
                double sum = 0; int n = 0, big = 0;
                foreach (var (a, b, c) in t)
                    foreach (var (u, v) in new[] { (a, b), (b, c), (c, a) })
                    {
                        var pu = Pos(u); var pv = Pos(v);
                        var key = Comparer<(short, short, short)>.Default.Compare(pu, pv) < 0 ? (pu, pv) : (pv, pu);
                        ec[key] = ec.GetValueOrDefault(key) + 1;
                        double l = Math.Sqrt(Math.Pow(pu.Item1 - pv.Item1, 2) + Math.Pow(pu.Item2 - pv.Item2, 2) + Math.Pow(pu.Item3 - pv.Item3, 2)) * Geo.Scale;
                        sum += l; n++; if (l > 0.6) big++;
                    }
                int one = ec.Values.Count(x => x == 1), many = ec.Values.Count(x => x >= 3);
                return string.Format(inv, "tris {0,6} open {1,4:P0} 3+ {2,4:P0} long {3,4:P1} mean {4:F3} m", t.Count, (double)one / Math.Max(1, ec.Count), (double)many / Math.Max(1, ec.Count), (double)big / Math.Max(1, n), sum / Math.Max(1, n));
            }
            var usedA = new HashSet<int>(g.Ib.Skip(d.AStart).Take(d.ACount).Select(x => (int)x));
            var usedB = new HashSet<int>(g.Ib.Skip(d.BStart).Take(d.BCount).Select(x => (int)x)); usedB.Remove(0xFFFF);
            Console.WriteLine($"draw A {d.AStart}+{d.ACount} B {d.BStart}+{d.BCount} VB {vb.Count}x{vb.Stride}");
            Console.WriteLine("  A strip: " + Stat(Tris(d.AStart, d.ACount, false)));
            Console.WriteLine("  A list : " + Stat(Tris(d.AStart, d.ACount, true)));
            if (d.BCount > 0)
            {
                Console.WriteLine("  B strip: " + Stat(Tris(d.BStart, d.BCount, false)));
                Console.WriteLine("  B list : " + Stat(Tris(d.BStart, d.BCount, true)));
                Console.WriteLine($"  B uses {usedB.Count} vertices, {usedB.Count(v => !usedA.Contains(v))} not in A; restarts A {g.Ib.Skip(d.AStart).Take(d.ACount).Count(x => x == 0xFFFF)} B {g.Ib.Skip(d.BStart).Take(d.BCount).Count(x => x == 0xFFFF)}");
            }
        }
    }

    // One line per group: part type id, node, LOD0 triangles, box centre/size (m), materials with their textures.
    static void Parts(string path)
    {
        var f = File.ReadAllBytes(path);
        var streams = FindStreams(f);
        var groups = QuietRead(f, streams);
        var mats = Mat.Read(f);
        var slots = Mat.Slots(f, streams);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string T(int s) => s == 0 ? "-" : s < slots.Length ? (slots[s] < 0 ? $"ext{s}" : $"t{slots[s]}") : $"bad{s}";
        foreach (var g in groups.Where(g => g.Info != null))
        {
            var (c, s) = GroupBox(g);
            int tris = g.Draws!.Sum(d => Geo.Triangles(g.Ib, d.AStart, d.ACount).Count);
            var ms = g.Info!.Mats.Select(i => { var m = mats[i]; return $"m{i}(t{m.Type} {T(m.A)}/{T(m.B)}/{T(m.C)} {m.Col1 & 0xFFFFFF:X6})"; });
            Console.WriteLine(string.Format(inv, "g{0,2} part {1,3:X2} node {2,3} tris {3,6} c {4,6:F2} {5,6:F2} {6,6:F2} s {7,5:F2} {8,5:F2} {9,5:F2}  {10}",
                g.Index, g.Info.Part, g.Info.Node, tris, c.x, c.y, c.z, s.x, s.y, s.z, string.Join(" ", ms)));
        }
    }

    // Every car: material table, texture slots, run info, slot references by kind.
    static void MatCheck(string dir)
    {
        int files = 0, ok = 0; var parts = new SortedDictionary<int, int>(); int extRefs = 0, bNotDxn = 0, acDxn = 0;
        foreach (var path in Directory.GetFiles(dir, "*.pak_hrd"))
        {
            files++;
            try
            {
                var f = File.ReadAllBytes(path);
                var streams = FindStreams(f);
                var groups = QuietRead(f, streams);
                var mats = Mat.Read(f);
                var slots = Mat.Slots(f, streams);
                var texFmt = streams.Select(s => ReadTexHeader(f, s.Offset)).Where(t => t != null).Select(t => t!.Fmt).ToList();
                int bad = 0;
                foreach (var m in mats)
                    foreach (var (s, isB) in new[] { (m.A, false), (m.B, true), (m.C, false) })
                    {
                        if (s == 0) continue;
                        if (s >= slots.Length) { bad++; continue; }
                        if (slots[s] < 0) { extRefs++; continue; }
                        bool dxn = texFmt[slots[s]] == 10;
                        if (isB && !dxn) bNotDxn++;
                        if (!isB && dxn) acDxn++;
                    }
                int noInfo = groups.Count(g => g.Info == null), badMat = groups.Where(g => g.Info != null).Sum(g => g.Info!.Mats.Count(i => i >= mats.Count));
                foreach (var g in groups.Where(g => g.Info != null)) parts[g.Info!.Part] = parts.GetValueOrDefault(g.Info.Part) + 1;
                bool good = bad == 0 && noInfo == 0 && badMat == 0;
                if (good) ok++;
                Console.WriteLine($"{Path.GetFileName(path),-40} mats {mats.Count,3} slots {slots.Length,3} empty {slots.Count(x => x < 0)} tex {texFmt.Count,3} badSlot {bad} noInfo {noInfo} badMat {badMat}");
            }
            catch (Exception e) { Console.WriteLine($"{Path.GetFileName(path),-40} ERROR {e.Message}"); }
        }
        Console.WriteLine($"files {files}, clean {ok}; refs to empty slots {extRefs}, B not DXN {bNotDxn}, A/C on DXN {acDxn}");
        Console.WriteLine("part ids (groups): " + string.Join(" ", parts.Select(p => $"{p.Key:X2}:{p.Value}")));
    }

    // Every car: groups, groups without draws, unresolved draws, out-of-range triangles, vertex kinds.
    static void GeoCheck(string dir)
    {
        var kinds = new Dictionary<string, int>();
        int files = 0, okFiles = 0;
        foreach (var path in Directory.GetFiles(dir, "*.pak_hrd"))
        {
            var f = File.ReadAllBytes(path);
            var sw = new StringWriter(); var old = Console.Out; Console.SetOut(sw);
            var streams = FindStreams(f);
            var groups = Geo.Read(f, streams);
            Console.SetOut(old);
            int noDraw = groups.Count(g => g.Draws == null), unres = 0, bad = 0, tris = 0;
            foreach (var g in groups.Where(g => g.Draws != null))
                foreach (var d in g.Draws!)
                {
                    var vb = Geo.VbFor(g, d, Geo.MaxIndex(g.Ib, d.AStart, d.ACount));
                    string key = $"k{d.Kind}:" + (vb?.Sig ?? "?");
                    kinds[key] = kinds.GetValueOrDefault(key) + 1;
                    if (vb == null) { unres++; continue; }
                    foreach (var t in Geo.Triangles(g.Ib, d.AStart, d.ACount)) { if (t.Item1 >= vb.Count || t.Item2 >= vb.Count || t.Item3 >= vb.Count) bad++; else tris++; }
                }
            int texCount = streams.Count(s => ReadTexHeader(f, s.Offset) != null);
            int vbCount = groups.Sum(g => g.Vbs.Count) + groups.Count, unknown = streams.Count - vbCount - texCount;
            string warn = sw.ToString().Replace(Environment.NewLine, " | ").Trim();
            bool ok = noDraw == 0 && unres == 0 && bad == 0 && unknown == 0;
            if (ok) okFiles++;
            Console.WriteLine($"{Path.GetFileName(path),-40} groups {groups.Count,3} noDraw {noDraw} unresolved {unres} bad {bad} tris {tris,6} other streams {unknown}{(warn.Length > 0 ? "  " + warn : "")}");
            files++;
        }
        Console.WriteLine($"files {files}, clean {okFiles}");
        Console.WriteLine(string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}")));
    }

    // Finds BE u16/u32 values in the first <limit> bytes, with context.
    static void Find(string path, int limit, uint[] values)
    {
        var f = File.ReadAllBytes(path);
        limit = Math.Min(limit, f.Length - 4);
        foreach (var val in values)
            for (int o = 0; o < limit; o++)
            {
                bool u32 = BE32(f, o) == val, u16 = val < 0x10000 && BE16(f, o) == val;
                if (u32 || (u16 && !(o >= 2 && BE32(f, o - 2) == val)))
                    Console.WriteLine($"{val:X} {(u32 ? "u32" : "u16")} @{o:X5}: {Hex(f, o - 24, 24)}[{Hex(f, o, 4)}] {Hex(f, o + 4, 24)}");
            }
    }

    // Walks an index stream: reports where first-use order breaks (index > max+1) and where it restarts at 0.
    static void IbScan(string path, int idx)
    {
        var f = File.ReadAllBytes(path);
        var d = FindStreams(f)[idx].Data;
        int n = d.Length / 2, max = -1, breaks = 0;
        for (int i = 0; i < n; i++)
        {
            int v = BE16(d, i * 2);
            if (v == 0xFFFF) continue;
            if (v > max + 1) { if (breaks++ < 10) Console.WriteLine($"  jump at {i}: {v} after max {max}"); max = v; continue; }
            if (v == max + 1) max = v;
            else if (v == 0 && max > 50)
            {
                // a zero after a long run: show context
                int prevMax = max;
                // look ahead: does it continue 1,2,3...?
                var ahead = string.Join(" ", Enumerable.Range(i, 12).Where(k => k < n).Select(k => BE16(d, k * 2) == 0xFFFF ? "R" : BE16(d, k * 2).ToString()));
                Console.WriteLine($"  zero at {i} (max so far {prevMax}): {ahead}");
            }
        }
        Console.WriteLine($"count {n} final max {max} breaks {breaks}");
    }

    static void DrawsCmd(string path)
    {
        var f = File.ReadAllBytes(path);
        var streams = FindStreams(f);
        var runs = Geo.ReadDraws(f, streams[0].Offset);
        // index streams: those preceded by the 40-byte IB header (count*2 == size)
        var ibs = new List<(int idx, int count)>();
        for (int i = 0; i < streams.Count; i++)
        {
            int end = streams[i].Offset - 4;
            if (P.BE32(f, end - 24) == 0x3F800000 && P.BE32(f, end - 12) * 2 == streams[i].Data.Length && P.BE32(f, end - 4) == streams[i].Data.Length)
                ibs.Add((i, streams[i].Data.Length / 2));
        }
        Console.WriteLine($"runs {runs.Count}, index streams {ibs.Count}");
        var used = new HashSet<int>();
        foreach (var r in runs)
        {
            int total = Geo.RunEnd(r);
            var ib = ibs.FirstOrDefault(x => x.count == total && !used.Contains(x.idx));
            if (ib.count > 0) used.Add(ib.idx);
            Console.WriteLine($"run @{r[0].At:X5} draws {r.Count} A {r[^1].AStart + r[^1].ACount} total {total} -> IB #{ib.idx}");
            byte[]? d = ib.count > 0 ? streams[ib.idx].Data : null;
            string Range(int s, int c)
            {
                if (d == null || c == 0) return "";
                int mn = int.MaxValue, mx = -1, first = -1;
                for (int k = s; k < s + c; k++) { int v = BE16(d, k * 2); if (v == 0xFFFF) continue; if (first < 0) first = v; mn = Math.Min(mn, v); mx = Math.Max(mx, v); }
                return $"[{mn}..{mx} first {first}]";
            }
            foreach (var x in r)
                Console.WriteLine($"    A {x.AStart,6}+{x.ACount,-6}{Range(x.AStart, x.ACount),-28} B {x.BStart,6}+{x.BCount,-5}{Range(x.BStart, x.BCount),-28} k {x.Kind} e {x.Extra:X8}");
        }
    }

    static void Scan(string path, int ctx)
    {
        var f = File.ReadAllBytes(path);
        var s = FindStreams(f);
        Console.WriteLine($"{Path.GetFileName(path)} size {f.Length} streams {s.Count} covered {s.Sum(x => x.CompLen + 4)}");
        int prevEnd = 0;
        foreach (var x in s)
        {
            Console.WriteLine($"@{x.Offset:X6} gap {x.Offset - 4 - prevEnd,6} comp {x.CompLen,7} dec {x.Data.Length,7} | {Hex(f, x.Offset - 4 - ctx, ctx)}");
            prevEnd = x.Offset + x.CompLen;
        }
        Console.WriteLine($"tail {f.Length - prevEnd}");
    }
}


