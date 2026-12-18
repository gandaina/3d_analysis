using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Juiced2;

/// <summary>
/// The game's file-name hash (Juiced2_HIN.exe 0x642510). Names are upper-cased first. 32-bit wrapping double sum, then
/// modulo 4,000,000,000. Paths as the game composes them: mesh\X.d9m, mesh\mats\X.pmd, textures\X.ddt, models\X.boh, cardefs\X.txt.
/// </summary>
public static class JfsName
{
    public static uint Hash(string path)
    {
        var c = Encoding.Latin1.GetBytes(path.ToUpperInvariant());
        uint total = 0, suffix = 0;
        unchecked
        {
            for (int i = c.Length - 1; i >= 0; i--)
            {
                suffix += ((uint)c[i] + (uint)i) * (c[i] + 19u);
                if (i < c.Length - 1) total += (c[i] + 7u) * ((uint)c[i] + (uint)i) * suffix;
            }
        }
        return total % 4_000_000_000u;
    }
}

/// <summary>A JFS archive: X.jfshdr (u32 count, then 24-byte entries sorted by name hash) + X.jfs (zlib or stored data).
/// Reads are positional, so one instance can serve several threads.</summary>
public sealed class JfsArchive : IDisposable
{
    public readonly record struct Entry(uint Hash, uint Offset, int Packed, int Size, bool Compressed);

    readonly Microsoft.Win32.SafeHandles.SafeFileHandle file;
    readonly Dictionary<uint, Entry> entries = new();
    public IReadOnlyDictionary<uint, Entry> Entries => entries;
    public string Path { get; }

    public JfsArchive(string pathWithoutExtension)
    {
        Path = pathWithoutExtension + ".jfs";
        var h = File.ReadAllBytes(pathWithoutExtension + ".jfshdr");
        int n = BinaryPrimitives.ReadInt32LittleEndian(h);
        if (n < 0 || 4 + 24L * n > h.Length) throw new InvalidDataException($"{pathWithoutExtension}.jfshdr: {n} entries do not fit");
        for (int i = 0; i < n; i++)
        {
            var e = h.AsSpan(4 + 24 * i, 24);
            uint hash = BinaryPrimitives.ReadUInt32LittleEndian(e);
            entries[hash] = new Entry(hash, BinaryPrimitives.ReadUInt32LittleEndian(e[4..]), BinaryPrimitives.ReadInt32LittleEndian(e[8..]),
                BinaryPrimitives.ReadInt32LittleEndian(e[12..]), BinaryPrimitives.ReadInt32LittleEndian(e[20..]) != 0);
        }
        file = File.OpenHandle(Path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
    }

    public bool Contains(string path) => entries.ContainsKey(JfsName.Hash(path));
    public byte[]? Read(string path) => Read(JfsName.Hash(path));

    public byte[]? Read(uint hash)
    {
        if (!entries.TryGetValue(hash, out var e)) return null;
        var packed = new byte[e.Packed];
        int got = 0;
        while (got < packed.Length)
        {
            int k = RandomAccess.Read(file, packed.AsSpan(got), e.Offset + (long)got);
            if (k <= 0) throw new EndOfStreamException($"{Path}: entry {hash:X8} is cut short");
            got += k;
        }
        if (!e.Compressed) return packed;
        var data = new byte[e.Size];
        using var z = new ZLibStream(new MemoryStream(packed), CompressionMode.Decompress);
        z.ReadExactly(data);
        return data;
    }

    public void Dispose() => file.Dispose();
}
