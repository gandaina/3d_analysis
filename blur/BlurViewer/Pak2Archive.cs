using System.Buffers.Binary;
using System.Text;

namespace BlurViewer;

/// <summary>Directory-table reader for BLUR's PAK2 containers. Payload decompression is handled separately.</summary>
internal sealed class Pak2Archive
{
    private static readonly byte[] NameKey = [0x78, 0x56, 0x58, 0x6F, 0x34, 0x30, 0x6A, 0x33, 0x40, 0x24, 0x25, 0x5C, 0x25, 0x60];
    private readonly string path;

    public IReadOnlyList<Pak2Entry> Entries { get; }
    public uint Alignment { get; }
    public uint Version { get; }

    public Pak2Archive(string path)
    {
        this.path = Path.GetFullPath(path);
        using var stream = File.OpenRead(this.path);
        using var reader = new BinaryReader(stream);
        string magic = Encoding.ASCII.GetString(reader.ReadBytes(4));
        if (magic != "PAK2") throw new InvalidDataException($"Firma non supportata: {magic} (atteso PAK2).");

        Version = ReadU32(reader);
        Alignment = ReadU32(reader);
        if (Alignment == 0 || (Alignment & (Alignment - 1)) != 0 || Alignment > 0x100000)
            throw new InvalidDataException($"Allineamento PAK2 non valido: 0x{Alignment:X}.");

        stream.Position = 0x38;
        uint namesSize = ReadU32(reader);
        if (namesSize == 0)
        {
            stream.Position = Alignment;
            namesSize = ReadU32(reader);
        }
        long namesStart = stream.Position;
        if (namesSize > stream.Length - namesStart) throw new InvalidDataException("Tabella nomi oltre la fine dell'archivio.");
        byte[] names = reader.ReadBytes(checked((int)namesSize));
        for (int i = 0; i < names.Length; i++) names[i] ^= NameKey[(i + 1) % NameKey.Length];

        long tableStart = Align(namesStart + namesSize, Alignment);
        stream.Position = tableStart;
        uint count = ReadU32(reader);
        if (count > 2_000_000 || count > (stream.Length - stream.Position) / 32)
            throw new InvalidDataException($"Numero voci non plausibile: {count}.");
        _ = ReadU32(reader);
        _ = ReadU32(reader);

        var entries = new List<Pak2Entry>(checked((int)count));
        for (int i = 0; i < count; i++)
        {
            uint nameOffset = ReadU32(reader);
            _ = ReadU32(reader);
            uint size = ReadU32(reader);
            _ = ReadU64(reader); // timestamp
            long relativeBlock = unchecked((long)ReadU64(reader));
            uint zero = ReadU32(reader);
            if (zero == 0) stream.Seek(0x18, SeekOrigin.Current);

            string name = ReadName(names, nameOffset);
            long dataOffset = relativeBlock < 0 ? -1 : checked(relativeBlock * Alignment);
            entries.Add(new Pak2Entry(name, size, dataOffset));
        }
        Entries = entries;
    }

    public static bool IsPak2(string path)
    {
        try { using var s = File.OpenRead(path); Span<byte> sig = stackalloc byte[4]; return s.Read(sig) == 4 && sig.SequenceEqual("PAK2"u8); }
        catch { return false; }
    }

