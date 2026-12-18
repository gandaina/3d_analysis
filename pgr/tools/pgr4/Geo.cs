// Geometry of a car .pak_hrd: groups of N vertex buffers sharing one index buffer, drawn by 30-byte draw records.
static class Geo
{
    // Metres per position unit: Ferrari 288 GTO header bbox (x 1.00443 / 14832, y -0.321345 / -4745),
    // wheelbase 36311 units = 2.459 m (real 2.45 m). Not yet checked on other cars.
    // Default only: the real scale is per car, taken from the car bounding box in the header (see DetectScale).
    public const float DefaultScale = 1.00443f / 14832f;
    public static float Scale = DefaultScale;

    // Car bounding box (metres, 6 floats min xyz / max xyz) in the scene header against the LOD0 vertex extents (units).
    // Several boxes can match (parts); the largest one is the whole car. Returns false when none fits.
    public record BoxScale(float Scale, int Offset, float[] Box, float[] UnitsMin, float[] UnitsMax, float ScaleZ, float OffsetErr);
    public static BoxScale? DetectScale(byte[] f, List<Group> groups, int headerEnd)
    {
        float[] mn = { 1e9f, 1e9f, 1e9f }, mx = { -1e9f, -1e9f, -1e9f };
        foreach (var g in groups.Where(g => g.Draws != null))
        {
            var map = AssignVbs(g);
            foreach (var d in g.Draws!)
            {
                if (!map.TryGetValue(d.Kind, out var vb)) continue;
                var pe = vb.Decl.First(e => e.Usage == 1);
                for (int k = d.AStart; k < d.AStart + d.ACount && k < g.Ib.Length; k++)
                {
                    int v = g.Ib[k]; if (v == 0xFFFF || v >= vb.Count) continue;
                    for (int c = 0; c < 3; c++) { float q = (short)P.BE16(vb.Data, v * vb.Stride + pe.Offset + c * 2); mn[c] = Math.Min(mn[c], q); mx[c] = Math.Max(mx[c], q); }
                }
            }
        }
        float ux = mx[0] - mn[0], uy = mx[1] - mn[1], uz = mx[2] - mn[2];
        if (ux <= 0 || uy <= 0 || uz <= 0) return null;
        BoxScale? best = null;
        for (int o = 0; o + 24 <= headerEnd; o++)
        {
            var fl = new float[6];
            bool ok = true;
            for (int i = 0; i < 6 && ok; i++) { fl[i] = BitConverter.Int32BitsToSingle((int)P.BE32(f, o + i * 4)); ok = !float.IsNaN(fl[i]) && Math.Abs(fl[i]) < 20; }
            if (!ok) continue;
            float bx = fl[3] - fl[0], by = fl[4] - fl[1], bz = fl[5] - fl[2];
            if (bx <= 0.3f || by <= 0.2f || bz <= 0.3f) continue;
            float sx = bx / ux, sy = by / uy, sz = bz / uz;
            if (sx < 2e-5f || sx > 3e-4f || Math.Abs(sx / sy - 1) > 0.03f || Math.Abs(sx / sz - 1) > 0.03f) continue;
            float offErr = Math.Max(Math.Abs(mn[0] * sx - fl[0]), Math.Max(Math.Abs(mn[1] * sx - fl[1]), Math.Abs(mn[2] * sx - fl[2])));
            if (best == null || bx > best.Box[3] - best.Box[0]) best = new BoxScale(sx, o, fl, mn.ToArray(), mx.ToArray(), sz, offErr);
        }
        return best;
    }

    public record Elem(int Type, int Usage, int Index, int Offset);
    public record Vb(int Stream, int Count, int Stride, List<Elem> Decl, byte[] Data)
    {
        public int Normals => Decl.Count(e => e.Usage == 2);
        public int Uvs => Decl.Count(e => e.Usage == 3);
        public int Positions => Decl.Count(e => e.Usage == 1);
        public string Sig => $"p{Positions}n{Normals}t{Uvs}";
    }
    public record Group(int Index, List<Vb> Vbs, int IbStream, ushort[] Ib, List<Draw>? Draws, Mat.RunInfo? Info = null);

    static readonly Dictionary<int, int> TypeSize = new() { { 7, 8 }, { 0x16, 4 }, { 6, 4 }, { 1, 4 } };

