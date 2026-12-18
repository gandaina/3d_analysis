namespace Tdu2;

/// <summary>One file of a bigfileN.big, as listed in bigfileN.map (Xbox 360, big endian).</summary>
internal sealed record BigEntry(int Index, ulong Hash, uint Size, uint Packed, uint Offset);

/// <summary>
/// Xbox 360 TDU2 bigfile index. The .map is XMBF: Directory { Version, Hashcodes[UINT64], Files[File] },
/// File = { UncompressedSize, CompressedSize, BigfileOffset } (3 x UINT32). Offsets in the data section are
/// relative to the data start. Hashcodes[i] pairs with Files[i].
/// </summary>
internal static class Bigfile
{
    public static List<BigEntry> ReadMap(string mapPath)
    {
        var x = Xmbf.Load(mapPath);
        var d = x.Data;
        int b = (int)x.DataStart;
        uint hashCount = Xmbf.U32(d, b + 4), hashOff = Xmbf.U32(d, b + 8);
        uint fileCount = Xmbf.U32(d, b + 12), fileOff = Xmbf.U32(d, b + 16);
        if (hashCount != fileCount) throw new InvalidDataException($"hash {hashCount} != files {fileCount}");
        var list = new List<BigEntry>((int)fileCount);
        for (int i = 0; i < fileCount; i++)
        {
            int h = b + (int)hashOff + i * 8, f = b + (int)fileOff + i * 12;
            list.Add(new BigEntry(i, Xmbf.U64(d, h), Xmbf.U32(d, f), Xmbf.U32(d, f + 4), Xmbf.U32(d, f + 8)));
        }
        return list;
    }

    public static byte[] ReadRaw(FileStream big, BigEntry e)
    {
        var buf = new byte[e.Packed];
        big.Position = e.Offset;
        big.ReadExactly(buf);
        return buf;
    }

    /// <summary>Raw bytes -> file bytes. Packed == Size means stored.</summary>
    public static byte[] Read(FileStream big, BigEntry e)
    {
        var raw = ReadRaw(big, e);
        if (e.Packed == e.Size) return raw;
        return XMem.Decompress(raw, (int)e.Size);
    }
}

internal static class XMem
{
    /// <summary>TDU2 Xbox 360 bigfile payloads: XMem LZX frames, window 512 KB.</summary>
    public const int Window = 1 << 19;

    public static byte[] Decompress(byte[] src, int outSize) => Xbox360.XMemLzx.Decompress(src, outSize, Window);
}
