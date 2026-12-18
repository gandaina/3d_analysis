using System.Buffers.Binary;
using System.Text;

namespace FerrariStudio;

internal sealed record BffEntry(int Index, ulong Hash, long Offset, int PackedSize, int Size, byte Type, string Extension)
{
    /// <summary>Name resolved through the UID hash, or "&lt;offset&gt;.&lt;ext&gt;" when no referenced name matches.</summary>
    public string Name { get; set; } = $"{Offset:x8}.{Extension}";
}

/// <summary>
/// Slightly Mad Studios "PAK " archive (.bff) as used by Test Drive: Ferrari Racing Legends on Xbox 360. Read only.
/// Table of contents at 0x130: 42 big-endian bytes per entry (hash, offset, packed size, size, type, crc, extension),
/// RC4 encrypted; every entry is RC4 encrypted with the same key, then stored (type 0), zlib (1) or raw XMem LZX (2).
/// Layout after the QuickBMS script nfsshift.bms by Luigi Auriemma (key set 2 = this game).
/// </summary>
internal sealed class BffArchive
{
    // RC4 keys of key set 2 in nfsshift.bms, de-obfuscated (xor ac c7 91, byte pairs swapped). Each archive uses one
    // of them: the right one is the key whose table of contents decrypts to valid entries.
    private static readonly byte[][] Keys = new[]
    {
        "682B283321684A6D76747E285039477E344536675E2C", "4E2162397A63616B45565565707755236C376D7D", "56314E536B387A2E6A6F6943687B463F46496A69486A",
        "29624A77706623617C364A4C652A2E414B50683165", "7D6465792A47706C4E553462342B2D7D5A53", "3139647141787A69785D41774F7D476D314D47215E",
        "3D64525E774E422A2C67786A5155536E4E727150425532", "69435E70363D635A6F385E7E78636C72", "3A72376B6B7B57662C69484466563830505238524B3D4A",
        "443559592A3B2337355A7A504353785A", "74667D433D7536365E576E674F67682D6D587B654F2D57", "7E56217776752835704D586931666121",
        "79356621324B374F397444353F3B5B2D3358", "647E3858682460495A45292B614741327B", "412D34606C6E3B6F3A28574966296C7B6C616A296D",
        "3D713F51632E697766372349236940642C3D", "552B21556B5557214A713131516C3452433160", "51382C56326549326841716A627D4261663F3B",
        "6C4D443D515E4B6C5B542B4144512B3048623B5946",
    }.Select(Convert.FromHexString).ToArray();
    private readonly byte[] Key = [];   // the key that opened this archive
    public string Path { get; }
    public IReadOnlyList<BffEntry> Entries { get; }

    public BffArchive(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        using var stream = File.OpenRead(Path);
        var head = new byte[0x130];
        stream.ReadExactly(head);
        if (Encoding.ASCII.GetString(head, 0, 4) != "PAK ") throw new InvalidDataException("Non è un archivio BFF (firma PAK attesa).");
        int count = (int)BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(8));
        int tocSize = (int)BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(0x118));
        if (count <= 0 || count > 100000 || tocSize != count * 42) throw new InvalidDataException($"Indice BFF non supportato ({count} voci, {tocSize} byte).");
        var encrypted = new byte[tocSize];
        stream.ReadExactly(encrypted);
        List<BffEntry>? found = null;
        foreach (var key in Keys)
        {
            var toc = (byte[])encrypted.Clone();
            Rc4(toc, key);
            var entries = TryEntries(toc, count, tocSize, stream.Length);
            if (entries != null) { found = entries; Key = key; break; }
        }
        Entries = found ?? throw new InvalidDataException("Nessuna chiave nota apre l'indice di questo BFF.");
    }

    private static List<BffEntry>? TryEntries(byte[] toc, int count, int tocSize, long length)
    {
        var entries = new List<BffEntry>(count);
        for (int i = 0; i < count; i++)
        {
            var e = toc.AsSpan(i * 42);
            long offset = (long)BinaryPrimitives.ReadUInt64BigEndian(e[8..]);
            int packed = (int)BinaryPrimitives.ReadUInt32BigEndian(e[16..]);
            int size = (int)BinaryPrimitives.ReadUInt32BigEndian(e[20..]);
            byte type = e[32];
            // the extension is stored little-endian inside a big-endian word
            string ext = new string(Encoding.ASCII.GetString(e.Slice(38, 4)).Reverse().ToArray()).TrimEnd('\0');
            if (offset < 0x130 + tocSize || offset + packed > length || type > 3 || size < 0 || packed < 0) return null;
            entries.Add(new BffEntry(i, BinaryPrimitives.ReadUInt64BigEndian(e), offset, packed, size, type, ext));
        }
        return entries;
    }

    public byte[] Extract(BffEntry entry)
    {
        var packed = new byte[entry.PackedSize];
        using (var stream = File.OpenRead(Path)) { stream.Position = entry.Offset; stream.ReadExactly(packed); }
        Rc4(packed, Key);
        switch (entry.Type)
        {
            case 0: return packed;
            case 1:
                using (var z = new System.IO.Compression.ZLibStream(new MemoryStream(packed), System.IO.Compression.CompressionMode.Decompress))
                {
                    var output = new byte[entry.Size];
                    z.ReadExactly(output);
                    return output;
                }
            case 2: return XMem.Decompress(packed, entry.Size);
            default: throw new NotSupportedException($"Compressione {entry.Type} (oodle) non supportata.");
        }
    }

    private static void Rc4(byte[] data, byte[] Key)
    {
        var s = new byte[256];
        for (int i = 0; i < 256; i++) s[i] = (byte)i;
        for (int i = 0, j = 0; i < 256; i++) { j = (j + s[i] + Key[i % Key.Length]) & 255; (s[i], s[j]) = (s[j], s[i]); }
        for (int k = 0, a = 0, j = 0; k < data.Length; k++)
        {
            a = (a + 1) & 255; j = (j + s[a]) & 255; (s[a], s[j]) = (s[j], s[a]);
            data[k] ^= s[(s[a] + s[j]) & 255];
        }
    }
}

/// <summary>XMem LZX, default codec parameters (window 128 KB).</summary>
internal static class XMem
{
    public static byte[] Decompress(byte[] source, int size) => Xbox360.XMemLzx.Decompress(source, size);
}
