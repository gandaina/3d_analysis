// Materials, texture slots and per-run node records of a car .pak_hrd scene header.
static class Mat
{
    // 42-byte material record at 0x6A + i * 42 (count u32 at 0x66, same as the u32 at 0x1C):
    // u16 0x96 | u16 A | u32 B | u32 C | u32 flags | u16 0 | u32 col1 col2 col3 col4 | u32 D | u32 type.
    // A, B, C are texture slots (0 = none). B is always a DXN slot (normal map); A and C are colour maps.
    public record Material(int Index, int A, int B, int C, uint Flags, uint Col1, uint Col2, uint Col3, uint Col4, uint D, uint Type);

    public static List<Material> Read(byte[] f)
    {
        var res = new List<Material>();
        int n = (int)P.BE32(f, 0x66);
        if (n != P.BE32(f, 0x1C)) throw new Exception($"material count mismatch {n} / {P.BE32(f, 0x1C)}");
        for (int i = 0; i < n; i++)
        {
            int o = 0x6A + i * 42;
            if (P.BE16(f, o) != 0x96) throw new Exception($"material {i} @{o:X}: no 0x96 tag");
            res.Add(new Material(i, P.BE16(f, o + 2), (int)P.BE32(f, o + 4), (int)P.BE32(f, o + 8), P.BE32(f, o + 12),
                P.BE32(f, o + 18), P.BE32(f, o + 22), P.BE32(f, o + 26), P.BE32(f, o + 30), P.BE32(f, o + 34), P.BE32(f, o + 38)));
        }
        return res;
    }

    // Texture slots: u32 count, then per slot either a 0 byte (empty: texture not in this file)
    // or the 47-byte texture header + u32 length + zlib stream. Returns slot -> texture index (-1 = empty).
    public static int[] Slots(byte[] f, List<P.Stream> streams)
    {
        var tex = streams.Select((s, i) => (s, i)).Where(x => P.ReadTexHeader(f, x.s.Offset) != null).ToList();
        if (tex.Count == 0) return Array.Empty<int>();
        var slots = new List<int>();
        int h0 = tex[0].s.Offset - 4 - 47, z = 0;
        while (f[h0 - 1 - z] == 0) z++;
        int count = (int)P.BE32(f, h0 - z - 4);
        for (int k = 0; k < tex.Count; k++)
        {
            int empties;
            if (k == 0) empties = z;
            else
            {
                var prev = tex[k - 1].s;
                empties = tex[k].s.Offset - 4 - 47 - (prev.Offset + prev.CompLen);
            }
            for (int e = 0; e < empties; e++) slots.Add(-1);
            slots.Add(k);
        }
        while (slots.Count < count) slots.Add(-1);
        if (slots.Count != count) throw new Exception($"texture slots {slots.Count} != count {count}");
        return slots.ToArray();
    }

    // After each draw run: u32 1 | u32 n | n x (u32 0, u32 material, u32 flag, u32 0, u32 0) | u32 node | u16 part type | ...
    public record RunInfo(int Node, int Part, int[] Mats, int[] Flags);

    public static RunInfo Info(byte[] f, List<Geo.Draw> run)
    {
        int s = run[^1].At + run[^1].Size;
        int n = (int)P.BE32(f, s + 4);
        if (P.BE32(f, s) != 1 || n != run.Count) throw new Exception($"run @{run[0].At:X}: material list n {n} != draws {run.Count}");
        var mats = new int[n]; var fl = new int[n];
        for (int i = 0; i < n; i++) { mats[i] = (int)P.BE32(f, s + 12 + i * 20); fl[i] = (int)P.BE32(f, s + 16 + i * 20); }
        int p = s + 8 + n * 20;
        return new RunInfo((int)P.BE32(f, p), P.BE16(f, p + 4), mats, fl);
    }
}