    // VB header ends with: u32 count | u32 nElem | nElem * (u16 type, u16 usage, u16 idx) | u32 count | u32 0 | u32 size | u32 complen
    static List<Elem>? ReadDecl(byte[] f, int z, int dataLen, out int count)
    {
        count = 0;
        int end = z - 4; // complen
        if (end < 12) return null;
        int size = (int)P.BE32(f, end - 4);
        int cnt = (int)P.BE32(f, end - 12);
        if (size != dataLen || cnt == 0 || size % cnt != 0) return null;
        for (int n = 1; n <= 16; n++)
        {
            int o = end - 12 - n * 6 - 4;
            if (o < 4) break;
            if (P.BE32(f, o) != n || P.BE32(f, o - 4) != cnt) continue;
            var decl = new List<Elem>();
            int off = 0;
            for (int i = 0; i < n; i++)
            {
                int t = P.BE16(f, o + 4 + i * 6), u = P.BE16(f, o + 6 + i * 6), ix = P.BE16(f, o + 8 + i * 6);
                decl.Add(new Elem(t, u, ix, off));
                off += TypeSize.GetValueOrDefault(t, 4);
            }
            if (off != size / cnt) Console.WriteLine($"  decl size {off} != stride {size / cnt} @{z:X}");
            count = cnt;
            return decl;
        }
        return null;
    }

    static bool IsIb(byte[] f, P.Stream s)
    {
        int end = s.Offset - 4;
        return P.BE32(f, end - 24) == 0x3F800000 && P.BE32(f, end - 12) * 2 == s.Data.Length && P.BE32(f, end - 4) == s.Data.Length;
    }

    public static List<Group> Read(byte[] f, List<P.Stream> streams)
    {
        var groups = new List<Group>();
        var pending = new List<Vb>();
        for (int i = 0; i < streams.Count; i++)
        {
            var s = streams[i];
            var decl = ReadDecl(f, s.Offset, s.Data.Length, out int count);
            if (decl != null) { pending.Add(new Vb(i, count, s.Data.Length / count, decl, s.Data)); continue; }
            if (!IsIb(f, s)) { if (pending.Count > 0) Console.WriteLine($"  #{i}: unknown stream after VBs"); pending.Clear(); continue; }
            var ib = new ushort[s.Data.Length / 2];
            for (int k = 0; k < ib.Length; k++) ib[k] = (ushort)P.BE16(s.Data, k * 2);
            groups.Add(new Group(groups.Count, pending, i, ib, null));
            pending = new List<Vb>();
        }
        // draw runs in header order; match by total index count, in order
        if (Environment.GetEnvironmentVariable("PGR_TAIL") == null)
        {
            // PGR4 draw records end with 8 bytes, PGR3 with 4: keep the one that matches more index buffers
            var tot = groups.Select(g => g.Ib.Length).ToHashSet(); int best = -1;
            foreach (int t in new[] { 8, 4 }) { Tail = t; int c = ReadDraws(f, streams[0].Offset).Count(r => tot.Contains(RunEnd(r))); if (c > best) { best = c; } else Tail = t == 4 ? 8 : t; }
        }
        var runs = ReadDraws(f, streams[0].Offset);
        int r = 0;
        for (int g = 0; g < groups.Count; g++)
        {
            int total = groups[g].Ib.Length;
            int found = -1;
            for (int k = r; k < runs.Count; k++)
                if (RunEnd(runs[k]) == total) { found = k; break; }
            if (found < 0) { Console.WriteLine($"  group {g} (IB #{groups[g].IbStream}, {total}): no draw run"); continue; }
            if (found != r) Console.WriteLine($"  group {g}: skipped {found - r} runs");
            Mat.RunInfo? inf = null; try { inf = Mat.Info(f, runs[found]); } catch (Exception ex) when (Environment.GetEnvironmentVariable("PGR_LENIENT") != null) { Console.WriteLine("  " + ex.Message); }
            groups[g] = groups[g] with { Draws = runs[found], Info = inf };
            r = found + 1;
        }
        var bs = DetectScale(f, groups, streams[0].Offset);
        if (bs != null) Scale = bs.Scale;
        else { Scale = DefaultScale; Console.WriteLine("  no car bounding box found: default scale"); }
        return groups;
    }