    public byte[] Extract(Pak2Entry entry)
    {
        if (entry.DataOffset < 0) throw new InvalidDataException("Questa voce non contiene dati nell'archivio.");
        if (entry.Size > int.MaxValue) throw new InvalidDataException("La voce supera il limite di 2 GB.");
        int targetSize = (int)entry.Size;
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        stream.Position = entry.DataOffset;
        uint wholePackedSize = ReadU32(reader);
        uint chunkSize = ReadU32(reader);
        uint chunkPackedSize;
        long chunkDataOffset;
        if (chunkSize > stream.Length)
        {
            long singleBlockOffset = entry.DataOffset + 4;
            if (wholePackedSize == entry.Size || Align(wholePackedSize, Alignment) == entry.Size)
                return ReadRawEntry(stream, reader, singleBlockOffset, targetSize);
            if (wholePackedSize == 0 || wholePackedSize > int.MaxValue || singleBlockOffset + wholePackedSize > stream.Length)
                throw new InvalidDataException($"Intestazione PAK non valida per {entry.Name}: packed=0x{wholePackedSize:X}, chunk=0x{chunkSize:X}.");
            stream.Position = singleBlockOffset;
            byte[] singleBlock = reader.ReadBytes((int)wholePackedSize);
            if (singleBlock.Length != wholePackedSize || !CabinetLzx.IsFrameSequence(singleBlock, targetSize))
                throw new InvalidDataException($"Blocco singolo PAK non riconosciuto per {entry.Name} @0x{entry.DataOffset:X}.");
            return CabinetLzx.Decompress(singleBlock, targetSize);
        }
        if (chunkSize != entry.Size ||
            (wholePackedSize != entry.Size && Align(wholePackedSize, Alignment) != entry.Size))
        {
            chunkPackedSize = ReadU32(reader);
            chunkDataOffset = stream.Position;
        }
        else
        {
            // The PAK2 table stores a leading size word for raw entries.
            chunkPackedSize = wholePackedSize;
            chunkDataOffset = entry.DataOffset + 4;
        }

        if (chunkPackedSize == entry.Size || Align(chunkPackedSize, Alignment) == entry.Size)
        {
            if (chunkDataOffset + targetSize > stream.Length) throw new InvalidDataException("Dati raw oltre la fine dell'archivio.");
            stream.Position = chunkDataOffset;
            return reader.ReadBytes(targetSize);
        }

        if (chunkSize == 0 || chunkSize > int.MaxValue)
            throw new InvalidDataException($"Dimensione chunk PAK non valida: 0x{chunkSize:X}.");

        var segments = new List<(byte[]? Data, int LzxIndex)>();
        var lzxChunks = new List<(byte[] Packed, int ExpectedSize)>();
        int outputLength = 0;
        while (outputLength < targetSize)
        {
            int expectedChunkSize = Math.Min((int)chunkSize, targetSize - outputLength);
            bool rawChunk = chunkPackedSize == uint.MaxValue;
            if (rawChunk)
            {
                if (chunkDataOffset + expectedChunkSize > stream.Length)
                    throw new InvalidDataException("Blocco raw oltre la fine dell'archivio.");
                stream.Position = chunkDataOffset;
                byte[] raw = reader.ReadBytes(expectedChunkSize);
                if (raw.Length != expectedChunkSize) throw new EndOfStreamException();
                segments.Add((raw, -1));
            }
            else
            {
                if (chunkPackedSize == 0 || chunkPackedSize > int.MaxValue || chunkDataOffset + chunkPackedSize > stream.Length)
                    throw new InvalidDataException($"Dimensione blocco PAK non valida per {entry.Name}: 0x{chunkPackedSize:X} @0x{chunkDataOffset:X}.");
                stream.Position = chunkDataOffset;
                byte[] compressed = reader.ReadBytes((int)chunkPackedSize);
                if (compressed.Length != chunkPackedSize) throw new EndOfStreamException();
                if (CabinetLzx.IsFrameSequence(compressed, expectedChunkSize))
                {
                    int lzxIndex = lzxChunks.Count;
                    lzxChunks.Add((compressed, expectedChunkSize));
                    segments.Add((null, lzxIndex));
                }
                else
                {
                    string prefix = Convert.ToHexString(compressed.AsSpan(0, Math.Min(compressed.Length, 16)));
                    throw new InvalidDataException($"Compressione PAK non riconosciuta per {entry.Name} @0x{chunkDataOffset:X} (packed {chunkPackedSize}, unpacked {expectedChunkSize}, inizio {prefix}).");
                }
            }
            outputLength += expectedChunkSize;
            if (outputLength >= targetSize) break;

            chunkDataOffset = checked(chunkDataOffset + (rawChunk ? (uint)expectedChunkSize : chunkPackedSize));
            stream.Position = chunkDataOffset;
            chunkPackedSize = ReadU32(reader);
            chunkDataOffset = stream.Position;
        }

        byte[][] decodedChunks = CabinetLzx.DecompressChunks(lzxChunks);
        using var output = new MemoryStream(targetSize);
        foreach ((byte[]? data, int lzxIndex) in segments)
        {
            byte[] segmentData = lzxIndex >= 0 ? decodedChunks[lzxIndex] : data!;
            output.Write(segmentData);
        }
        return output.ToArray();
    }

