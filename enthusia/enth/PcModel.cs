// Enthusia "PC" model file (car CA06 / track BG06): header 0x20, chunk at 0x20, node table at 0x40 (0x100 bytes each).
using System.Numerics;
using System.Text;

class PcModel
{
    public class Node
    {
        public int Index, DataOff, Count, Parent; public uint W4, W8;
        public Matrix4x4 M1, M2; public Vector3 BMin, BMax;
    }
    public class Mesh { public int Node, Material; public List<Vector3> P = new(); public List<Vector3> N = new(); public List<Vector2> T = new(); public List<(int p, int n, int t)[]> Tris = new(); }

    public byte[] B;
    public string Tag = "";
    public List<Node> Nodes = new();
    public List<Node>? AllNodes; // full list when Nodes is filtered (for data end offsets)
    public int NodeCount, GeomEnd;

    public PcModel(byte[] b)
    {
        B = b;
        Tag = Encoding.ASCII.GetString(b, 0x20, 4);
        // chunk at 0x20: +0x0C geometry end, +0x10 u16 slot count, +0x18 ?, +0x1C texture table, +0x20 geometry start
        // (all offsets relative to 0x20). Node slots: 0x100 bytes each from 0x40; empty slot = data offset 0.
        NodeCount = BitConverter.ToUInt16(b, 0x30);
        GeomEnd = BitConverter.ToInt32(b, 0x2C) + 0x20;
        for (int s = 0; s < NodeCount; s++)
        {
            int o = 0x40 + s * 0x100;
            if (o + 0x100 > b.Length) break;
            int d = BitConverter.ToInt32(b, o);
            if (d <= 0 || d + 0x20 >= b.Length) continue;
            var n = new Node
            {
                Index = s, DataOff = d + 0x20, W4 = BitConverter.ToUInt32(b, o + 4), W8 = BitConverter.ToUInt32(b, o + 8),
                Count = BitConverter.ToInt32(b, o + 12), Parent = BitConverter.ToInt16(b, o + 16),
                M1 = Mat(b, o + 0x40), M2 = Mat(b, o + 0xC0),
                BMin = new Vector3(F(b, o + 0x80), F(b, o + 0x84), F(b, o + 0x88)),
                BMax = new Vector3(F(b, o + 0x90), F(b, o + 0x94), F(b, o + 0x98)),
            };
            Nodes.Add(n);
        }
    }

    /// Track batches (BG06): STCYCL 4/1, UNPACK S-16 flags (bit15 = no kick; element 0 also holds the count),
    /// V2-16 UV (integer, scale 1/256 assumed), V3-32 position, V4-8 colour; MSCNT ends the batch. Not indexed.
    public float TrackUvScale = 1f / 256f;
    List<Mesh> DecodeTrack(Node nd, List<Vif.Cmd> cmds)
    {
        var res = new List<Mesh>();
        int mat = -1; Mesh? cur = null; var flags = new List<bool>();
        foreach (var c in cmds)
        {
            if (c.Op == 0xFE) { mat = BitConverter.ToUInt16(B, c.Pos + 4); continue; }
            if (c.Op == 0x01) { cur = new Mesh { Node = nd.Index, Material = mat }; flags.Clear(); continue; }
            if (cur == null) continue;
            int op = c.Op & 0x6F;
            if (op == 0x61) for (int k = 0; k < c.Num; k++) flags.Add((BitConverter.ToUInt16(B, c.DataPos + k * 2) & 0x8000) != 0);
            else if (op == 0x65) for (int k = 0; k < c.Num; k++) cur.T.Add(new Vector2(BitConverter.ToInt16(B, c.DataPos + k * 4) * TrackUvScale, BitConverter.ToInt16(B, c.DataPos + k * 4 + 2) * TrackUvScale));
            else if (op == 0x68) for (int k = 0; k < c.Num; k++) cur.P.Add(new Vector3(F(B, c.DataPos + k * 12), F(B, c.DataPos + k * 12 + 4), F(B, c.DataPos + k * 12 + 8)));
            else if (c.Op == 0x17 && cur.P.Count > 0)
            {
                int n = Math.Min(cur.P.Count, flags.Count);
                for (int k = 2; k < n; k++)
                {
                    if (flags[k]) continue;
                    int t = Math.Min(k, cur.T.Count - 1);
                    if ((k & 1) == 0) cur.Tris.Add(new[] { (k - 2, -1, k - 2), (k - 1, -1, k - 1), (k, -1, k) });
                    else cur.Tris.Add(new[] { (k - 1, -1, k - 1), (k - 2, -1, k - 2), (k, -1, k) });
                }
                if (cur.T.Count < cur.P.Count) while (cur.T.Count < cur.P.Count) cur.T.Add(Vector2.Zero);
                res.Add(cur); cur = null;
            }
        }
        return res;
    }

