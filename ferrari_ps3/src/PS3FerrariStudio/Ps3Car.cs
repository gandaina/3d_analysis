using System.Buffers.Binary;
using System.Numerics;

namespace Ps3FerrariStudio;

internal sealed record Ps3Primitive(string Mesh, int Material, int VertexBuffer, int[] Indices, Vector3 Min, Vector3 Max, Arc3Bank Bank);
internal sealed record Ps3Material(string Name, int[] Textures)
{
    /// <summary>Parameter id → float values (table at +0x38: count, then id/offset/size/0 records; values follow).</summary>
    public Dictionary<int, float[]> Params { get; init; } = [];
}
internal sealed record TextureInfo(string Name, int Width, int Height, string Format, string? Png);

/// <summary>
/// One car of Ferrari: The Race Experience (PS3): the ARC3 banks of the car group (BODY_0 = model). Geometry:
/// vertex buffers (0x10: count, …, stride at +36, data at +44; position f32×3, colour, CMP normal, UV half2),
/// meshes (0x09: bbox, primitive count at +28), primitives (0x07: material, …, index count, bbox corners) each with its
/// index buffer (0x0F: count, type 5 = triangles, min/max vertex, u16 indices), models (0x1D: 4×4 matrix, name).
/// </summary>
internal sealed class Ps3Car
{
    public string Name { get; }
    public List<Arc3Bank> Banks { get; } = [];
    public List<string> Warnings { get; } = [];
    public List<(string Mesh, Matrix4x4 Transform, List<Ps3Primitive> Prims)> Meshes { get; } = [];
    private readonly List<(int Count, int Stride, int Data, Arc3Bank Bank)> vbs = [];

