// Quadric edge-collapse decimation (test version).
// Topology is on welded positions; every face corner keeps its own normal and uv (the game splits vertices at creases,
// uv seams and lightmap seams). A collapse moves position vertices only, so corner attributes stay as authored.
// Frozen (never collapsed or moved): positions on open edges, on material borders and on uv seams.
static class Decimate
{
    public record V(float X, float Y, float Z, float Nx, float Ny, float Nz, float U, float W);
    public record Tri(int A, int B, int C, int M);

    public static (List<V> verts, List<Tri> tris, string report) Run(List<V> src, List<Tri> srcTris, double ratio)
    {
        // welded positions
        var posId = new Dictionary<(int, int, int), int>();
        var pos = new List<(double x, double y, double z)>();
        var pOf = new int[src.Count];
        for (int i = 0; i < src.Count; i++)
        {
            var p = src[i];
            var key = ((int)MathF.Round(p.X / Geo.Scale), (int)MathF.Round(p.Y / Geo.Scale), (int)MathF.Round(p.Z / Geo.Scale));
            if (!posId.TryGetValue(key, out int id)) { id = pos.Count; posId[key] = id; pos.Add((p.X, p.Y, p.Z)); }
            pOf[i] = id;
        }
        int n = pos.Count;
        var P = pos.ToArray();
        var fp = new List<int[]>(); var fc = new List<int[]>(); var fm = new List<int>(); var alive = new List<bool>();
        foreach (var t in srcTris)
        {
            int[] c = { t.A, t.B, t.C }, q = { pOf[t.A], pOf[t.B], pOf[t.C] };
            if (q[0] == q[1] || q[1] == q[2] || q[0] == q[2]) continue;
            fp.Add(q); fc.Add(c); fm.Add(t.M); alive.Add(true);
        }
        int faces = fp.Count, start = faces, target = (int)(faces * ratio);
        var vf = new HashSet<int>[n];
        for (int i = 0; i < n; i++) vf[i] = new HashSet<int>();
        for (int f = 0; f < fp.Count; f++) foreach (var q in fp[f]) vf[q].Add(f);

        double[] Cross(double[] a, double[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        double[] Edge(int a, int b) => new[] { P[b].x - P[a].x, P[b].y - P[a].y, P[b].z - P[a].z };

        var Q = new double[n][];
        for (int i = 0; i < n; i++) Q[i] = new double[10];
        for (int f = 0; f < fp.Count; f++)
        {
            var q = fp[f]; var nn = Cross(Edge(q[0], q[1]), Edge(q[0], q[2]));
            double len = Math.Sqrt(nn[0] * nn[0] + nn[1] * nn[1] + nn[2] * nn[2]); if (len < 1e-12) continue;
            double a = nn[0] / len, b = nn[1] / len, c = nn[2] / len, d = -(a * P[q[0]].x + b * P[q[0]].y + c * P[q[0]].z), w = len / 2;
            foreach (var k in q)
            {
                var m = Q[k];
                m[0] += w * a * a; m[1] += w * a * b; m[2] += w * a * c; m[3] += w * a * d; m[4] += w * b * b; m[5] += w * b * c; m[6] += w * b * d; m[7] += w * c * c; m[8] += w * c * d; m[9] += w * d * d;
            }
        }

        // frozen positions
        var frozen = new bool[n];
        static long Key(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        var edgeFaces = new Dictionary<long, List<int>>();
        for (int f = 0; f < fp.Count; f++)
            for (int e = 0; e < 3; e++)
            {
                long k = Key(fp[f][e], fp[f][(e + 1) % 3]);
                if (!edgeFaces.TryGetValue(k, out var l)) edgeFaces[k] = l = new List<int>();
                l.Add(f);
            }
        int eOpen = 0, eMat = 0, eNon = 0;
        foreach (var (k, l) in edgeFaces)
        {
            bool fz = false;
            if (l.Count == 1) { eOpen++; fz = true; } else if (l.Count > 2) { eNon++; fz = true; } else if (fm[l[0]] != fm[l[1]]) { eMat++; fz = true; }
            if (fz) { frozen[(int)(k >> 32)] = true; frozen[(int)(k & 0xFFFFFFFF)] = true; }
        }
        int seams = 0;
        var firstUv = new (float u, float w)?[n];
        for (int f = 0; f < fp.Count; f++)
            for (int e = 0; e < 3; e++)
            {
                int p = fp[f][e]; var s = src[fc[f][e]];
                if (firstUv[p] == null) { firstUv[p] = (s.U, s.W); continue; }
                if (!frozen[p] && (MathF.Abs(firstUv[p]!.Value.u - s.U) > 0.004f || MathF.Abs(firstUv[p]!.Value.w - s.W) > 0.004f)) { frozen[p] = true; seams++; }
            }
        int frozenCount = frozen.Count(x => x);
        Console.WriteLine($"  positions {n} (vertices {src.Count}), edges {edgeFaces.Count}: open {eOpen}, material {eMat}, 3+ {eNon}; frozen positions {frozenCount} (uv seams {seams})");

        double Err(double[] q, double x, double y, double z) =>
            q[0] * x * x + 2 * q[1] * x * y + 2 * q[2] * x * z + 2 * q[3] * x + q[4] * y * y + 2 * q[5] * y * z + 2 * q[6] * y + q[7] * z * z + 2 * q[8] * z + q[9];

        // candidates: (keep, remove, new position of keep, cost)
        IEnumerable<(int k, int r, (double x, double y, double z) p, double cost)> Candidates(int a, int b)
        {
            if (frozen[a] && frozen[b]) yield break;
            var qs = new double[10]; for (int i = 0; i < 10; i++) qs[i] = Q[a][i] + Q[b][i];
            if (frozen[a]) { yield return (a, b, P[a], Err(qs, P[a].x, P[a].y, P[a].z)); yield break; }
            if (frozen[b]) { yield return (b, a, P[b], Err(qs, P[b].x, P[b].y, P[b].z)); yield break; }
            yield return (a, b, P[a], Err(qs, P[a].x, P[a].y, P[a].z));
            yield return (b, a, P[b], Err(qs, P[b].x, P[b].y, P[b].z));
            var m = ((P[a].x + P[b].x) / 2, (P[a].y + P[b].y) / 2, (P[a].z + P[b].z) / 2);
            yield return (a, b, m, Err(qs, m.Item1, m.Item2, m.Item3));
            // quadric minimum, if well defined and close to the edge
            double m00 = qs[0], m01 = qs[1], m02 = qs[2], m11 = qs[4], m12 = qs[5], m22 = qs[7];
            double det = m00 * (m11 * m22 - m12 * m12) - m01 * (m01 * m22 - m12 * m02) + m02 * (m01 * m12 - m11 * m02);
            double scale = Math.Abs(m00) + Math.Abs(m11) + Math.Abs(m22);
            if (Math.Abs(det) > 1e-9 * scale * scale * scale)
            {
                double r0 = -qs[3], r1 = -qs[6], r2 = -qs[8];
                double x = (r0 * (m11 * m22 - m12 * m12) - m01 * (r1 * m22 - m12 * r2) + m02 * (r1 * m12 - m11 * r2)) / det;
                double y = (m00 * (r1 * m22 - m12 * r2) - r0 * (m01 * m22 - m12 * m02) + m02 * (m01 * r2 - r1 * m02)) / det;
                double z = (m00 * (m11 * r2 - r1 * m12) - m01 * (m01 * r2 - r1 * m02) + r0 * (m01 * m12 - m11 * m02)) / det;
                double el = Math.Sqrt(Math.Pow(P[a].x - P[b].x, 2) + Math.Pow(P[a].y - P[b].y, 2) + Math.Pow(P[a].z - P[b].z, 2));
                if (Math.Sqrt(Math.Pow(x - m.Item1, 2) + Math.Pow(y - m.Item2, 2) + Math.Pow(z - m.Item3, 2)) < el)
                    yield return (a, b, (x, y, z), Err(qs, x, y, z));
            }
        }

        bool Valid(int k, int r, (double x, double y, double z) np)
        {
            int common = vf[k].Intersect(vf[r]).Count();
            var nk = new HashSet<int>(); foreach (var f in vf[k]) foreach (var q in fp[f]) nk.Add(q);
            var nr = new HashSet<int>(); foreach (var f in vf[r]) foreach (var q in fp[f]) nr.Add(q);
            nk.Remove(k); nk.Remove(r); nr.Remove(k); nr.Remove(r);
            if (nk.Intersect(nr).Count() != common) return false; // link condition: no pinched or folded result
            foreach (var f in vf[k].Union(vf[r]))
            {
                var q = fp[f];
                if (q.Contains(k) && q.Contains(r)) continue;
                (double x, double y, double z) At(int i, bool after) => after && (i == k || i == r) ? np : P[i];
                double[] N(bool after)
                {
                    var p0 = At(q[0], after); var p1 = At(q[1], after); var p2 = At(q[2], after);
                    return Cross(new[] { p1.x - p0.x, p1.y - p0.y, p1.z - p0.z }, new[] { p2.x - p0.x, p2.y - p0.y, p2.z - p0.z });
                }
                var n0 = N(false); var n1 = N(true);
                double l0 = Math.Sqrt(n0[0] * n0[0] + n0[1] * n0[1] + n0[2] * n0[2]), l1 = Math.Sqrt(n1[0] * n1[0] + n1[1] * n1[1] + n1[2] * n1[2]);
                if (l1 < 1e-10) return false;
                if (l0 > 1e-10 && (n0[0] * n1[0] + n0[1] * n1[1] + n0[2] * n1[2]) / (l0 * l1) < 0.3) return false; // flipped or strongly turned
            }
            return true;
        }

        var ver = new int[n];
        var heap = new PriorityQueue<(int a, int b, int va, int vb), double>();
        void Push(int a, int b)
        {
            double best = double.MaxValue;
            foreach (var c in Candidates(a, b)) best = Math.Min(best, c.cost);
            if (best < double.MaxValue) heap.Enqueue((a, b, ver[a], ver[b]), best);
        }
        foreach (var k in edgeFaces.Keys) Push((int)(k >> 32), (int)(k & 0xFFFFFFFF));

        int rejected = 0;
        while (faces > target && heap.Count > 0)
        {
            heap.TryDequeue(out var e, out _);
            if (ver[e.a] != e.va || ver[e.b] != e.vb || vf[e.a].Count == 0 || vf[e.b].Count == 0) continue;
            (int k, int r, (double x, double y, double z) p, double cost)? pick = null;
            foreach (var c in Candidates(e.a, e.b).OrderBy(c => c.cost))
                if (Valid(c.k, c.r, c.p)) { pick = c; break; }
            if (pick == null) { rejected++; continue; }
            var (kk, rr, np, _) = pick.Value;
            P[kk] = np;
            for (int i = 0; i < 10; i++) Q[kk][i] += Q[rr][i];
            foreach (var f in vf[rr].ToList())
            {
                vf[rr].Remove(f);
                if (fp[f].Contains(kk))
                {
                    alive[f] = false; faces--;
                    foreach (var q in fp[f]) vf[q].Remove(f);
                    continue;
                }
                for (int i = 0; i < 3; i++) if (fp[f][i] == rr) fp[f][i] = kk;
                vf[kk].Add(f);
            }
            ver[kk]++; ver[rr]++;
            var nb = new HashSet<int>();
            foreach (var f in vf[kk]) foreach (var q in fp[f]) nb.Add(q);
            nb.Remove(kk);
            foreach (var q in nb) Push(kk, q);
        }

        // output: a vertex per (corner attributes, position)
        var outMap = new Dictionary<(int, int), int>(); var outV = new List<V>(); var outT = new List<Tri>();
        for (int f = 0; f < fp.Count; f++)
        {
            if (!alive[f]) continue;
            var ids = new int[3];
            for (int i = 0; i < 3; i++)
            {
                var key = (fc[f][i], fp[f][i]);
                if (!outMap.TryGetValue(key, out int id))
                {
                    var s = src[fc[f][i]]; var p = P[fp[f][i]];
                    id = outV.Count; outMap[key] = id; outV.Add(s with { X = (float)p.x, Y = (float)p.y, Z = (float)p.z });
                }
                ids[i] = id;
            }
            outT.Add(new Tri(ids[0], ids[1], ids[2], fm[f]));
        }
        return (outV, outT, $"triangles {start} -> {outT.Count} ({100.0 * outT.Count / start:F1}%), vertices {src.Count} -> {outV.Count}, rejected {rejected}");
    }
}