    /// Car spec (.wd, 488 bytes): wheelbase +0x10, track F +0x14, track R +0x18. Wheel slots per LOD (16 slots):
    /// 1,2 front (2 = mirrored), 3,4 rear; calipers 5-8 follow 1-4. Assumed: rear axle at z=0, front at z=wheelbase,
    /// slot 1/3 on -X; wheel centre height = wheel bbox top (radius).
    public void PlaceWheels(byte[] wd)
    {
        float wb = F(wd, 0x10), tf = F(wd, 0x14), tr = F(wd, 0x18);
        var byIdx = Nodes.Concat(AllNodes ?? new()).GroupBy(n => n.Index).ToDictionary(g => g.Key, g => g.First());
        foreach (var n in Nodes)
        {
            int s = n.Index % 16; if (s < 1 || s > 8) continue;
            int w = (s - 1) % 4; // 0 FL?,1 FR?,2 RL?,3 RR?
            var wheel = byIdx.TryGetValue(n.Index - (s > 4 ? 4 : 0), out var wn) ? wn : n;
            float r = wheel.BMax.Y;
            // slot 1/3 outer face (rim spokes, hub decal) is at local +X = car's right in the left-handed source;
            // slots 2/4 store already X-mirrored vertices (their 180-degree matrix is not applied).
            float x = (w % 2 == 0 ? 1 : -1) * (w < 2 ? tf : tr) / 2, z = w < 2 ? wb : 0;
            n.M1 = Matrix4x4.CreateTranslation(x, r, z);
        }
    }

    static float F(byte[] b, int o) => BitConverter.ToSingle(b, o);
    static Matrix4x4 Mat(byte[] b, int o) => new(F(b, o), F(b, o + 4), F(b, o + 8), F(b, o + 12), F(b, o + 16), F(b, o + 20), F(b, o + 24), F(b, o + 28),
        F(b, o + 32), F(b, o + 36), F(b, o + 40), F(b, o + 44), F(b, o + 48), F(b, o + 52), F(b, o + 56), F(b, o + 60));

    /// Decode all VIF batches starting at node data offset until a stop (non-VIF data) or the next node's data.
    public List<Mesh> Decode(Node nd, int end, out int stop)
    {
        var res = new List<Mesh>();
        int p = nd.DataOff;
        while (p < end && p + 16 <= B.Length && BitConverter.ToUInt64(B, p) == 0 && BitConverter.ToUInt64(B, p + 8) == 0) p += 16;
        var cmds = Vif.Walk(B, p, end, out stop);
        Mesh? cur = null; int mat = -1;
        if (Tag == "BG06") return DecodeTrack(nd, cmds);
        foreach (var c in cmds)
        {
            if (c.Op == 0xFE) { mat = BitConverter.ToUInt16(B, c.Pos + 4); continue; }
            if (c.Op == 0x10) { cur = new Mesh { Node = nd.Index, Material = mat }; res.Add(cur); continue; }
            if (cur == null || c.Op < 0x60) continue;
            int op = c.Op & 0x6F;
            if (op == 0x6C) continue; // batch header
            if (op == 0x68) for (int k = 0; k < c.Num; k++) cur.P.Add(new Vector3(F(B, c.DataPos + k * 12), F(B, c.DataPos + k * 12 + 4), F(B, c.DataPos + k * 12 + 8)));
            else if (op == 0x69) for (int k = 0; k < c.Num; k++) cur.N.Add(new Vector3(S(c.DataPos + k * 6), S(c.DataPos + k * 6 + 2), S(c.DataPos + k * 6 + 4)));
            else if (op == 0x64) for (int k = 0; k < c.Num; k++) cur.T.Add(new Vector2(F(B, c.DataPos + k * 8), F(B, c.DataPos + k * 8 + 4)));
            else if (op == 0x6D)
            {
                // strip: (pos|ADC, nrm, uv, colour); triangle on every vertex without ADC (bit 15)
                var v = new List<(int p, int n, int t, bool adc)>();
                for (int k = 0; k < c.Num; k++)
                {
                    int o = c.DataPos + k * 8;
                    ushort a = BitConverter.ToUInt16(B, o), nn = BitConverter.ToUInt16(B, o + 2), t = BitConverter.ToUInt16(B, o + 4);
                    v.Add((a & 0x1FFF, nn == 0xFFFF ? -1 : nn & 0x1FFF, t & 0x1FFF, (a & 0x8000) != 0));
                }
                // Parity restarts with each strip (two ADC vertices in a row = new strip). Checked on the Eunos:
                // with this order 4829 of 4836 lit triangles agree with their vertex normals (source = left-handed).
                int s0 = 0;
                for (int k = 2; k < v.Count; k++)
                {
                    if (v[k].adc) { if (k + 1 < v.Count && v[k + 1].adc) s0 = k; continue; }
                    var A = v[k - 2]; var Bv = v[k - 1]; var C = v[k];
                    if (((k - s0) & 1) == 0) cur.Tris.Add(new[] { (Bv.p, Bv.n, Bv.t), (A.p, A.n, A.t), (C.p, C.n, C.t) });
                    else cur.Tris.Add(new[] { (A.p, A.n, A.t), (Bv.p, Bv.n, Bv.t), (C.p, C.n, C.t) });
                }
            }
        }
        return res;
        float S(int o) => BitConverter.ToInt16(B, o) / 16384f; // 1.14 fixed point: unit normals (checked |n| = 1.000)
    }

