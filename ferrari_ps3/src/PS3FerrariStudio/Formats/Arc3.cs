using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Ps3FerrariStudio;

internal sealed record Arc3Entry(int Index, uint Hash, int Offset, int NameOffset, int Type, int Size, string Name);

/// <summary>
/// Eutechnyx "ARC3" Arcbank (PS3, big endian). Header "ARC3", entry count (low 16 bits) and per-type counts.
/// Large banks are compressed: at 0x74 the word 3, then little-endian packed size, unpacked size, block count and up
/// to 127 block sizes; the raw-deflate blocks (64 KiB unpacked each) start at the next 0x80 boundary. Small banks are
/// stored from 0x74. The unpacked bank: entry table (16 bytes: hash, offset, name offset, type&lt;&lt;24 | size), then data;
/// offsets count from the end of the table, names come from the 0xFD entry. Entry types as in Technyx (PredatorCZ).
/// </summary>
internal sealed class Arc3Bank
{
    public const int Texture = 0x01, Material = 0x02, Primitive = 0x07, Mesh = 0x09, IndexBuffer = 0x0F, VertexBuffer = 0x10,
        Attachment = 0x1C, Model = 0x1D, ReferencedTexture = 0x34, Names = 0xFD, Group = 0xFF;
    public string Name { get; }
    public byte[] Data { get; }
    public int DataStart { get; }
    public List<Arc3Entry> Entries { get; } = [];

    public Arc3Bank(string name, byte[] file)
    {
        Name = name;
        if (file.Length < 0x78 || Encoding.ASCII.GetString(file, 0, 4) != "ARC3") throw new InvalidDataException($"{name}: firma ARC3 attesa.");
        int count = (int)(BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(4)) & 0xFFFF);
        Data = Unpack(file);
        DataStart = count * 16;
        if (DataStart > Data.Length) throw new InvalidDataException($"{name}: tabella voci oltre i dati.");
        int namesOffset = -1;
        var raw = new List<(uint Hash, int Off, int NameOff, int Type, int Size)>();
        for (int i = 0; i < count; i++)
        {
            var e = Data.AsSpan(i * 16);
            uint tw = BinaryPrimitives.ReadUInt32BigEndian(e[12..]);
            raw.Add((BinaryPrimitives.ReadUInt32BigEndian(e), (int)BinaryPrimitives.ReadUInt32BigEndian(e[4..]), (int)BinaryPrimitives.ReadUInt32BigEndian(e[8..]), (int)(tw >> 24), (int)(tw & 0xFFFFFF)));
            if (tw >> 24 == Names) namesOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(e[4..]);
        }
        for (int i = 0; i < raw.Count; i++)
        {
            var r = raw[i];
            string entryName = "";
            if (namesOffset >= 0 && r.NameOff >= 0 && r.Type != Names)
            {
                int s = DataStart + namesOffset + r.NameOff, end = s < Data.Length ? Array.IndexOf(Data, (byte)0, s) : -1;
                if (end > s) entryName = Encoding.ASCII.GetString(Data, s, end - s);
            }
            if (r.Size > 0 && DataStart + r.Off + r.Size > Data.Length) throw new InvalidDataException($"{name}: voce {i} oltre i dati.");
            Entries.Add(new Arc3Entry(i, r.Hash, r.Off, r.NameOff, r.Type, r.Size, entryName));
        }
    }

    public ReadOnlySpan<byte> Span(Arc3Entry e) => Data.AsSpan(DataStart + e.Offset, e.Size);
    public int Pos(Arc3Entry e) => DataStart + e.Offset;

    private static byte[] Unpack(byte[] f)
    {
        uint marker = BinaryPrimitives.ReadUInt32BigEndian(f.AsSpan(0x74));
        uint packed = BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(0x78)), size = BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(0x7C)), blocks = BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(0x80));
        if (marker != 3 || blocks == 0 || blocks > 100000 || size <= packed || size > 512u << 20) return f[0x80..];   // stored bank
        var sizes = new int[blocks];
        for (int i = 0; i < blocks; i++) sizes[i] = (int)BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(0x84 + i * 4));
        int p = (0x84 + (int)blocks * 4 + 0x7F) & ~0x7F;   // blocks start at the next 0x80 boundary after the size table
        var output = new byte[size];
        int o = 0;
        for (int i = 0; i < blocks; i++)
        {
            int want = (int)Math.Min(0x10000, size - o);
            if (sizes[i] == want) Buffer.BlockCopy(f, p, output, o, want);   // block stored uncompressed
            else
            {
                using var z = new DeflateStream(new MemoryStream(f, p, sizes[i]), CompressionMode.Decompress);
                z.ReadExactly(output, o, want);
            }
            o += want; p += sizes[i];
        }
        return output;
    }
}