    public Ps3Car(Ps3FerrariArchive archive, string carName)
    {
        Name = carName;
        foreach (var entry in archive.Entries.Where(e => e.IsStored && e.Name.StartsWith(carName + "_", StringComparison.OrdinalIgnoreCase) && e.Name.EndsWith(".ARC", StringComparison.OrdinalIgnoreCase)))
        {
            try { Banks.Add(new Arc3Bank(entry.Name, archive.Read(entry))); }
            catch (Exception ex) { Warnings.Add($"{entry.Name}: {ex.Message}"); }
        }
        var body = Banks.FirstOrDefault(b => b.Name.EndsWith("_BODY_0.ARC", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($"{carName}: BODY_0.ARC non trovato.");
        ReadGeometry(body, Matrix4x4.Identity, "");
        // wheels: the body's attachments Wheel1..4 (0x1C) carry the hub matrices; rims (ALLOY_0, the car's own
        // set, not the "1" upgrade set) and brakes (BRAKES_0) are drawn at each of them
        var wheels = body.Entries.Where(e => e.Type == Arc3Bank.Attachment && e.Name.StartsWith("Wheel", StringComparison.OrdinalIgnoreCase))
            .Select(e => (e.Name, M: Matrix(body.Data, body.Pos(e)))).ToList();
        var parts = Banks.Where(b => b.Name.Equals($"{carName}_ALLOY_0.ARC", StringComparison.OrdinalIgnoreCase) || b.Name.Equals($"{carName}_BRAKES_0.ARC", StringComparison.OrdinalIgnoreCase)).ToList();
        // the rim model is authored in place at one wheel (its model matrix holds that hub position, e.g. Wheel1):
        // take it back to the hub, mirror X for the wheels on the other side, then apply each wheel matrix
        var authored = parts.SelectMany(b => b.Entries.Where(e => e.Type == Arc3Bank.Model).Select(e => Matrix(b.Data, b.Pos(e)).Translation))
            .FirstOrDefault(t => t.LengthSquared() > 0.01f);
        foreach (var (wheel, m) in wheels)
        {
            bool otherSide = authored.X != 0 && Math.Sign(m.Translation.X) != Math.Sign(authored.X);
            var mirror = otherSide ? Matrix4x4.CreateScale(-1, 1, 1) : Matrix4x4.Identity;
            foreach (var part in parts)
            {
                bool rim = part.Name.Contains("_ALLOY_", StringComparison.OrdinalIgnoreCase);
                ReadGeometry(part, (rim ? Matrix4x4.CreateTranslation(-authored) : Matrix4x4.Identity) * mirror * m, wheel + " ");
            }
        }
    }

    private static Matrix4x4 Matrix(byte[] d, int p) => new(F(d, p), F(d, p + 4), F(d, p + 8), F(d, p + 12), F(d, p + 16), F(d, p + 20), F(d, p + 24), F(d, p + 28),
        F(d, p + 32), F(d, p + 36), F(d, p + 40), F(d, p + 44), F(d, p + 48), F(d, p + 52), F(d, p + 56), F(d, p + 60));

    private static uint U(byte[] d, int p) => BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(p));
    private static float F(byte[] d, int p) => BinaryPrimitives.ReadSingleBigEndian(d.AsSpan(p));
    private static Vector3 V(byte[] d, int p) => new(F(d, p), F(d, p + 4), F(d, p + 8));

    private void ReadGeometry(Arc3Bank bank, Matrix4x4 parent, string prefix)
    {
        var d = bank.Data;
        int firstVb = vbs.Count;
        foreach (var e in bank.Entries.Where(e => e.Type == Arc3Bank.VertexBuffer))
        {
            int p = bank.Pos(e), count = (int)U(d, p), stride = d[p + 36];
            if (stride < 12 || 44 + (long)count * stride > e.Size) { Warnings.Add($"VB {e.Index}: stride {stride} non valido"); continue; }
            vbs.Add((count, stride, p + 44, bank));
        }
        var models = bank.Entries.Where(e => e.Type == Arc3Bank.Model).Select(e => (e.Name, m: Matrix(d, bank.Pos(e)))).ToList();
        var prims = bank.Entries.Where(e => e.Type == Arc3Bank.Primitive).ToList();
        var ibs = bank.Entries.Where(e => e.Type == Arc3Bank.IndexBuffer).ToList();
        if (prims.Count != ibs.Count) Warnings.Add($"{prims.Count} primitive ma {ibs.Count} index buffer");
        int next = 0;
        foreach (var me in bank.Entries.Where(e => e.Type == Arc3Bank.Mesh))
        {
            int mp = bank.Pos(me), n = (int)U(d, mp + 28);
            // the model whose name ends the mesh name (LOD0_UPG0_body → body, LOD0_Interior → Interior)
            var model = models.Where(m => me.Name.EndsWith(m.Name, StringComparison.OrdinalIgnoreCase)).OrderByDescending(m => m.Name.Length).FirstOrDefault();
            var list = new List<Ps3Primitive>();
            for (int k = 0; k < n && next < prims.Count && next < ibs.Count; k++, next++)
            {
                int pp = bank.Pos(prims[next]), ip = bank.Pos(ibs[next]);
                int material = (int)U(d, pp), indexCount = (int)U(d, ip), kind = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(ip + 4));
                int vmin = (int)U(d, ip + 8), vmax = (int)U(d, ip + 12);
                if (kind != 5) { Warnings.Add($"{me.Name} primitiva {k}: tipo {kind} non gestito"); continue; }
                var idx = new int[indexCount];
                for (int i = 0; i < indexCount; i++) idx[i] = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(ip + 20 + i * 2));
                var corners = Enumerable.Range(0, 8).Select(c => V(d, pp + 32 + c * 12)).ToArray();
                var bmin = corners.Aggregate(Vector3.Min); var bmax = corners.Aggregate(Vector3.Max);
                int vb = PickVertexBuffer(firstVb, vmin, vmax, bmin, bmax);
                if (vb < 0) { Warnings.Add($"{me.Name} primitiva {k}: nessun vertex buffer coerente con la bbox"); continue; }
                list.Add(new Ps3Primitive(me.Name, material, vb, idx, bmin, bmax, bank));
            }
            Meshes.Add((prefix + me.Name, (model.Name != null ? model.m : Matrix4x4.Identity) * parent, list));
        }
    }

    /// <summary>The vertex buffer (of this bank) whose vertices min..max all lie inside the primitive's stored bounding box.</summary>
    private int PickVertexBuffer(int firstVb, int vmin, int vmax, Vector3 bmin, Vector3 bmax)
    {
        var slack = (bmax - bmin) * 0.001f + new Vector3(1e-4f);
        for (int v = firstVb; v < vbs.Count; v++)
        {
            var (count, stride, data, bank) = vbs[v];
            if (vmax >= count || vmin > vmax) continue;
            bool inside = true;
            for (int i = vmin; i <= vmax && inside; i += Math.Max(1, (vmax - vmin) / 64))
            {
                var p = V(bank.Data, data + i * stride);
                inside = p.X >= bmin.X - slack.X && p.Y >= bmin.Y - slack.Y && p.Z >= bmin.Z - slack.Z && p.X <= bmax.X + slack.X && p.Y <= bmax.Y + slack.Y && p.Z <= bmax.Z + slack.Z;
            }
            if (inside) return v;
        }
        return -1;
    }

    public CarGeometry Build()
    {
        var result = new List<CarMesh>();
        foreach (var (meshName, transform, prims) in Meshes)
        {
            var normalMatrix = transform; normalMatrix.Translation = Vector3.Zero;
            foreach (var prim in prims)
            {
                var (count, stride, data, bank) = vbs[prim.VertexBuffer];
                var d = bank.Data;
                var map = new Dictionary<int, int>();
                var idx = new int[prim.Indices.Length / 3 * 3];
                bool flip = transform.GetDeterminant() < 0;   // mirrored wheels: keep the winding outward
                for (int i = 0; i < idx.Length; i++)
                {
                    int s = prim.Indices[flip ? i - i % 3 + 2 - i % 3 : i];
                    if (!map.TryGetValue(s, out int t)) map[s] = t = map.Count; idx[i] = t;
                }
                var order = map.OrderBy(kv => kv.Value).Select(kv => kv.Key).ToArray();
                var pos = new Vector3[order.Length]; var nrm = new Vector3[order.Length]; var uv = stride >= 24 ? new Vector2[order.Length] : null;
                for (int i = 0; i < order.Length; i++)
                {
                    int vp = data + order[i] * stride;
                    pos[i] = Vector3.Transform(V(d, vp), transform);
                    uint packed = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(vp + 16));
                    var n = new Vector3(Signed(packed, 11), Signed(packed >> 11, 11), Signed(packed >> 22, 10));
                    nrm[i] = n.LengthSquared() > 1e-8f ? Vector3.Normalize(Vector3.TransformNormal(n, normalMatrix)) : Vector3.UnitY;
                    if (uv != null) uv[i] = new((float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(vp + 20))), (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(vp + 22))));
                }
                var mat = Surface(prim, meshName);
                if (mat.Texture == null)
                {
                    // untextured materials (tyres, plain plastics): the vertex colour (+12, R G B A bytes) is the real colour
                    var sum = Vector4.Zero;
                    foreach (int v in order) { int vp = data + v * stride + 12; sum += new Vector4(d[vp], d[vp + 1], d[vp + 2], d[vp + 3]) / 255f; }
                    var avg = sum / Math.Max(1, order.Length);
                    // "Tyre" has no texture and white vertex colours in the car banks (the tread comes from the game's
                    // global data): preview-only rubber colour, stated in the README
                    if (tyreMaterials.Contains(mat.Name)) avg = new Vector4(0.06f, 0.06f, 0.065f, 1);
                    mat = mat with { Color = new Vector4(avg.X, avg.Y, avg.Z, mat.Color.W) };
                }
                result.Add(new CarMesh($"{meshName} :: {mat.Name}", prim.Material, pos, uv, idx, nrm, mat));
            }
        }
        return new CarGeometry(result, 0);
    }

    // ---------- materials and textures ----------

    public List<TextureInfo> Textures { get; } = [];
    private readonly HashSet<string> tyreMaterials = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(Arc3Bank, int), CarTexture?> textureCache = [];
    private string CacheDir => Path.Combine(AppContext.BaseDirectory, "cache", Name);

    /// <summary>
    /// Material (0x02): parameter table, values, then the texture list "count, 0, indices…" closed by FFFFFFFF.
    /// The indices count the bank's texture entries (0x01 embedded, 0x34 referenced = in the car's _TEXTURES.ARC).
    /// </summary>
    public static Ps3Material ReadMaterial(Arc3Bank bank, Arc3Entry e)
    {
        var d = bank.Data; int p = bank.Pos(e), words = e.Size / 4;
        // parameter table: word 13 = (count << 16 | ...), records of 4 words from word 14, values after the records
        var prms = new Dictionary<int, float[]>();
        int n = (int)(U(d, p + 13 * 4) >> 16), recs = p + 14 * 4, values = recs + n * 16;
        if (n is > 0 and < 64 && values <= p + e.Size)
            for (int i = 0; i < n; i++)
            {
                int id = (int)U(d, recs + i * 16), off = (int)U(d, recs + i * 16 + 4), size = (int)U(d, recs + i * 16 + 8);
                if (size is > 0 and <= 64 && values + off + size <= p + e.Size)
                    prms[id] = Enumerable.Range(0, size / 4).Select(j => F(d, values + off + j * 4)).ToArray();
            }
        for (int k = words - 1; k > 2; k--)
        {
            if (U(d, p + k * 4) != 0xFFFFFFFF) continue;
            for (int c = 1; c <= 8 && k - c - 2 >= 0; c++)
                if (U(d, p + (k - c - 2) * 4) == c && U(d, p + (k - c - 1) * 4) == 0)
                    return new Ps3Material(e.Name, Enumerable.Range(0, c).Select(i => (int)U(d, p + (k - c + i) * 4)).ToArray()) { Params = prms };
        }
        return new Ps3Material(e.Name, []) { Params = prms };
    }

    private CarMaterial Surface(Ps3Primitive prim, string meshName)
    {
        var bank = prim.Bank;
        var mats = bank.Entries.Where(e => e.Type == Arc3Bank.Material).ToList();
        var m = prim.Material >= 0 && prim.Material < mats.Count ? ReadMaterial(bank, mats[prim.Material]) : new Ps3Material($"mat{prim.Material}", []);
        var tex = m.Textures.Length > 0 ? Texture(bank, m.Textures[0]) : null;
        // in the wheel banks (_ALLOY_) the rims are textured and the untextured materials are the tyres
        // ("Tyre" on the 550, "type" on the F40, "Tyre"/"SideNorm" on the 458, with different shaders)
        if (m.Textures.Length == 0 && bank.Name.Contains("_ALLOY_", StringComparison.OrdinalIgnoreCase)) tyreMaterials.Add(m.Name);
        string low = m.Name.ToLowerInvariant();
        bool glass = low.Contains("glass") || low.Contains("window") || meshName.Contains("Glass", StringComparison.OrdinalIgnoreCase);
        bool chrome = low.Contains("chrome") || low.Contains("alloy");
        bool paint = low.StartsWith("body");
        var color = tex != null ? Vector4.One : new Vector4(0.6f, 0.6f, 0.62f, 1);
        if (glass) color.W = tex != null && tex.HasAlpha ? 0.999f : 0.35f;
        return new CarMaterial(m.Name, color, paint ? 0.5f : chrome ? 0.9f : 0.05f, paint ? 0.25f : chrome ? 0.15f : glass ? 0.05f : 0.55f, tex,
            !glass && tex != null && tex.HasAlpha && low.Contains("alpha"));
    }

    /// <summary>Texture number <paramref name="index"/> of a bank (0x01 or 0x34 entries in order), decoded to a cached PNG.</summary>
    private CarTexture? Texture(Arc3Bank bank, int index)
    {
        if (textureCache.TryGetValue((bank, index), out var cached)) return cached;
        var list = bank.Entries.Where(e => e.Type is Arc3Bank.Texture or Arc3Bank.ReferencedTexture).ToList();
        CarTexture? result = null;
        if (index >= 0 && index < list.Count)
        {
            var e = list[index];
            var (b, entry) = (bank, e);
            if (e.Type == Arc3Bank.ReferencedTexture)   // look it up by name in the other banks (the _TEXTURES.ARC set)
                (b, entry) = Banks.Select(x => (x, x.Entries.FirstOrDefault(t => t.Type == Arc3Bank.Texture && t.Name.Equals(e.Name, StringComparison.OrdinalIgnoreCase))))
                    .FirstOrDefault(t => t.Item2 != null);
            if (entry != null) result = Decode(b, entry);
        }
        return textureCache[(bank, index)] = result;
    }

    private CarTexture? Decode(Arc3Bank bank, Arc3Entry e)
    {
        Directory.CreateDirectory(CacheDir);
        string png = Path.Combine(CacheDir, Path.GetFileNameWithoutExtension(e.Name) + ".png");
        var d = bank.Data; int p = bank.Pos(e);
        int format = d[p], width = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p + 8)), height = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p + 10));
        // GCM formats: 0x86 DXT1, 0x87 DXT2/3, 0x88 DXT4/5 (never swizzled); 0xA5 = linear A8R8G8B8 (0x20 = linear flag)
        DxtFormat dxt = (format & ~0x60) switch { 0x86 => DxtFormat.Dxt1, 0x87 => DxtFormat.Dxt3, 0x88 => DxtFormat.Dxt5, 0x85 when (format & 0x20) != 0 => DxtFormat.A8R8G8B8, _ => DxtFormat.Unknown };
        string label = dxt == DxtFormat.Unknown ? $"0x{format:X2}" : dxt.ToString();
        if (dxt == DxtFormat.Unknown || width == 0 || height == 0) { Textures.Add(new TextureInfo(e.Name, width, height, label, null)); Warnings.Add($"{e.Name}: formato texture {label} non gestito"); return null; }
        if (!File.Exists(png))
        {
            int bw = Math.Max(1, (width + 3) / 4), bh = Math.Max(1, (height + 3) / 4);
            int bytes = dxt == DxtFormat.A8R8G8B8 ? width * height * 4 : bw * bh * Dxt.BytesPerBlock(dxt);
            if (32 + bytes > e.Size) { Warnings.Add($"{e.Name}: dati texture troncati"); return null; }
            var raw = d.AsSpan(p + 32, bytes).ToArray();
            if (dxt == DxtFormat.A8R8G8B8) for (int i = 0; i < raw.Length; i += 4) { (raw[i], raw[i + 1], raw[i + 2], raw[i + 3]) = (raw[i + 3], raw[i + 2], raw[i + 1], raw[i]); }   // ARGB (BE) → BGRA
            byte[] bgra = Dxt.Decode(dxt, raw, width, height);
            using var bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var bits = bmp.LockBits(new Rectangle(0, 0, width, height), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < height; y++) System.Runtime.InteropServices.Marshal.Copy(bgra, y * width * 4, bits.Scan0 + y * bits.Stride, width * 4); }
            finally { bmp.UnlockBits(bits); }
            bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        }
        Textures.Add(new TextureInfo(e.Name, width, height, label, png));
        return new CarTexture(png);
    }

    private static float Signed(uint bits, int width)
    {
        int mask = (1 << width) - 1, sign = 1 << (width - 1), value = (int)(bits & (uint)mask);
        return Math.Max(-1, (value >= sign ? value - (1 << width) : value) / (float)(sign - 1));
    }
}
