using System.Buffers.Binary;
using System.Text;

namespace BlurViewer;

/// <summary>
/// BLUR .model material data: the shader parameter blocks (after the first "InstanceReset") and the value pool
/// (after the mesh table). Mesh bindings point at pool entries; texture values are slot numbers (texture references,
/// numbered by first use; two slots can point at the same texture). See docs/TEXTURE_BINDINGS.md.
/// </summary>
internal static class MaterialPool
{
    /// <summary>veh_Paint_a_b_c.fx → Paint (shader family without option letters).</summary>
    internal static string Shader(string fx) { string s = fx.Replace(".fx", ""); if (s.StartsWith("veh_", StringComparison.OrdinalIgnoreCase)) s = s[4..]; int u = s.IndexOf('_'); return u > 0 ? s[..u] : s; }

    /// <summary>Part name → coarse class (tyre, disc, plate, glass, light, interior, body...).</summary>
    internal static string PartClass(string part)
    {
        string p = part.ToLowerInvariant();
        if (p.Contains("tyre") || p.Contains("tire")) return "tyre";
        if (p.Contains("brakedisc")) return "disc";
        if (p.Contains("caliper")) return "caliper";
        if (p.Contains("licenseplate") || p.Contains("license")) return "plate";
        if (p.Contains("window") || p.Contains("cover")) return "glass";
        if (p.Contains("light")) return "light";
        if (p.Contains("interior") || p.Contains("steering") || p.Contains("gear") || p.Contains("handbrake") || p.Contains("seat") || p.Contains("dash")) return "interior";
        if (p.Contains("rim") || p.Contains("alloy") || p.Contains("wheel")) return "wheel";
        return "body";
    }

    internal sealed class Reader(byte[] d)
    {
        public int P;
        public uint U() { uint v = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(P, 4)); P += 4; return v; }
        public int I() => checked((int)U());
        public ushort H() { ushort v = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(P, 2)); P += 2; return v; }
        public float F() { float v = BinaryPrimitives.ReadSingleBigEndian(d.AsSpan(P, 4)); P += 4; return v; }
        public void Ar() { if (d[P] != 'A' || d[P + 1] != 'R') throw new InvalidDataException($"AR atteso a 0x{P:X}"); P += 4; }
        public string S() { int n = I(); string s = Encoding.ASCII.GetString(d, P, n); P += n; return s; }
    }

    internal sealed record Param(string Name, int Type, int Count);
    internal sealed record Block(string Name, List<Param> Params, int ValueSize, int[] Offsets, int Fx);

    /// <summary>Material blocks after the first "InstanceReset": AR AR count, then per block
    /// AR name, AR nParams, nParams × (AR name, type, count), valueSize, align, AR n, n × u16 offset, fxIndex, u32.</summary>
    internal static List<Block> ReadBlocks(Reader r, byte[] d)
    {
        int ir = d.AsSpan().IndexOf("InstanceReset"u8);
        r.P = ir - 16; // AR count AR len
        r.Ar(); int count = r.I();
        var list = new List<Block>();
        for (int b = 0; b < count; b++)
        {
            r.Ar(); string name = r.S();
            r.Ar(); int np = r.I();
            var ps = new List<Param>();
            for (int i = 0; i < np; i++) { r.Ar(); string pn = r.S(); int t = r.I(); int c = r.I(); ps.Add(new(pn, t, c)); }
            int size = r.I(); r.I();
            r.Ar(); int n = r.I();
            var offs = new int[n]; for (int i = 0; i < n; i++) offs[i] = r.H();
            int fx = unchecked((int)r.U()); r.U();
            list.Add(new(name, ps, size, offs, fx));
        }
        return list;
    }

    internal sealed record PoolEntry(int Key, int Start, List<(string Param, int Slot)> Textures, string Text);

    /// <summary>Value pool (follows the mesh table): u32 count, u32 size, then count entries: u32 key = block index
    /// (directly, not key-1), then the values in the block's parameter order (7 texture = u32 slot, 6 = float x count,
    /// 9 node = AR idx 1). Found as the place where exactly `count` entries parse.</summary>
    internal static List<PoolEntry> ReadPool(byte[] d, List<Block> blocks)
    {
        var best = new List<PoolEntry>(); int bestAt = -1, bestCount = 0;
        List<PoolEntry>? full = null;
        for (int s = 0; s + 16 < d.Length; s++)
        {
            int count = (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(s, 4));
            if (count is < 4 or > 4000 || BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(s + 8, 4)) != 0) continue; // first key is 0 (InstanceReset)
            var run = TryPool(d, blocks, s + 8, count);
            // complete parses can also happen by chance on short counts: keep the longest complete one
            if (run.Count == count) { if (full == null || count > full.Count) full = run; continue; }
            if (run.Count > best.Count) { best = run; bestAt = s; bestCount = count; }
        }
        if (full != null && full.Count >= blocks.Count / 2) return full;
        if (Environment.GetEnvironmentVariable("BLUR_POOL_DIAG") == "1" && bestAt >= 0)
        {
            int stop = best.Count > 0 ? best[^1].Start : bestAt;
            Console.WriteLine($"POOL DIAG: header @0x{bestAt:X} count {bestCount}, parsed {best.Count}, last entry @0x{stop:X} key {(best.Count > 0 ? best[^1].Key : -1)}");
        }
        return [];
    }

    private static List<PoolEntry> TryPool(byte[] d, List<Block> blocks, int s, int count)
    {
        var res = new List<PoolEntry>();
        var r = new Reader(d) { P = s };
        try
        {
            while (res.Count < count)
            {
                int start = r.P, key = r.I();
                if (key < 0 || key >= blocks.Count) break;
                var sb = new StringBuilder(); var tex = new List<(string, int)>();
                foreach (var p in blocks[key].Params)
                {
                    if (p.Type == 7) { int t = r.I(); if (t > 4096) return res; tex.Add((p.Name, t)); sb.Append($"{p.Name}=T{t} "); }
                    else if (p.Type == 6) { var f = Enumerable.Range(0, p.Count).Select(_ => r.F()).ToArray(); if (f.Any(x => !float.IsFinite(x) || Math.Abs(x) > 1e6)) return res; sb.Append($"{p.Name}=({string.Join(",", f.Select(x => x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)))}) "); }
                    else if (p.Type == 9) { r.Ar(); int idx = r.I(); int one = r.I(); if (one != 1) return res; sb.Append($"{p.Name}=N{idx} "); }
                    else return res;
                }
                res.Add(new(key, start, tex, sb.ToString()));
            }
        }
        catch (Exception) { }
        return res;
    }

    /// <summary>Length-prefixed printable names directly followed by "AR 00 01" = texture records (header and car).</summary>
    internal static List<(int Offset, string Name)> TextureRecords(byte[] d)
    {
        var list = new List<(int, string)>();
        for (int p = 0; p + 12 < d.Length; p++)
        {
            int len = (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(p, 4));
            if (len is < 2 or > 64 || p + 4 + len + 4 > d.Length) continue;
            int e = p + 4 + len;
            if (d[e] != 'A' || d[e + 1] != 'R' || d[e + 2] != 0 || d[e + 3] != 1) continue;
            var v = d.AsSpan(p + 4, len);
            bool ok = true; foreach (byte b in v) if (b < 32 || b > 126) { ok = false; break; }
            if (ok) { list.Add((p, Encoding.ASCII.GetString(v))); p = e; }
        }
        return list;
    }

}