    /// One built triangle. Corner arrays are in strip order; Ord = the order of the written (outward) triangle.
    public sealed class Tri
    {
        public int Material;
        public Vector3[] P = null!;   // output position: node M1 applied (X negated only with ENTH_MIRROR=1)
        public Vector3[] N = null!;   // outward unit normal (flat face normal when the batch has none)
        public Vector2[] T = null!;   // source UV (v down; the OBJ writes 1 - v)
        public int[] Ord = null!;
        public Vector3[] Raw = null!; // node M1 positions, never mirrored (previews)
    }
    /// One part (node slot) as it is exported: name lodN_body / lodN_wheel_FL ... (nodeNNN for tracks), triangles in batch order.
    public sealed class Part { public string Name = ""; public int Node; public List<Tri> Tris = new(); }
    public sealed class MeshSet { public List<Part> Parts = new(); public int Passes, Dropped; public int TriCount => Parts.Sum(p => p.Tris.Count); }
    public string SourcePath = "";

    /// Model with all node slots, wheels placed from the sibling 488-byte .wd and the default body colour (cars).
    public static PcModel Open(string pcPath)
    {
        var m = new PcModel(File.ReadAllBytes(pcPath)) { SourcePath = pcPath };
        m.AllNodes = m.Nodes.ToList();
        string dir = Path.GetDirectoryName(Path.GetFullPath(pcPath))!;
        var wd = Directory.GetFiles(dir).FirstOrDefault(f => new FileInfo(f).Length == 488);
        if (m.Tag == "CA06" && wd != null) m.PlaceWheels(File.ReadAllBytes(wd));
        if (m.Tag == "CA06") m.Paint = ReadPaint(dir);
        return m;
    }

