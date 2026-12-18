using System.Numerics;

// lodcheck <dir|file> [pattern] [verbose]: is range B (LOD1) drawn from the same vertices as range A?
// Per draw record with a B range: B indices outside the VB picked for its kind, B vertices A never uses ("foreign"),
// B triangles longer than any A triangle of the same draw ("spikes", the corruption seen in the viewer), and for each
// group whether another VB of the group would explain B better.
static class LodCheck
{
    // distance from p to triangle (a, b, c) (Ericson, Real-Time Collision Detection 5.1.5)
    static float PointTri(Vector3 p, (Vector3, Vector3, Vector3) t)
    {
        var (a, b, c) = t;
        Vector3 ab = b - a, ac = c - a, ap = p - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return Vector3.Distance(p, a);
        Vector3 bp = p - b; float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) return Vector3.Distance(p, b);
        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) return Vector3.Distance(p, a + d1 / (d1 - d3) * ab);
        Vector3 cp = p - c; float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) return Vector3.Distance(p, c);
        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) return Vector3.Distance(p, a + d2 / (d2 - d6) * ac);
        float va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return Vector3.Distance(p, b + (d4 - d3) / ((d4 - d3) + (d5 - d6)) * (c - b));
        float den = 1 / (va + vb + vc);
        return Vector3.Distance(p, a + ab * (vb * den) + ac * (vc * den));
    }

    static float D(uint b) { int i = (int)(b & 1023); if (i >= 512) i -= 1024; return i / 511f; }

    static List<(int, int, int)> ListTris(ushort[] ib, int from, int count)
    {
        var r = new List<(int, int, int)>();
        var v = new List<int>();
        for (int k = from; k < from + count && k < ib.Length; k++) if (ib[k] != 0xFFFF) v.Add(ib[k]);
        for (int k = 0; k + 2 < v.Count; k += 3) if (v[k] != v[k + 1] && v[k + 1] != v[k + 2] && v[k] != v[k + 2]) r.Add((v[k], v[k + 1], v[k + 2]));
        return r;
    }

    // strip where a degenerate triangle does not count for the winding parity (some encoders)
    static List<(int, int, int)> StripNoDegParity(ushort[] ib, int from, int count)
    {
        var r = new List<(int, int, int)>();
        int end = Math.Min(ib.Length, from + count), start = from;
        for (int i = from; i <= end; i++)
        {
            if (i < end && ib[i] != 0xFFFF) continue;
            int par = 0;
            for (int k = start; k + 2 < i; k++)
            {
                int a = ib[k], b = ib[k + 1], c = ib[k + 2];
                if (a == b || b == c || a == c) continue;
                if ((par++ & 1) == 0) r.Add((a, b, c)); else r.Add((a, c, b));
            }
            start = i + 1;
        }
        return r;
    }

    public static void Run(string target, string pattern, bool verbose)
    {
        var files = File.Exists(target) ? new[] { target } : Directory.GetFiles(target, pattern).OrderBy(x => x).ToArray();
        int carsBad = 0;
        long totB = 0, totForeign = 0, totSpikes = 0, totOut = 0;
        foreach (var path in files)
        {
            PgrCar car;
            try { car = PgrCar.Load(path); } catch (Exception e) { Console.WriteLine($"{Path.GetFileName(path)}: load failed {e.Message}"); continue; }
            long bTris = 0, foreign = 0, spikes = 0, outOf = 0;
            var lines = new List<string>();
            foreach (var g in car.Groups.Where(g => g.Draws != null))
            {
                var map = Geo.AssignVbs(g);
                for (int i = 0; i < g.Draws!.Count; i++)
                {
                    var d = g.Draws[i];
                    if (d.BCount == 0 || !map.TryGetValue(d.Kind, out var vb)) continue;
                    var pe = vb.Decl.First(e => e.Usage == 1);
                    Vector3 P(int v) { int o = v * vb.Stride + pe.Offset; return new Vector3((short)global::P.BE16(vb.Data, o), (short)global::P.BE16(vb.Data, o + 2), (short)global::P.BE16(vb.Data, o + 4)); }
                    var aTris = Geo.Triangles(g.Ib, d.AStart, d.ACount).Where(t => t.Item1 < vb.Count && t.Item2 < vb.Count && t.Item3 < vb.Count).ToList();
                    var bAll = Geo.Triangles(g.Ib, d.BStart, d.BCount);
                    var aVerts = aTris.SelectMany(t => new[] { t.Item1, t.Item2, t.Item3 }).ToHashSet();
                    float Edge((int, int, int) t) { var (a, b, c) = t; return Math.Max(Vector3.Distance(P(a), P(b)), Math.Max(Vector3.Distance(P(b), P(c)), Vector3.Distance(P(a), P(c)))); }
                    float aMax = aTris.Count == 0 ? 0 : aTris.Max(Edge);
                    int o = 0, f = 0, s = 0;
                    var bVerts = new HashSet<int>();
                    foreach (var t in bAll)
                    {
                        if (t.Item1 >= vb.Count || t.Item2 >= vb.Count || t.Item3 >= vb.Count) { o++; continue; }
                        foreach (var v in new[] { t.Item1, t.Item2, t.Item3 }) bVerts.Add(v);
                        if (aMax > 0 && Edge(t) > aMax * 1.5f) s++;
                    }
                    f = bVerts.Count(v => !aVerts.Contains(v));
                    bTris += bAll.Count; outOf += o; foreign += f; spikes += s;
                    if (verbose && (o > 0 || f > 0 || s > 0))
                    {
                        int bMax = Geo.MaxIndex(g.Ib, d.BStart, d.BCount), aMaxI = Geo.MaxIndex(g.Ib, d.AStart, d.ACount);
                        lines.Add($"  g{g.Index} {car.ObjNames.GetValueOrDefault(g.Index, "?")} d{i} kind {d.Kind}: A {d.ACount} idx (max {aMaxI}), B {d.BCount} idx (max {bMax}) tris {bAll.Count}; VB {g.Vbs.IndexOf(vb)} count {vb.Count} [{string.Join(",", g.Vbs.Select(x => x.Count + ":" + x.Sig))}]; out {o}, foreign verts {f}/{bVerts.Count}, spikes {s}");
                    }
                }
            }
            // decoding hypotheses for range B (and A as the baseline): face normal agreeing with the vertex normals, open edges
            foreach (var (label, useA, mode) in new[] { ("A strip", true, 0), ("B strip", false, 0), ("B list", false, 1), ("B strip no-degenerate-parity", false, 2) })
            {
                long agree = 0, total = 0, ffff = 0, idx = 0, mod3 = 0, draws = 0;
                var edges = new Dictionary<(int, int, int), int>();
                foreach (var g in car.Groups.Where(g => g.Draws != null))
                {
                    var map = Geo.AssignVbs(g);
                    foreach (var d in g.Draws!)
                    {
                        int st = useA ? d.AStart : d.BStart, cn = useA ? d.ACount : d.BCount;
                        if (d.BCount == 0 || !map.TryGetValue(d.Kind, out var vb)) continue;
                        var ne = vb.Decl.FirstOrDefault(e => e.Usage == 2);
                        var pe = vb.Decl.First(e => e.Usage == 1);
                        if (ne == null) continue;
                        draws++; idx += cn; if (cn % 3 == 0) mod3++;
                        for (int k = st; k < st + cn; k++) if (g.Ib[k] == 0xFFFF) ffff++;
                        var tris = mode == 0 ? Geo.Triangles(g.Ib, st, cn) : mode == 1 ? ListTris(g.Ib, st, cn) : StripNoDegParity(g.Ib, st, cn);
                        foreach (var (a, b, c) in tris)
                        {
                            if (a >= vb.Count || b >= vb.Count || c >= vb.Count) continue;
                            Vector3 Pp(int v) { int o = v * vb.Stride + pe.Offset; return new Vector3((short)global::P.BE16(vb.Data, o), (short)global::P.BE16(vb.Data, o + 2), (short)global::P.BE16(vb.Data, o + 4)); }
                            Vector3 Nn(int v) { uint n = global::P.BE32(vb.Data, v * vb.Stride + ne.Offset); return new Vector3(D(n), D(n >> 10), D(n >> 20)); }
                            var fn = Vector3.Cross(Pp(b) - Pp(a), Pp(c) - Pp(a));
                            if (fn.LengthSquared() < 1e-6f) continue;
                            total++;
                            if (Vector3.Dot(fn, Nn(a) + Nn(b) + Nn(c)) < 0) agree++;   // the game's winding is reversed (OBJ export flips it)
                            foreach (var (u, w) in new[] { (a, b), (b, c), (c, a) })
                            { var key = (g.Index, Math.Min(u, w), Math.Max(u, w)); edges[key] = edges.GetValueOrDefault(key) + 1; }
                        }
                    }
                }
                double open = edges.Count == 0 ? 0 : 100.0 * edges.Values.Count(x => x == 1) / edges.Count;
                Console.WriteLine($"  {label,-30} draws {draws} idx {idx} FFFF {ffff} (count%3==0 in {mod3}) tris {total}: normals agree {100.0 * agree / Math.Max(1, total):F1}%, open edges {open:F1}%");
            }
            // per strip of range B: all triangles agree, all flipped, or mixed (where the first bad one is)
            if (verbose)
            {
                int allOk = 0, allFlip = 0, mixed = 0, shown = 0;
                var firstBadAt = new Dictionary<int, int>();
                foreach (var g in car.Groups.Where(g => g.Draws != null))
                {
                    var map = Geo.AssignVbs(g);
                    foreach (var d in g.Draws!.Where(d => d.BCount > 0))
                    {
                        if (!map.TryGetValue(d.Kind, out var vb) || vb.Decl.FirstOrDefault(e => e.Usage == 2) is not { } ne) continue;
                        var pe = vb.Decl.First(e => e.Usage == 1);
                        Vector3 Pp(int v) { int o = v * vb.Stride + pe.Offset; return new Vector3((short)global::P.BE16(vb.Data, o), (short)global::P.BE16(vb.Data, o + 2), (short)global::P.BE16(vb.Data, o + 4)); }
                        Vector3 Nn(int v) { uint n = global::P.BE32(vb.Data, v * vb.Stride + ne.Offset); return new Vector3(D(n), D(n >> 10), D(n >> 20)); }
                        int s0 = d.BStart, e0 = d.BStart + d.BCount;
                        for (int i = s0; i <= e0; i++)
                        {
                            if (i < e0 && g.Ib[i] != 0xFFFF) continue;
                            var res = new List<(int k, int ok)>();   // ok: 1 agree, 0 flipped
                            for (int k = s0; k + 2 < i; k++)
                            {
                                int a = g.Ib[k], b = g.Ib[k + 1], c = g.Ib[k + 2];
                                if (a == b || b == c || a == c) continue;
                                if (((k - s0) & 1) == 1) (b, c) = (c, b);
                                var fn = Vector3.Cross(Pp(b) - Pp(a), Pp(c) - Pp(a));
                                if (fn.LengthSquared() < 1e-6f) continue;
                                res.Add((k - s0, Vector3.Dot(fn, Nn(a) + Nn(b) + Nn(c)) < 0 ? 1 : 0));
                            }
                            if (res.Count > 0)
                            {
                                int good = res.Count(x => x.ok == 1);
                                if (good == res.Count) allOk++; else if (good == 0) allFlip++; else
                                {
                                    mixed++;
                                    int fb = res.First(x => x.ok == 0).k; firstBadAt[fb] = firstBadAt.GetValueOrDefault(fb) + 1;
                                    if (shown++ < 6)
                                        Console.WriteLine($"    mixed strip g{g.Index} len {i - s0}: {string.Join("", res.Select(x => x.ok == 1 ? '+' : '-'))}  idx {string.Join(" ", Enumerable.Range(s0, Math.Min(i - s0, 40)).Select(k => g.Ib[k]))}");
                                }
                            }
                            s0 = i + 1;
                        }
                    }
                }
                Console.WriteLine($"  B strips: all agree {allOk}, all flipped {allFlip}, mixed {mixed}; first bad triangle at (strip pos: count) {string.Join(", ", firstBadAt.OrderByDescending(x => x.Value).Take(8).Select(x => $"{x.Key}:{x.Value}"))}");
            }
            if (verbose && car.Groups.FirstOrDefault(g => g.Draws != null && g.Draws.Any(d => d.BCount > 60)) is { } rg)
            {
                var rd = rg.Draws!.First(d => d.BCount > 60);
                Console.WriteLine($"  raw A g{rg.Index}: {string.Join(" ", Enumerable.Range(rd.AStart, 80).Select(k => rg.Ib[k] == 0xFFFF ? "|" : rg.Ib[k].ToString()))}");
                Console.WriteLine($"  raw B g{rg.Index}: {string.Join(" ", Enumerable.Range(rd.BStart, 120).Select(k => rg.Ib[k] == 0xFFFF ? "|" : rg.Ib[k].ToString()))}");
                // how strips begin in A and in B: first three indices equal / first two equal / distinct
                foreach (var (lab, st, cn) in new[] { ("A", 0, 0), ("B", 1, 0) })
                {
                    int t3 = 0, t2 = 0, dist = 0;
                    foreach (var g in car.Groups.Where(g => g.Draws != null))
                        foreach (var d in g.Draws!.Where(d => d.BCount > 0))
                        {
                            int s = lab == "A" ? d.AStart : d.BStart, e = s + (lab == "A" ? d.ACount : d.BCount);
                            for (int k = s; k + 2 < e; k++)
                                if (k == s || g.Ib[k - 1] == 0xFFFF)
                                {
                                    if (g.Ib[k] == g.Ib[k + 1] && g.Ib[k + 1] == g.Ib[k + 2]) t3++; else if (g.Ib[k] == g.Ib[k + 1]) t2++; else dist++;
                                }
                        }
                    Console.WriteLine($"  {lab} strip starts: triple {t3}, double {t2}, distinct {dist}");
                }
            }
            // distance of range B from the A surface: points on each B triangle (centroid + edge midpoints) to the nearest A
            // vertex of the same group (A is dense: mm spacing on the body), in cm; worst triangles listed
            {
                var dists = new List<double>();
                var worst = new List<(double cm, string what)>();
                foreach (var g in car.Groups.Where(g => g.Draws != null))
                {
                    var map = Geo.AssignVbs(g);
                    // A triangles in a grid by their bounding box (cells of ~5 cm); query = exact point-triangle distance
                    var aTris = new List<(Vector3, Vector3, Vector3)>();
                    var grid = new Dictionary<(int, int, int), List<int>>();
                    const float cell = 750;
                    (int, int, int) C(Vector3 p) => ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell), (int)MathF.Floor(p.Z / cell));
                    foreach (var d in g.Draws!)
                    {
                        if (!map.TryGetValue(d.Kind, out var vb)) continue;
                        var pe = vb.Decl.First(e => e.Usage == 1);
                        Vector3 Pa(int v) { int o = v * vb.Stride + pe.Offset; return new Vector3((short)global::P.BE16(vb.Data, o), (short)global::P.BE16(vb.Data, o + 2), (short)global::P.BE16(vb.Data, o + 4)); }
                        foreach (var (a, b, c) in Geo.Triangles(g.Ib, d.AStart, d.ACount))
                        {
                            if (a >= vb.Count || b >= vb.Count || c >= vb.Count) continue;
                            var t = (Pa(a), Pa(b), Pa(c));
                            int id = aTris.Count; aTris.Add(t);
                            var lo = C(Vector3.Min(t.Item1, Vector3.Min(t.Item2, t.Item3))); var hi = C(Vector3.Max(t.Item1, Vector3.Max(t.Item2, t.Item3)));
                            for (int x = lo.Item1; x <= hi.Item1; x++) for (int y = lo.Item2; y <= hi.Item2; y++) for (int z = lo.Item3; z <= hi.Item3; z++)
                            { if (!grid.TryGetValue((x, y, z), out var l)) grid[(x, y, z)] = l = new(); l.Add(id); }
                        }
                    }
                    float Near(Vector3 q)
                    {
                        var (cx, cy, cz) = C(q);
                        for (int r = 0; r <= 30; r++)
                        {
                            float best = float.MaxValue;
                            for (int x = cx - r; x <= cx + r; x++) for (int y = cy - r; y <= cy + r; y++) for (int z = cz - r; z <= cz + r; z++)
                                if (grid.TryGetValue((x, y, z), out var l)) foreach (var id in l) best = Math.Min(best, PointTri(q, aTris[id]));
                            if (best <= r * cell) return best;
                        }
                        return 30 * cell;
                    }
                    for (int i = 0; i < g.Draws.Count; i++)
                    {
                        var d = g.Draws[i];
                        if (d.BCount == 0 || !map.TryGetValue(d.Kind, out var vb)) continue;
                        var pe = vb.Decl.First(e => e.Usage == 1);
                        Vector3 Pp(int v) { int o = v * vb.Stride + pe.Offset; return new Vector3((short)global::P.BE16(vb.Data, o), (short)global::P.BE16(vb.Data, o + 2), (short)global::P.BE16(vb.Data, o + 4)); }
                        foreach (var (a, b, c) in Geo.Triangles(g.Ib, d.BStart, d.BCount))
                        {
                            if (a >= vb.Count || b >= vb.Count || c >= vb.Count) continue;
                            var (pa, pb, pc) = (Pp(a), Pp(b), Pp(c));
                            float m = new[] { (pa + pb + pc) / 3, (pa + pb) / 2, (pb + pc) / 2, (pa + pc) / 2 }.Max(Near);
                            double cm = m * car.Scale * 100;
                            dists.Add(cm);
                            if (cm > 3) worst.Add((cm, $"g{g.Index} {car.ObjNames.GetValueOrDefault(g.Index, "?")} d{i} tri {a},{b},{c} edge {Math.Max(Vector3.Distance(pa, pb), Math.Max(Vector3.Distance(pb, pc), Vector3.Distance(pa, pc))) * car.Scale * 100:F1} cm"));
                        }
                    }
                }
                dists.Sort();
                double Pct(double q) => dists.Count == 0 ? 0 : dists[(int)Math.Min(dists.Count - 1, q * dists.Count)];
                Console.WriteLine($"  B distance from A (cm): median {Pct(0.5):F2}, 95% {Pct(0.95):F2}, 99% {Pct(0.99):F2}, max {Pct(1):F2}; over 3 cm {worst.Count}, over 10 cm {worst.Count(w => w.cm > 10)} of {dists.Count}");
                if (verbose) foreach (var w in worst.OrderByDescending(w => w.cm).Take(15)) Console.WriteLine($"    {w.cm:F1} cm  {w.what}");
            }
            // PGR_DUMP=<part prefix>: VBs, draws and the raw B indices of those groups
            if (Environment.GetEnvironmentVariable("PGR_DUMP") is string dump)
                foreach (var g in car.Groups.Where(g => g.Draws != null && car.ObjNames.GetValueOrDefault(g.Index, "").StartsWith(dump, StringComparison.OrdinalIgnoreCase)))
                {
                    Console.WriteLine($"  dump g{g.Index} {car.ObjNames[g.Index]}: IB {g.Ib.Length}, VBs {string.Join(", ", g.Vbs.Select((v, k) => $"#{k} {v.Count}x{v.Stride} {v.Sig}"))}; kinds->VB {string.Join(", ", Geo.AssignVbs(g).Select(kv => $"{kv.Key}->#{g.Vbs.IndexOf(kv.Value)}"))}");
                    foreach (var d in g.Draws!)
                        Console.WriteLine($"    kind {d.Kind} A {d.AStart}+{d.ACount} (max {Geo.MaxIndex(g.Ib, d.AStart, d.ACount)}) B {d.BStart}+{d.BCount} (max {Geo.MaxIndex(g.Ib, d.BStart, d.BCount)}, min {Enumerable.Range(d.BStart, d.BCount).Where(k => g.Ib[k] != 0xFFFF).Select(k => (int)g.Ib[k]).DefaultIfEmpty(-1).Min()}) extra {d.Extra:X8}");
                    var d0 = g.Draws.First(d => d.BCount > 0);
                    Console.WriteLine($"    B raw: {string.Join(" ", Enumerable.Range(d0.BStart, Math.Min(d0.BCount, 150)).Select(k => g.Ib[k] == 0xFFFF ? "|" : g.Ib[k].ToString()))}");
                    Console.WriteLine($"    A raw: {string.Join(" ", Enumerable.Range(d0.AStart, 60).Select(k => g.Ib[k] == 0xFFFF ? "|" : g.Ib[k].ToString()))}");
                }
            bool bad = outOf > 0 || spikes > 0 || foreign > 0;
            if (bad) carsBad++;
            totB += bTris; totForeign += foreign; totSpikes += spikes; totOut += outOf;
            Console.WriteLine($"{car.Name}: B tris {bTris}, out of VB {outOf}, foreign verts {foreign}, spikes {spikes}");
            foreach (var l in lines.Take(40)) Console.WriteLine(l);
        }
        Console.WriteLine($"TOTAL {files.Length} cars, {carsBad} with problems; B tris {totB}, out {totOut}, foreign {totForeign}, spikes {totSpikes}");
    }
}