    // Kind -> VB inside a group: each kind uses one VB. Kinds with the largest max index pick first;
    // a VB whose count == max+1 wins, else the smallest untaken VB that fits, else any that fits.
    public static Dictionary<int, Vb> AssignVbs(Group g)
    {
        var res = new Dictionary<int, Vb>();
        if (g.Draws == null) return res;
        var maxByKind = g.Draws.GroupBy(d => d.Kind).ToDictionary(x => x.Key, x => x.Max(d => MaxIndex(g.Ib, d.AStart, d.ACount)));
        var taken = new HashSet<Vb>();
        foreach (var (kind, mx) in maxByKind.OrderByDescending(k => k.Value))
        {
            var fit = g.Vbs.Where(v => v.Count > mx).OrderBy(v => v.Count).ToList();
            var pick = fit.FirstOrDefault(v => v.Count == mx + 1 && !taken.Contains(v))
                       ?? fit.FirstOrDefault(v => !taken.Contains(v)) ?? fit.FirstOrDefault();
            if (pick == null) continue;
            res[kind] = pick; taken.Add(pick);
        }
        return res;
    }

    public static Vb? VbFor(Group g, Draw d, int maxIndex) => AssignVbs(g).GetValueOrDefault(d.Kind);

    // A = first index range, B = second (all B ranges follow all A ranges in the same IB); records with one range have B = 0.
    public record Draw(int At, int AStart, int ACount, int BStart, int BCount, int Kind, uint Extra, int Size)
    {
        public int End => BCount > 0 ? BStart + BCount : AStart + ACount;
    }

    // Draw record: u32 n (1 or 2) | n x (u32 start, u16 count) | u16 kind | u32 ? | 8 bytes.
    public static Draw? DrawAt(byte[] f, int o)
    {
        if (o + 32 > f.Length) return null;
        uint n = P.BE32(f, o);
        if (n != 1 && n != 2) return null;
        int p = o + 4;
        int aS = (int)P.BE32(f, p), aC = P.BE16(f, p + 4); p += 6;
        int bS = 0, bC = 0;
        if (n == 2) { bS = (int)P.BE32(f, p); bC = P.BE16(f, p + 4); p += 6; }
        if (aC == 0 || aS > 0x100000 || bS > 0x100000) return null;
        int kind = P.BE16(f, p); uint extra = P.BE32(f, p + 2);
        if (kind > 64) return null;
        return new Draw(o, aS, aC, bS, bC, kind, extra, p + 6 + Tail - o);
    }

    // A run starts with range A at index 0; following records are contiguous on A
    // (and on B when present). All B ranges start where the last A range ends.
    public static int Tail = Environment.GetEnvironmentVariable("PGR_TAIL") is string t ? int.Parse(t) : 8;
    public static List<List<Draw>> ReadDraws(byte[] f, int limit)
    {
        var runs = new List<List<Draw>>();
        for (int o = 0; o < limit; o++)
        {
            var d = DrawAt(f, o);
            if (d == null || d.AStart != 0) continue;
            var run = new List<Draw> { d };
            int p = o + d.Size;
            int bEnd = d.BCount > 0 ? d.BStart + d.BCount : -1;
            while (true)
            {
                var n = DrawAt(f, p);
                var last = run[^1];
                if (n == null || n.AStart != last.AStart + last.ACount) break;
                if (n.BCount > 0)
                {
                    if (bEnd >= 0 && n.BStart != bEnd) break;
                    bEnd = n.BStart + n.BCount;
                }
                run.Add(n); p += n.Size;
            }
            int aEnd = run[^1].AStart + run[^1].ACount;
            var firstB = run.FirstOrDefault(x => x.BCount > 0);
            if (firstB != null && firstB.BStart != aEnd) continue; // not a real run
            runs.Add(run);
            o = p - 1;
        }
        return runs;
    }

    public static int RunEnd(List<Draw> run) => run.Max(d => d.End);

    public static int MaxIndex(ushort[] ib, int start, int count)
    {
        int mx = -1;
        for (int k = start; k < start + count && k < ib.Length; k++) if (ib[k] != 0xFFFF) mx = Math.Max(mx, ib[k]);
        return mx;
    }

    // Strip with 0xFFFF restarts -> triangle list (degenerates dropped).
    public static List<(int, int, int)> Triangles(ushort[] ib, int from = 0, int count = -1)
    {
        if (count < 0) count = ib.Length - from;
        var tris = new List<(int, int, int)>();
        int end = Math.Min(ib.Length, from + count);
        int start = from;
        for (int i = from; i <= end; i++)
        {
            if (i < end && ib[i] != 0xFFFF) continue;
            for (int k = start; k + 2 < i; k++)
            {
                int a = ib[k], b = ib[k + 1], c = ib[k + 2];
                if (a == b || b == c || a == c) continue;
                if (((k - start) & 1) == 0) tris.Add((a, b, c)); else tris.Add((a, c, b));
            }
            start = i + 1;
        }
        return tris;
    }
}