    /// Mesh of slots a0..a1 exactly as the exports write it: one part per slot, degenerate strip triangles dropped,
    /// extra passes (no normals, same triangles as a lit batch) dropped, outward winding, normals pointing out.
    /// The source is right-handed (front +Z, Y up, +X = car's left); ENTH_MIRROR=1 negates X (old export).
    public MeshSet BuildMeshes(int a0, int a1, Action<string>? log = null)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var res = new MeshSet();
        HashSet<int>? runtimeTex = null;
        var starts = (AllNodes ?? Nodes).Select(n => n.DataOff).OrderBy(x => x).ToList();
        foreach (var nd in Nodes.Where(n => n.Index >= a0 && n.Index <= a1))
        {
            int end = starts.FirstOrDefault(s => s > nd.DataOff, GeomEnd);
            var meshes = Decode(nd, end, out int stop);
            log?.Invoke($"node {nd.Index}: {meshes.Count} batches, {meshes.Sum(x => x.Tris.Count)} tris, stop {stop:X6} / next {end:X6}");
            var nrmMat = nd.M1; nrmMat.Translation = Vector3.Zero;
            Vector3 Pos(Mesh me, int i) { var q = Vector3.Transform(me.P[i], nd.M1); return NoMirror ? q : new Vector3(-q.X, q.Y, q.Z); }
            string Key(Vector3 a) => string.Create(inv, $"{a.X:F4},{a.Y:F4},{a.Z:F4}");
            string TriKey(Mesh me, (int p, int n, int t)[] tr) => string.Join('|', tr.Select(x => Key(me.P[x.p])).OrderBy(s => s));
            bool Valid(Mesh me, (int p, int n, int t)[] tr) => tr.All(x => x.p < me.P.Count && x.t < me.T.Count && x.n < me.N.Count);
            // extra passes: unlit batch whose triangles are (>= 90%) already in a lit batch (or an earlier unlit one) of this part
            // lit batch: dropped only when an earlier lit batch with the same texture has the same triangles (second pass)
            var seen = new HashSet<string>(); var seenTex = new HashSet<string>(); var drop = new HashSet<Mesh>();
            runtimeTex ??= GeomEnd + 4 <= B.Length && Encoding.ASCII.GetString(B, GeomEnd, 4) == "GS02"
                ? new Gs02(B, GeomEnd).Texs.Where(t => t.Tbp == 0x3FFF).Select(t => t.Index).ToHashSet() : new HashSet<int>();
            foreach (var me in meshes.Where(x => x.N.Count > 0).Concat(meshes.Where(x => x.N.Count == 0)))
            {
                var tk = me.Tris.Where(t => Valid(me, t)).Select(t => TriKey(me, t)).ToList();
                string tx = MaterialTexture(me.Material) + "#";
                bool rt = runtimeTex.Contains(MaterialTexture(me.Material)); // TBP 3FFF: env map / shared texture
                bool dup = tk.Count > 0 && (me.N.Count == 0 || rt ? tk.Count(seen.Contains) : tk.Count(k => seenTex.Contains(tx + k))) >= tk.Count * 0.9;
                // wheel slots: flat disc over the whole wheel face with a runtime texture (blur/glow disc, Odyssey mat 24)
                if (!dup && rt && Tag == "CA06" && nd.Index % 16 is >= 1 and <= 4 && me.P.Count > 0 && me.P.Max(p => p.X) - me.P.Min(p => p.X) < 0.02f) dup = true;
                if (dup) { drop.Add(me); res.Passes++; continue; }
                foreach (var k in tk) { seen.Add(k); seenTex.Add(tx + k); }
            }
            var keep = meshes.Where(me => !drop.Contains(me)).ToList();
            if (keep.Count == 0) continue;
            var part = new Part { Name = Tag == "BG06" ? $"node{nd.Index:D3}" : SlotName(nd.Index), Node = nd.Index };
            res.Parts.Add(part);
            var pIdx = new Dictionary<string, int>();
            foreach (var me in keep)
            {
                foreach (var tr in me.Tris)
                {
                    if (!Valid(me, tr)) continue;
                    var P3 = tr.Select(x => Pos(me, x.p)).ToArray();
                    var pi = P3.Select(p => { string k = Key(p); if (!pIdx.TryGetValue(k, out int i)) { i = pIdx.Count; pIdx[k] = i; } return i; }).ToArray();
                    if (pi[0] == pi[1] || pi[1] == pi[2] || pi[0] == pi[2]) { res.Dropped++; continue; }
                    Vector3[]? N3 = null;
                    if (tr.All(x => x.n >= 0))
                        N3 = tr.Select(x =>
                        {
                            // stored normals point INTO the model (Eunos: 3968 of 4542 inward) -> negated; X mirrored
                            var n = Vector3.TransformNormal(me.N[x.n], nrmMat); n = NoMirror ? -n : new Vector3(n.X, -n.Y, -n.Z);
                            return n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.UnitY;
                        }).ToArray();
                    // strip order agrees with the (inward) stored normals; mirrored X + outward normals = same order.
                    // Lit triangles are also checked against their normals; unlit ones get the flat face normal.
                    int[] ord = { 0, 1, 2 };
                    if (N3 != null && Vector3.Dot(Vector3.Cross(P3[1] - P3[0], P3[2] - P3[0]), N3[0] + N3[1] + N3[2]) < 0) ord = new[] { 0, 2, 1 };
                    if (N3 == null && NoMirror) ord = new[] { 0, 2, 1 }; // unmirrored: strip order is the reverse of outward
                    if (N3 == null) { var fn = Vector3.Normalize(Vector3.Cross(P3[ord[1]] - P3[ord[0]], P3[ord[2]] - P3[ord[0]])); N3 = new[] { fn, fn, fn }; }
                    part.Tris.Add(new Tri
                    {
                        Material = me.Material, P = P3, N = N3, T = tr.Select(x => me.T[x.t]).ToArray(), Ord = ord,
                        Raw = tr.Select(x => Vector3.Transform(me.P[x.p], nd.M1)).ToArray(),
                    });
                }
            }
        }
        return res;
    }

    /// OBJ of slots a0..a1 (node M1 applied; car wheels placed from the sibling 488-byte .wd). Returns triangle count.
    public static int ExportObj(string pcPath, int a0, int a1, string objPath, string? png, bool verbose)
        => Open(pcPath).WriteObj(a0, a1, objPath, png, verbose);

    /// OBJ + MTL (+ PNG textures next to it) of slots a0..a1 of this model, with the current Paint. Returns triangle count.
    /// include(part, material) = false leaves those triangles out (viewer: unticked parts / materials).
    public int WriteObj(int a0, int a1, string objPath, string? png, bool verbose, Func<Part, int, bool>? include = null)
    {
        var m = this;
        var set = m.BuildMeshes(a0, a1, verbose ? Console.WriteLine : null);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var sb = new StringBuilder($"# Enthusia {m.Tag} {Path.GetFileName(Path.GetDirectoryName(m.SourcePath))} slots {a0}-{a1}\n");
        var prev = new List<(Vector3, Vector3, Vector3, int)>();
        var sbMats = new List<(string, int)>();
        var ttris = new List<Preview.TTri>(); Dictionary<int, Preview.TexImg>? texImgs = null;
        // One object per part (slot), vertices/uv/normals welded inside the part (BuildMeshes has the geometry rules).
        int vb = 1;
        foreach (var part in set.Parts)
        {
            if (include != null && !part.Tris.Any(t => include(part, t.Material))) continue;
            // ZModeler 2.2.6 OBJ import: ignores o/g (object name = usemtl name) and wants v/vt/vn with the SAME
            // index (like the PGR4 OBJ it reads): one OBJ vertex per (position, uv, normal), material = <part>_mNNN.
            sb.Append($"o {part.Name}\ng {part.Name}\n");
            var cIdx = new Dictionary<string, int>();
            var vOut = new StringBuilder(); var fOut = new StringBuilder();
            int lastMat = int.MinValue;
            foreach (var tri in part.Tris)
            {
                if (include != null && !include(part, tri.Material)) continue;
                if (tri.Material != lastMat) { string mn = $"{part.Name}_m{tri.Material:D3}"; fOut.Append($"usemtl {mn}\n"); lastMat = tri.Material; sbMats.Add((mn, tri.Material)); }
                fOut.Append('f');
                foreach (int o in tri.Ord)
                {
                    var p = tri.P[o]; var t = tri.T[o]; var n = tri.N[o];
                    string k = string.Create(inv, $"v {p.X:F5} {p.Y:F5} {p.Z:F5}\nvt {t.X:F5} {1 - t.Y:F5}\nvn {n.X:F4} {n.Y:F4} {n.Z:F4}\n");
                    if (!cIdx.TryGetValue(k, out int i)) { i = cIdx.Count; cIdx[k] = i; vOut.Append(k); }
                    fOut.Append($" {vb + i}/{vb + i}/{vb + i}");
                }
                fOut.Append('\n');
                prev.Add((tri.Raw[0], tri.Raw[1], tri.Raw[2], m.Tag == "BG06" ? part.Node : part.Node % 16));
                if (png != null)
                {
                    Preview.TexImg? img;
                    if (m.Tag == "CA06") img = m.MaterialImage(tri.Material)?.img ?? m.FlatImage(tri.Material);
                    else { texImgs ??= m.TextureImages(); img = texImgs.GetValueOrDefault(m.MaterialTexture(tri.Material)); }
                    ttris.Add(new Preview.TTri(tri.Raw[0], tri.Raw[1], tri.Raw[2], tri.T[0], tri.T[1], tri.T[2], img));
                }
            }
            sb.Append(vOut).Append(fOut);
            vb += cIdx.Count;
        }
        sb.Append($"# {set.Passes} extra-pass batches and {set.Dropped} degenerate triangles left out\n");
        // materials -> textures: PNG next to the OBJ (ZModeler), shared by the LOD files of a car;
        // track OBJs share one folder, so their PNGs get the OBJ name as prefix.
        var mtl = new StringBuilder("# Enthusia materials (name = part_mNNN: ZModeler names objects after the material)\n");
        string texPrefix = m.Tag == "BG06" ? Path.GetFileNameWithoutExtension(objPath) + "_" : "";
        string objDir = Path.GetDirectoryName(Path.GetFullPath(objPath))!;
        if (m.Tag == "CA06")
        {
            if (m.Paint != null) mtl.Append($"# body colour: {m.Paint.Value.name} ({m.Paint.Value.r:X2} {m.Paint.Value.g:X2} {m.Paint.Value.b:X2}), {(m.PaintIndex == 0 ? "first entry" : $"entry {m.PaintIndex}")} of the car colour file\n");
            foreach (var (mn, mi) in sbMats.Distinct())
            {
                var (ti, paint, areg, blend) = m.MaterialInfo(mi);
                mtl.Append($"newmtl {mn}\n# game material {mi}, texture {ti}, paint layer {(paint == 0xFF ? "-" : paint.ToString())}, ALPHA {areg:X2}, blend {(blend ? "on" : "off")}\nKa 0 0 0\nKs 0 0 0\n");
                var tf = m.MaterialPng(mi, objDir, "");
                var flat = m.FlatImage(mi);
                if (tf != null) mtl.Append($"Kd 1 1 1\nmap_Kd {tf}\n\n");
                else if (flat != null) mtl.Append(string.Format(inv, "Kd {0:F3} {1:F3} {2:F3}\n# texture {3} not in the file, body colour\n\n", flat.Rgba[0] / 255f, flat.Rgba[1] / 255f, flat.Rgba[2] / 255f, ti));
                else mtl.Append($"Kd 0.7 0.7 0.7\n# texture {ti} loaded at runtime from a shared file (tyre/env/plate)\n\n");
            }
        }
        var texFiles = m.Tag == "CA06" ? new Dictionary<int, string>() : m.WriteTextures(objDir, texPrefix);
        var allImgs = m.Tag == "CA06" ? new Dictionary<int, Preview.TexImg>() : texImgs ?? m.TextureImages();
        foreach (var (mn, mi) in m.Tag == "CA06" ? Enumerable.Empty<(string, int)>() : sbMats.Distinct())
        {
            int ti = m.MaterialTexture(mi);
            mtl.Append($"newmtl {mn}\n# game material {mi}, texture {ti}\nKa 0 0 0\nKs 0 0 0\n");
            if (ti >= 0 && texFiles.TryGetValue(ti, out var tf)) mtl.Append($"Kd 1 1 1\nmap_Kd {tf}\n\n");
            else if (allImgs.TryGetValue(ti, out var flat) && flat.W == 1)
                mtl.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture, "Kd {0:F3} {1:F3} {2:F3}\n# texture {3} = runtime buffer (paint), colour = its palette average\n\n", flat.Rgba[0] / 255f, flat.Rgba[1] / 255f, flat.Rgba[2] / 255f, ti));
            else mtl.Append($"Kd 0.7 0.7 0.7\n# texture {ti} loaded at runtime from a shared file (tyre/env/plate)\n\n");
        }
        string mtlName = Path.ChangeExtension(Path.GetFileName(objPath), ".mtl");
        File.WriteAllText(Path.ChangeExtension(objPath, ".mtl"), mtl.ToString());
        File.WriteAllText(objPath, $"mtllib {mtlName}\n" + sb.ToString());
        int shownNodes = m.Nodes.Count(n => n.Index >= a0 && n.Index <= a1);
        if (png != null && prev.Count > 0) { if (m.Tag == "BG06") Preview.RenderTop(prev.Where(t => t.Item4 != 0 || shownNodes < 2).ToList(), png); else Preview.RenderTextured(ttris, png); }
        return prev.Count;
    }

    /// Material table right after the node table (0x40 bytes each, count u16 at 0x32): +2 u16 = texture index.
    public int MaterialTexture(int mi)
    {
        int mc = BitConverter.ToUInt16(B, 0x32), p = 0x40 + NodeCount * 0x100 + mi * 0x40;
        if (mi < 0 || mi >= mc || p + 4 > B.Length) return -1;
        return BitConverter.ToUInt16(B, p + 2);
    }

    /// Material entry fields read so far (0x40 bytes, u16 words):
    ///  w2 high byte = paint layer (0 = body colour, 1 = second layer, FF = none); w2 low byte = light/state group (0F = always)
    ///  w16 = GS ALPHA register: 0x44 (Cs-Cd)*As+Cd normal, 0x48 Cs*As+Cd additive (lights), 0x58 Cs*Ad+Cd = reflection pass
    ///        scaled by the alpha the base pass left in the frame buffer -> on opaque materials texture alpha = reflection mask
    ///  w28 bit 0x1000 = alpha blending on (decals, badges, lights); 8002 materials (body panels) are opaque.
    public (int tex, int paint, int alphaReg, bool blend) MaterialInfo(int mi)
    {
        int mc = BitConverter.ToUInt16(B, 0x32), p = 0x40 + NodeCount * 0x100 + mi * 0x40;
        if (mi < 0 || mi >= mc || p + 0x40 > B.Length) return (-1, 0xFF, 0, false);
        return (BitConverter.ToUInt16(B, p + 2), B[p + 5], BitConverter.ToUInt16(B, p + 32), (BitConverter.ToUInt16(B, p + 56) & 0x1000) != 0);
    }

    /// Body colour (first entry of the car colour file: sub-file 005, u32 count, 0x34-byte entries, RGBA at +8, names after).
    public (byte r, byte g, byte b, string name)? Paint;
    public int PaintIndex; // entry of the colour file Paint came from (MTL comment)
    public static (byte, byte, byte, string)? ReadPaint(string carDir)
    {
        var all = ReadPaints(carDir);
        return all.Count == 0 ? null : all[0];
    }

    /// Every entry of the car colour file: u32 count, 0x34-byte entries (u32 id, u32 name offset (absolute), RGBA), names after.
    /// Set A: sub-file 005; set B: sub-file 003 (same bytes; its 005 is another file) -> found by its layout.
    public static List<(byte r, byte g, byte b, string name)> ReadPaints(string carDir)
    {
        var r = new List<(byte, byte, byte, string)>();
        var f = ColourFile(carDir); if (f == null) return r;
        var b = File.ReadAllBytes(f); if (b.Length < 4 + 0x34) return r; // one entry = 56 bytes + name (storia X4, R34 S-tune, esprit S2: 62 bytes)
        int n = BitConverter.ToInt32(b, 0); if (n < 1 || n > 64 || 4 + n * 0x34 > b.Length) return r;
        for (int i = 0; i < n; i++)
        {
            int p = 4 + i * 0x34;
            int s = BitConverter.ToInt32(b, p + 4); string name = "";
            if (s >= 0 && s < b.Length) { int e = Array.IndexOf(b, (byte)0, s); name = Encoding.ASCII.GetString(b, s, (e < 0 ? b.Length : e) - s); }
            r.Add((b[p + 8], b[p + 9], b[p + 10], name));
        }
        return r;
    }

    /// Colour file of a car folder: 005.* when it has the layout (set A), else the sub-file whose layout fits (set B: 003.*).
    public static string? ColourFile(string carDir)
    {
        var f5 = Directory.GetFiles(carDir, "005.*").FirstOrDefault();
        if (f5 != null && IsColourFile(File.ReadAllBytes(f5))) return f5;
        return Directory.GetFiles(carDir).Where(x => !x.EndsWith(".pc") && new FileInfo(x).Length < 0x10000).OrderBy(x => x)
            .FirstOrDefault(x => IsColourFile(File.ReadAllBytes(x)));
    }

    /// u32 count 1..64, the table fits, entry 0's name starts right after the table, every name offset inside the file.
    public static bool IsColourFile(byte[] b)
    {
        if (b.Length < 4 + 0x34) return false;
        int n = BitConverter.ToInt32(b, 0); if (n < 1 || n > 64 || 4 + n * 0x34 > b.Length) return false;
        if (BitConverter.ToInt32(b, 8) != 4 + n * 0x34) return false;
        for (int i = 0; i < n; i++) { int s = BitConverter.ToInt32(b, 4 + i * 0x34 + 4); if (s < 4 + n * 0x34 || s >= b.Length) return false; }
        return true;
    }

    /// Forget which material PNGs were written (a new export with another paint rewrites them).
    public void ForgetWrittenPngs() => _written.Clear();

    readonly Dictionary<int, byte[]?> _px = new();
    Gs02? _g2; GsMem? _mem;
    byte[]? Pixels(int ti)
    {
        if (_px.TryGetValue(ti, out var c)) return c;
        if (_g2 == null) { if (GeomEnd + 4 > B.Length || Encoding.ASCII.GetString(B, GeomEnd, 4) != "GS02") return null; _g2 = new Gs02(B, GeomEnd); _mem = _g2.LoadMemory(); }
        var t = _g2.Texs.FirstOrDefault(x => x.Index == ti);
        return _px[ti] = t == null ? null : _g2.Decode(t, _mem!, TexBase, ClutBase);
    }

    /// Texture of a material as it should look in a modeller: opaque when the material does not blend,
    /// multiplied by the body colour (PS2 modulate, 0x80 = 1.0) when it is a paint-layer-0 material.
    /// Returns (image, variant suffix) or null when the texture is not in the file (TBP 3FFF, shared/runtime).
    public (Preview.TexImg img, string suffix)? MaterialImage(int mi)
    {
        var (ti, paint, _, blend) = MaterialInfo(mi);
        var px = ti >= 0 ? Pixels(ti) : null; if (px == null) return null;
        var t = _g2!.Texs.First(x => x.Index == ti);
        bool painted = Tag == "CA06" && paint == 0 && Paint != null, opaque = Tag == "CA06" && (!blend || paint == 0);
        if (!painted && !opaque) return (new Preview.TexImg(px, t.W, t.H), "");
        var o = (byte[])px.Clone();
        for (int i = 0; i < o.Length; i += 4)
        {
            if (painted) { o[i] = (byte)Math.Min(255, o[i] * Paint!.Value.r / 128); o[i + 1] = (byte)Math.Min(255, o[i + 1] * Paint.Value.g / 128); o[i + 2] = (byte)Math.Min(255, o[i + 2] * Paint.Value.b / 128); }
            if (opaque) o[i + 3] = 255;
        }
        return (new Preview.TexImg(o, t.W, t.H), painted ? "_paint" : "_opaque");
    }

    /// 1x1 body colour for a paint-layer-0 material whose texture is not in the file.
    public Preview.TexImg? FlatImage(int mi)
    {
        if (Paint == null || MaterialInfo(mi).paint != 0) return null;
        return new Preview.TexImg(new[] { Paint.Value.r, Paint.Value.g, Paint.Value.b, (byte)255 }, 1, 1);
    }

    readonly Dictionary<string, string> _written = new();
    /// PNG for a material (variant per suffix), written once next to the OBJ. Null when not in the file.
    public string? MaterialPng(int mi, string dir, string prefix)
    {
        var r = MaterialImage(mi); if (r == null) return null;
        string name = $"{prefix}t{MaterialInfo(mi).tex:D2}{r.Value.suffix}.png";
        if (!_written.ContainsKey(name)) { Directory.CreateDirectory(dir); Preview.WritePng(Path.Combine(dir, name), r.Value.img.Rgba, r.Value.img.W, r.Value.img.H, 4); _written[name] = name; }
        return name;
    }

    /// Decoded textures in memory (index -> RGBA), for previews.
    public Dictionary<int, Preview.TexImg> TextureImages()
    {
        var r = new Dictionary<int, Preview.TexImg>();
        if (GeomEnd + 4 > B.Length || Encoding.ASCII.GetString(B, GeomEnd, 4) != "GS02") return r;
        var g = new Gs02(B, GeomEnd); var mem = g.LoadMemory();
        foreach (var t in g.Texs)
        {
            var px = g.Decode(t, mem, TexBase, ClutBase);
            if (px != null) { r[t.Index] = new Preview.TexImg(px, t.W, t.H); continue; }
            var c = g.PaletteColour(t, mem, ClutBase); // runtime buffer with its own palette (paint) -> flat colour
            if (c != null) r[t.Index] = new Preview.TexImg(new[] { (byte)(c.Value.r * 255), (byte)(c.Value.g * 255), (byte)(c.Value.b * 255), (byte)255 }, 1, 1);
        }
        return r;
    }

    Dictionary<int, string>? _tex;
    // source is RIGHT-handed (rear plate "ODYSSEY Absolute" reads correctly only unmirrored, 2026-11-22); ENTH_MIRROR=1 = old X-negated export
    static readonly bool NoMirror = Environment.GetEnvironmentVariable("ENTH_MIRROR") != "1";
    public int TexBase = -1, ClutBase = 0; // -1 = from the GS02 header (u16 +6)
    /// Decode the GS02 block (palettes at block 0, textures at TBP + header u16 +6) to RGBA PNG files; returns texture index -> file name.
    public Dictionary<int, string> WriteTextures(string dir, string prefix = "")
    {
        if (_tex != null) return _tex;
        _tex = new();
        if (GeomEnd + 4 > B.Length || Encoding.ASCII.GetString(B, GeomEnd, 4) != "GS02") return _tex;
        var g = new Gs02(B, GeomEnd); var mem = g.LoadMemory();
        Directory.CreateDirectory(dir);
        foreach (var t in g.Texs)
        {
            string name = $"{prefix}t{t.Index:D2}.png", path = Path.Combine(dir, name);
            // always rewrite: an old PNG from a previous decoder must not survive
            {
                var px = g.Decode(t, mem, TexBase, ClutBase);
                if (px == null) continue;
                Preview.WritePng(path, px, t.W, t.H, 4);
            }
            _tex[t.Index] = name;
        }
        return _tex;
    }

    /// Car slot names (16 per LOD); unknown slots keep their number.
    public static string SlotName(int slot)
    {
        // unmirrored (right-handed, front +Z): +X is the car's LEFT -> odd wheel/caliper slots (placed at +X) are the left ones
        string[] n = NoMirror
            ? new[] { "body", "wheel_FL", "wheel_FR", "wheel_RL", "wheel_RR", "caliper_FL", "caliper_FR", "caliper_RL", "caliper_RR", "light_9", "light_10", "slot11", "slot12", "slot13", "cockpit", "shadow" }
            : new[] { "body", "wheel_FR", "wheel_FL", "wheel_RR", "wheel_RL", "caliper_FR", "caliper_FL", "caliper_RR", "caliper_RL",
            "light_L", "light_R", "slot11", "slot12", "slot13", "cockpit", "shadow" };
        return $"lod{slot / 16}_{n[slot % 16]}";
    }

    /// Per batch: material, texture, local bbox, node matrix diagonal, |normal| average, and how many strip
    /// triangles have a face normal that agrees (+) / disagrees (-) with their vertex normals.
    public static string BatchReport(string pcPath, int a0, int a1)
    {
        var m = new PcModel(File.ReadAllBytes(pcPath));
        var starts = m.Nodes.Select(n => n.DataOff).OrderBy(x => x).ToList();
        var sb = new StringBuilder();
        foreach (var nd in m.Nodes.Where(n => n.Index >= a0 && n.Index <= a1))
        {
            int end = starts.FirstOrDefault(s => s > nd.DataOff, m.GeomEnd);
            var meshes = m.Decode(nd, end, out _);
            sb.AppendLine($"node {nd.Index} diag ({nd.M1.M11:F2},{nd.M1.M22:F2},{nd.M1.M33:F2}) off ({nd.M1.M12:F2},{nd.M1.M13:F2},{nd.M1.M21:F2},{nd.M1.M23:F2},{nd.M1.M31:F2},{nd.M1.M32:F2}) T ({nd.M1.M41:F3},{nd.M1.M42:F3},{nd.M1.M43:F3})");
            for (int i = 0; i < meshes.Count; i++)
            {
                var me = meshes[i];
                if (me.P.Count == 0) continue;
                var lo = me.P.Aggregate(Vector3.Min); var hi = me.P.Aggregate(Vector3.Max);
                float nl = me.N.Count > 0 ? me.N.Average(n => n.Length()) : 0;
                int agree = 0, dis = 0, degen = 0;
                foreach (var tr in me.Tris)
                {
                    if (tr.Any(x => x.p >= me.P.Count || x.n >= me.N.Count || x.n < 0)) continue;
                    var fn = Vector3.Cross(me.P[tr[1].p] - me.P[tr[0].p], me.P[tr[2].p] - me.P[tr[0].p]);
                    if (fn.LengthSquared() < 1e-14f) { degen++; continue; }
                    var vn = me.N[tr[0].n] + me.N[tr[1].n] + me.N[tr[2].n];
                    if (Vector3.Dot(fn, vn) >= 0) agree++; else dis++;
                }
                var an = me.N.Count > 0 ? me.N.Aggregate((x, y) => x + y) / me.N.Count : Vector3.Zero;
                sb.AppendLine($"  b{i,-3} mat {me.Material,3} tex {m.MaterialTexture(me.Material),3} P {me.P.Count,4} N {me.N.Count,4} avgN ({an.X:F2},{an.Y:F2},{an.Z:F2}) |n| {nl:F3} tris {me.Tris.Count,4} agree {agree,4} dis {dis,4} degen {degen,3}  bbox ({lo.X:F2},{lo.Y:F2},{lo.Z:F2})-({hi.X:F2},{hi.Y:F2},{hi.Z:F2})");
                if (me.P.Count <= 8 && Environment.GetEnvironmentVariable("ENTH_PTS") == "1")
                    foreach (var tr in me.Tris.Take(2)) foreach (var x in tr)
                        sb.AppendLine($"      p ({me.P[x.p].X:F3},{me.P[x.p].Y:F3},{me.P[x.p].Z:F3}) uv ({(x.t < me.T.Count ? me.T[x.t].X : -1):F3},{(x.t < me.T.Count ? me.T[x.t].Y : -1):F3})");
            }
        }
        return sb.ToString();
    }

    /// Material table (0x40 each) as hex, plus the GS02 texture entries (index, size, TBP).
    public string MaterialDump()
    {
        var sb = new StringBuilder();
        int mc = BitConverter.ToUInt16(B, 0x32), p0 = 0x40 + NodeCount * 0x100;
        for (int i = 0; i < mc; i++)
            sb.AppendLine($"mat {i,3}: " + BitConverter.ToString(B, p0 + i * 0x40, 0x20).Replace("-", " "));
        if (GeomEnd + 4 <= B.Length && Encoding.ASCII.GetString(B, GeomEnd, 4) == "GS02")
        {
            var g = new Gs02(B, GeomEnd);
            int k = 0;
            foreach (var t in g.Texs) sb.AppendLine($"tex order {k++,3}: index {t.Index,3} {t.W}x{t.H}");
        }
        return sb.ToString();
    }

    public string NodeTable()
    {
        var sb = new StringBuilder($"{Tag} nodes {Nodes.Count}\n");
        foreach (var n in Nodes)
            sb.AppendLine($"{n.Index,3} data {n.DataOff:X6} w4 {n.W4:X} w8 {n.W8:X} cnt {n.Count,5} parent {n.Parent,4} T1 ({n.M1.M41:F3},{n.M1.M42:F3},{n.M1.M43:F3}) T2 ({n.M2.M41:F3},{n.M2.M42:F3},{n.M2.M43:F3}) bbox ({n.BMin.X:F2},{n.BMin.Y:F2},{n.BMin.Z:F2})-({n.BMax.X:F2},{n.BMax.Y:F2},{n.BMax.Z:F2})");
        return sb.ToString();
    }
}
