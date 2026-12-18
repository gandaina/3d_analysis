using System.Buffers.Binary;
using System.Text;

using static BlurViewer.MaterialPool;

namespace BlurViewer;

/// <summary>Research commands for the material slot → texture table (--lab ...). Not used by the viewer.</summary>
internal static class BindLab
{
    public static void Run(string[] a)
    {
        if (a[1] == "extract") // --lab extract <root.pak> <outDir>: every \models\vehicles\<car>.model
        {
            var pak = new Pak2Archive(a[2]); Directory.CreateDirectory(a[3]);
            foreach (var e in pak.Entries.Where(e => e.DataOffset >= 0 && e.Name.StartsWith(@"\models\vehicles\", StringComparison.OrdinalIgnoreCase) && e.Name.LastIndexOf('\\') == 16 && e.Name.EndsWith(".model")))
            {
                string o = Path.Combine(a[3], Path.GetFileName(e.Name));
                if (!File.Exists(o) || new FileInfo(o).Length != e.Size) File.WriteAllBytes(o, pak.Extract(e));
            }
            Console.WriteLine(Directory.GetFiles(a[3], "*.model").Length + " modelli");
            return;
        }
        if (a[1] == "sheet") // --lab sheet <pngDir> <out.png> [cols]: contact sheet of the per-car PNGs (one --shot process per car)
        {
            var files = Directory.GetFiles(a[2], "*.png").OrderBy(x => x).ToArray();
            int cols = a.Length > 4 ? int.Parse(a[4]) : 9, w = 400, h = 250, rows = (files.Length + cols - 1) / cols;
            using var sheet = new Bitmap(cols * w, rows * h);
            using var g = Graphics.FromImage(sheet);
            g.Clear(Color.FromArgb(24, 27, 33));
            using var font = new Font("Segoe UI", 9);
            for (int i = 0; i < files.Length; i++)
            {
                try
                {
                    using var src = new Bitmap(files[i]);
                    g.DrawImage(src, new Rectangle(i % cols * w, i / cols * h, w, h));

                }
                catch (Exception ex) { g.DrawString("ERRORE " + ex.Message, font, Brushes.Red, i % cols * w + 4, i / cols * h + 20); }
                g.DrawString(Path.GetFileNameWithoutExtension(files[i]), font, Brushes.White, i % cols * w + 4, i / cols * h + 2);
            }
            sheet.Save(a[3]);
            return;
        }
        if (a[1] == "alpha") // --lab alpha <png>...: alpha histogram (0, 1-254, 255) and mean colour where alpha is 0
        {
            foreach (string f in a.Skip(2))
            {
                using var b = new Bitmap(f); int z = 0, mid = 0, full = 0;
                for (int y = 0; y < b.Height; y += 2) for (int x = 0; x < b.Width; x += 2) { int al = b.GetPixel(x, y).A; if (al == 0) z++; else if (al == 255) full++; else mid++; }
                Console.WriteLine($"{Path.GetFileName(f)} {b.Width}x{b.Height}: alpha 0 {z}, mid {mid}, 255 {full}");
            }
            return;
        }
        if (a[1] == "mat") // --lab mat <model>...: slot → texture choices of the viewer's material resolver
        {
            foreach (string f in a.Skip(2)) { Console.WriteLine("## " + Path.GetFileNameWithoutExtension(f)); Console.WriteLine(new BlurGeometry(f).Materials().Report); }
            return;
        }
        if (a[1] == "survey") // --lab survey <dir>: per car, texture names + per slot the role signature
        {
            foreach (string f in Directory.GetFiles(a[2], "*.model").OrderBy(x => x))
            {
                try
                {
                    byte[] m = File.ReadAllBytes(f);
                    var blocks = ReadBlocks(new Reader(m), m); var pool = ReadPool(m, blocks); var geo = new BlurGeometry(f);
                    var names = TextureRecords(m).Select(t => t.Name).Distinct().ToList();
                    var sig = new SortedDictionary<int, SortedSet<string>>();
                    foreach (var (part, fx, refs) in geo.MeshBindings())
                        foreach (int e in refs.Where(e => e >= 0 && e < pool.Count))
                            foreach (var (param, slot) in pool[e].Textures)
                            {
                                if (!sig.TryGetValue(slot, out var s)) sig[slot] = s = [];
                                s.Add($"{Shader(blocks[pool[e].Key].Name)}.{param.Replace("g_", "").Replace("Texture", "")}@{PartClass(part)}");
                            }
                    Console.WriteLine($"## {Path.GetFileNameWithoutExtension(f)}  {names.Count} tex, {pool.Count} pool, slots {sig.Count}: {string.Join(", ", names)}");
                    foreach (var (k, s) in sig) Console.WriteLine($"   T{k,-2} {string.Join(" ", s)}");
                }
                catch (Exception ex) { Console.WriteLine($"## {Path.GetFileNameWithoutExtension(f)} ERRORE {ex.Message}"); }
            }
            return;
        }
        byte[] d = File.ReadAllBytes(a[2]);
        switch (a[1])
        {
            case "find": // --lab find <model> <text>...: every occurrence with 48 bytes of context each side
                foreach (string s in a.Skip(3))
                {
                    byte[] k = Encoding.ASCII.GetBytes(s);
                    for (int p = 0; (p = IndexOf(d, k, p)) >= 0; p++)
                    {
                        Console.WriteLine($"== {s} @0x{p:X}");
                        Dump(d, Math.Max(0, p - 48), 48 + k.Length + 64);
                    }
                }
                break;
            case "findhex": // --lab findhex <model> <HEX> [context]
            {
                byte[] k = Convert.FromHexString(a[3]); int ctx = a.Length > 4 ? int.Parse(a[4]) : 64;
                for (int p = 0; (p = IndexOf(d, k, p)) >= 0; p++) { Console.WriteLine($"== @0x{p:X}"); Dump(d, p, ctx); }
                break;
            }
            case "texlist": // --lab texlist <model>: texture name records (name + "AR 00 01"), 40 bytes before, 48 after
                foreach (var (p, name) in TextureRecords(d))
                {
                    int e = p + 4 + name.Length;
                    Console.WriteLine($"{name,-22} @0x{p:X7} hash {Convert.ToHexString(d.AsSpan(e + 0x2C, 4))}");
                    Console.WriteLine("   before " + Convert.ToHexString(d.AsSpan(p - 40, 40)));
                    Console.WriteLine("   after  " + Convert.ToHexString(d.AsSpan(e, 64)));
                }
                break;
            case "pool": // --lab pool <model>: material blocks + value pool, texture values by parameter name
            {
                var r = new Reader(d);
                var blocks = ReadBlocks(r, d);
                for (int i = 0; i < blocks.Count; i++)
                    Console.WriteLine($"block {i,2} fx#{blocks[i].Fx,3} {blocks[i].Name,-22} size {blocks[i].ValueSize,3} " + string.Join(" ", blocks[i].Params.Select(p => $"{p.Name}:{p.Type}x{p.Count}")));
                Console.WriteLine($"blocks end 0x{r.P:X}");
                var pool = ReadPool(d, blocks);
                for (int i = 0; i < pool.Count; i++)
                    Console.WriteLine($"entry {i,3} key {pool[i].Key,3} @0x{pool[i].Start:X} {blocks[pool[i].Key].Name,-22} {pool[i].Text}");
                Console.WriteLine($"{pool.Count} entries");
                break;
            }
            case "slots": // --lab slots <model>: per texture slot, the shader/param/parts that use it; plus texture records in file order
            {
                var blocks = ReadBlocks(new Reader(d), d);
                var pool = ReadPool(d, blocks);
                var geo = new BlurGeometry(a[2]);
                var uses = new SortedDictionary<int, List<string>>();
                foreach (var (part, fx, refs) in geo.MeshBindings())
                    foreach (int e in refs.Where(e => e >= 0 && e < pool.Count))
                        foreach (var (param, slot) in pool[e].Textures)
                        {
                            if (!uses.TryGetValue(slot, out var l)) uses[slot] = l = [];
                            string u = $"{blocks[pool[e].Key].Name.Replace(".fx", "")}.{param.Replace("g_", "").Replace("Texture", "")}:{part}";
                            if (!l.Contains(u)) l.Add(u);
                        }
                foreach (var (slot, l) in uses) Console.WriteLine($"T{slot,-3} {string.Join("  ", l.Take(8))}{(l.Count > 8 ? $"  (+{l.Count - 8})" : "")}");
                Console.WriteLine("textures in file order: " + string.Join(", ", TextureRecords(d).Select(t => t.Name).Distinct()));
                break;
            }
            case "elements": // --lab elements <model>: Element records (104 bytes): first word, translation, rest
            {
                var el = TaggedContainer.FindRecord(a[2], "Element");
                for (int p = el.PayloadOffset; p + 104 <= el.End; p += 104)
                    Console.WriteLine($"0x{p:X} {Convert.ToHexString(d.AsSpan(p, 4))} pos {BinaryPrimitives.ReadSingleBigEndian(d.AsSpan(p + 40))} {BinaryPrimitives.ReadSingleBigEndian(d.AsSpan(p + 44))} {BinaryPrimitives.ReadSingleBigEndian(d.AsSpan(p + 48))} tail {Convert.ToHexString(d.AsSpan(p + 52, 52))}");
                break;
            }
            case "hex": // --lab hex <model> <offset hex> <len>
                Dump(d, Convert.ToInt32(a[3], 16), int.Parse(a[4]));
                break;
            case "perm": // --lab perm <model> <n>: arrays that are a permutation of 0..n-1 (u8/u16/u32 BE, several strides)
            {
                int n = int.Parse(a[3]);
                foreach (int size in new[] { 1, 2, 4 })
                    foreach (int stride in new[] { size, 4, 8, 12, 16, 20, 24 }.Where(s => s >= size).Distinct())
                        for (int p = 0; p + stride * n <= d.Length; p++)
                        {
                            var seen = new bool[n]; bool ok = true; var vals = new int[n];
                            for (int i = 0; i < n && ok; i++)
                            {
                                int q = p + i * stride;
                                int v = size == 1 ? d[q] : size == 2 ? BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(q)) : (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(q));
                                if (v < 0 || v >= n || seen[v]) ok = false; else { seen[v] = true; vals[i] = v; }
                            }
                            if (ok && !vals.Select((v, i) => v == i).All(x => x)) Console.WriteLine($"0x{p:X7} size {size} stride {stride}: {string.Join(",", vals)}");
                            else if (ok) Console.WriteLine($"0x{p:X7} size {size} stride {stride}: identity");
                        }
                break;
            }
            case "names": // --lab names <model>: every length-prefixed printable string (len 3..64) followed by "AR"
                for (int p = 0; p + 8 < d.Length; p++)
                {
                    int len = (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(p, 4));
                    if (len is < 3 or > 64 || p + 4 + len + 2 > d.Length) continue;
                    var v = d.AsSpan(p + 4, len);
                    bool ok = true; foreach (byte b in v) if (b < 32 || b > 126) { ok = false; break; }
                    if (!ok) continue;
                    Console.WriteLine($"0x{p:X7} {Encoding.ASCII.GetString(v)}  | {Convert.ToHexString(d.AsSpan(p + 4 + len, Math.Min(24, d.Length - p - 4 - len)))}");
                    p += 3 + len;
                }
                break;
        }
    }

    private static int IndexOf(byte[] d, byte[] k, int from) { int r = d.AsSpan(from).IndexOf(k); return r < 0 ? -1 : r + from; }

    private static void Dump(byte[] d, int start, int len)
    {
        for (int i = start; i < Math.Min(d.Length, start + len); i += 16)
        {
            int n = Math.Min(16, d.Length - i);
            string hex = Convert.ToHexString(d.AsSpan(i, n));
            string asc = new(d.AsSpan(i, n).ToArray().Select(b => b is >= 32 and <= 126 ? (char)b : '.').ToArray());
            Console.WriteLine($"{i:X7}  {string.Join(" ", Enumerable.Range(0, n).Select(j => hex.Substring(j * 2, 2))),-47}  {asc}");
        }
    }
}