    public (int Files, int Directories, int Failures, long Bytes) ExtractAll(string outputDirectory, Action<int, int, string>? progress = null)
    {
        string root = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(root);
        string rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        long bytes = 0;
        int files = 0;
        int directories = 0;
        var failures = new List<string>();

        for (int i = 0; i < Entries.Count; i++)
        {
            Pak2Entry entry = Entries[i];
            string relative = entry.Name.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            if (relative.Length == 0) continue;
            string destination = Path.GetFullPath(Path.Combine(root, relative));
            if (!destination.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Percorso PAK fuori dalla cartella di estrazione: {entry.Name}");

            if (entry.DataOffset < 0)
            {
                Directory.CreateDirectory(destination);
                directories++;
            }
            else
            {
                string? parent = Path.GetDirectoryName(destination);
                if (parent != null) Directory.CreateDirectory(parent);
                if (File.Exists(destination)) throw new IOException($"File già presente, estrazione interrotta per evitare sovrascritture: {destination}");
                try
                {
                    byte[] content = Extract(entry);
                    File.WriteAllBytes(destination, content);
                    bytes += content.Length;
                    files++;
                }
                catch (InvalidDataException e)
                {
                    failures.Add($"{entry.Name}\t{entry.Size}\t0x{entry.DataOffset:X}\t{e.Message.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ')}");
                }
            }

            if ((i + 1) % 100 == 0 || i + 1 == Entries.Count) progress?.Invoke(i + 1, Entries.Count, entry.Name);
        }

        if (failures.Count > 0)
            File.WriteAllLines(Path.Combine(root, "_extract_errors.tsv"), ["name\tsize\toffset\terror", .. failures], Encoding.UTF8);
        return (files, directories, failures.Count, bytes);
    }

    private static byte[] ReadRawEntry(FileStream stream, BinaryReader reader, long offset, int size)
    {
        if (offset < 0 || offset + size > stream.Length) throw new InvalidDataException("Entry raw oltre la fine dell'archivio.");
        stream.Position = offset;
        byte[] bytes = reader.ReadBytes(size);
        if (bytes.Length != size) throw new EndOfStreamException();
        return bytes;
    }

    private static uint ReadU32(BinaryReader r)
    {
        Span<byte> b = stackalloc byte[4];
        r.BaseStream.ReadExactly(b);
        return BinaryPrimitives.ReadUInt32BigEndian(b);
    }

    private static ulong ReadU64(BinaryReader r)
    {
        Span<byte> b = stackalloc byte[8];
        r.BaseStream.ReadExactly(b);
        return BinaryPrimitives.ReadUInt64BigEndian(b);
    }

    private static long Align(long value, uint alignment) => checked((value + alignment - 1) & ~((long)alignment - 1));

    private static string ReadName(byte[] table, uint offset)
    {
        if (offset >= table.Length) return $"<nome fuori indice 0x{offset:X}>";
        int end = Array.IndexOf(table, (byte)0, (int)offset);
        if (end < 0) end = table.Length;
        return Encoding.UTF8.GetString(table, (int)offset, end - (int)offset);
    }
}

internal sealed record Pak2Entry(string Name, uint Size, long DataOffset);
