using System.Text;

namespace Tdu2;

internal sealed record BankFile(int Index, string Path, uint Offset, uint Size, ulong Tag, uint TypeMap);

/// <summary>
/// Eden "BANK" container, Xbox 360 = big-endian twin of the PC "KNAB" .bnk.
/// Every section starts with u32 length + u32 crc. Header (file offsets): 0x08 "BANK", 0x14 flags, 0x18 file size,
/// 0x1C packed size, 0x20 block size 1, 0x24 block size 2 (0x1000 on 360), 0x28 file count, 0x2C year,
/// 0x30 sizes, 0x34 type map (0 = none), 0x38 tree, 0x3C order, 0x40 unknown2, 0x44 data.
/// Sizes: count+1 records of 20 bytes { offset, size, u64 tag, u32 } (index 0 = ?). Tree: dir = (-nameLen, childCount, name),
/// a dir starting with '.' gives its file children their extension, file = (len, stem), 0 = end.
/// Order: one index per tree leaf (byte if count &lt;= 256 else u16) = slot in the sizes table.
/// </summary>
internal sealed class Bank
{
    public byte[] Data = [];
    public uint Count, Year, BlockSize1, BlockSize2, SizesAt, TypeAt, TreeAt, OrderAt, Unk2At, DataAt;
    public ushort Flags1, Flags2;
    public readonly List<BankFile> Files = new();
    public readonly List<string> Warnings = new();
    public (uint Off, uint Size, ulong Tag, uint Last)[] Slots = [];

    public static bool IsBank(byte[] d) => d.Length > 0x48 && d[8] == 'B' && d[9] == 'A' && d[10] == 'N' && d[11] == 'K';

    public static Bank Parse(byte[] d)
    {
        if (!IsBank(d)) throw new InvalidDataException("not BANK");
        var b = new Bank { Data = d };
        b.Flags1 = Xmbf.U16(d, 0x14); b.Flags2 = Xmbf.U16(d, 0x16);
        b.BlockSize1 = Xmbf.U32(d, 0x20); b.BlockSize2 = Xmbf.U32(d, 0x24);
        b.Count = Xmbf.U32(d, 0x28); b.Year = Xmbf.U32(d, 0x2C);
        b.SizesAt = Xmbf.U32(d, 0x30); b.TypeAt = Xmbf.U32(d, 0x34); b.TreeAt = Xmbf.U32(d, 0x38);
        b.OrderAt = Xmbf.U32(d, 0x3C); b.Unk2At = Xmbf.U32(d, 0x40); b.DataAt = Xmbf.U32(d, 0x44);

        int n = (int)b.Count;
        b.Slots = new (uint, uint, ulong, uint)[n + 1];
        uint sizesLen = Xmbf.U32(d, (int)b.SizesAt);
        int stride = (int)(sizesLen / (uint)(n + 1));
        if (stride is not (16 or 20))   // 16 = TDU1 (no last word)
            b.Warnings.Add($"sizes stride {stride}");
        for (int i = 0; i <= n; i++)
        {
            int p = (int)b.SizesAt + 8 + i * stride;
            b.Slots[i] = (Xmbf.U32(d, p), Xmbf.U32(d, p + 4), stride >= 16 ? Xmbf.U64(d, p + 8) : 0, stride >= 20 ? Xmbf.U32(d, p + 16) : 0);
        }

        // tree
        var leaves = new List<string>();
        int q = (int)b.TreeAt + 8, treeEnd = (int)b.TreeAt + 8 + (int)Xmbf.U32(d, (int)b.TreeAt);
        var stack = new List<(string Name, int Left)>();
        while (q < treeEnd && leaves.Count < n)
        {
            byte c = d[q++];
            if (c == 0) { if (stack.Count == 0) break; b.Warnings.Add("0 inside dir"); break; }
            if (c >= 0x80)
            {
                int len = 256 - c, kids = d[q++];
                string name = Encoding.ASCII.GetString(d, q, len); q += len;
                stack.Add((name, kids));
                continue;
            }
            string stem = Encoding.ASCII.GetString(d, q, c); q += c;
            string ext = stack.Count > 0 && stack[^1].Name.StartsWith('.') ? stack[^1].Name : "";
            var dirs = stack.Where(s => !s.Name.StartsWith('.')).Select(s => s.Name);
            leaves.Add(string.Join("/", dirs.Append(stem + ext)));
            // consume one child from the innermost dir, pop finished dirs
            for (int k = stack.Count - 1; k >= 0; k--)
            {
                var t = stack[k]; t.Left--; stack[k] = t;
                if (t.Left > 0) break;
                stack.RemoveAt(k);
            }
        }
        if (leaves.Count != n) b.Warnings.Add($"tree leaves {leaves.Count}/{n}");

        // order
        int o = (int)b.OrderAt + 8;
        for (int i = 0; i < leaves.Count; i++)
        {
            int slot = n <= 256 ? d[o + i] : Xmbf.U16(d, o + i * 2);
            uint tm = b.TypeAt != 0 ? Xmbf.U32(d, (int)b.TypeAt + 8 + slot * 4) : 0;
            var s = b.Slots[slot];
            b.Files.Add(new BankFile(slot, leaves[i], s.Off, s.Size, s.Tag, tm));
        }
        return b;
    }

    public byte[] Extract(BankFile f) => Data.AsSpan((int)f.Offset, (int)f.Size).ToArray();
}
