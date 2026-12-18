using System.Buffers.Binary;
using System.Text;

namespace Ps3FerrariStudio;

internal sealed class Ps3FerrariArchive
{
    public string IndexPath { get; }
    public string DataPath { get; }
    public int Version { get; }
    public int Variant { get; }
    public float CodeVersion { get; }
    public int Alignment { get; }
    public string RootPath { get; }
    public string WorkingPath { get; }
    public IReadOnlyList<ArchiveEntry> Entries { get; }
    public IReadOnlyList<CarAssetGroup> Cars { get; }
    public long StoredBytes => Entries.Where(x => x.IsStored).Sum(x => (long)x.Size);

    private Ps3FerrariArchive(string indexPath, string dataPath, int version, int variant, float codeVersion, int alignment, string rootPath, string workingPath, List<ArchiveEntry> entries)
    {
        IndexPath = indexPath;
        DataPath = dataPath;
        Version = version;
        Variant = variant;
        CodeVersion = codeVersion;
        Alignment = alignment;
        RootPath = rootPath;
        WorkingPath = workingPath;
        Entries = entries;
        Cars = BuildCars(entries);
    }

    public static Ps3FerrariArchive Open(string input)
    {
        string indexPath = ResolveIndex(input);
        byte[] data = File.ReadAllBytes(indexPath);
        var reader = new BigEndianReader(data);
        if (reader.ReadAscii(4) != "fil3") throw new InvalidDataException("Il file non è un indice PS3 Eutechnyx (firma fil3 mancante).\nAprire CDFILES.DAT.");
        int version = checked((int)reader.ReadUInt32());
        if (version != 5) throw new InvalidDataException($"Versione CDFILES non supportata: {version}. Questa build gestisce la versione PS3 5.");

        int variant = checked((int)reader.ReadUInt32());
        float codeVersion = variant < 4 ? reader.ReadSingle() : 0;
        uint unk2 = reader.ReadUInt32();
        uint unk4 = reader.ReadUInt32();
        int rootPathSize = reader.ReadCount();
        uint unk3 = reader.ReadUInt32();
        int numSearchPaths = reader.ReadCount();
        int workingPathSize = reader.ReadCount();
        int numTotalFiles = reader.ReadCount();
        int archivePathLength = reader.ReadCount();
        int alignment = reader.ReadCount();
        int numEntries = reader.ReadCount();
        uint unknownSize = reader.ReadUInt32();

        string rootPath;
        if (variant > 4)
        {
            reader.Skip(checked(numSearchPaths * 4));
            rootPath = "";
        }
        else rootPath = reader.ReadFixedString(rootPathSize);

        reader.Skip(8);
        string workingPath = reader.ReadFixedString(workingPathSize);
        string archiveName = reader.ReadFixedString(archivePathLength);
        if (archiveName.StartsWith("#/", StringComparison.Ordinal)) archiveName = archiveName[2..];

        uint[] blocks = reader.ReadUInt32Array(numTotalFiles);
        uint[] sizes = reader.ReadUInt32Array(numTotalFiles);
        uint[] treeOffsets = reader.ReadUInt32Array(numEntries);
        uint[] packedIds = reader.ReadUInt32Array(numEntries);
        reader.Skip(checked(numEntries * 4));
        if (variant < 4) reader.Skip(checked(numEntries * (variant == 3 ? 8 : 4)));

        int numNames = reader.ReadCount();
        int namesBufferSize = reader.ReadCount();
        uint[] nameOffsets = reader.ReadUInt32Array(numNames);
        int namesStart = reader.Position;
        var names = nameOffsets.Select(o => reader.ReadStringAt(checked(namesStart + (int)o))).ToArray();
        reader.Skip(namesBufferSize);
        uint marker = reader.ReadUInt32();
        reader.Skip(128);
        int treeOrigin = reader.Position;

        string CatName(uint relativeOffset)
        {
            int p = checked(treeOrigin + (int)relativeOffset);
            var result = new StringBuilder();
            while (p < data.Length)
            {
                int token = data[p++];
                if (token == 0) break;
                if ((token & 0x80) != 0)
                {
                    if (p >= data.Length) throw new InvalidDataException("Albero nomi CDFILES troncato.");
                    token = ((token & 0x7f) << 8) | data[p++];
                }
                if (token <= 0 || token > names.Length) throw new InvalidDataException($"Token nome CDFILES non valido: {token}.");
                result.Append(names[token - 1]);
            }
            return result.ToString();
        }

        var entries = new List<ArchiveEntry>(numEntries);
        for (int i = 0; i < numEntries; i++)
        {
            uint packed = packedIds[i];
            int fileId = checked((int)(packed & 0x0fffffff));
            int type = checked((int)(packed >> 28));
            string name = CatName(treeOffsets[i]);
            long offset = fileId < blocks.Length ? checked((long)blocks[fileId] * alignment) : 0;
            int size = fileId < sizes.Length ? checked((int)sizes[fileId]) : 0;
            entries.Add(new ArchiveEntry(i, fileId, type, name, offset, size));
        }

        string dataPath = Path.Combine(Path.GetDirectoryName(indexPath)!, archiveName.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(dataPath)) throw new FileNotFoundException($"Archivio dati non trovato accanto all'indice: {dataPath}", dataPath);
        long archiveLength = new FileInfo(dataPath).Length;
        foreach (var entry in entries.Where(x => x.IsStored))
            if (entry.Offset < 0 || entry.Offset + entry.Size > archiveLength)
                throw new InvalidDataException($"Voce fuori dai limiti di ARCHIVE0.AR: {entry.Name}");

        _ = unk2; _ = unk4; _ = unk3; _ = unknownSize; _ = marker;
        return new Ps3FerrariArchive(indexPath, dataPath, version, variant, codeVersion, alignment, rootPath, workingPath, entries);
    }

    public byte[] Read(ArchiveEntry entry, int maximumBytes = int.MaxValue)
    {
        if (!entry.IsStored) return [];
        int count = Math.Min(entry.Size, maximumBytes);
        byte[] result = new byte[count];
        using var stream = new FileStream(DataPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.RandomAccess);
        stream.Position = entry.Offset;
        stream.ReadExactly(result);
        return result;
    }

    public async Task ExtractAsync(IEnumerable<ArchiveEntry> selected, string outputDirectory, IProgress<(int done, int total, string name)>? progress = null, CancellationToken cancellationToken = default)
    {
        var entries = selected.Where(x => x.IsStored).DistinctBy(x => x.Index).ToList();
        Directory.CreateDirectory(outputDirectory);
        using var source = new FileStream(DataPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.Asynchronous | FileOptions.RandomAccess);
        byte[] buffer = new byte[1024 * 1024];
        for (int i = 0; i < entries.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArchiveEntry entry = entries[i];
            progress?.Report((i, entries.Count, entry.Name));
            string safeName = SafeRelativeName(entry.Name);
            string destination = Path.GetFullPath(Path.Combine(outputDirectory, safeName));
            string root = Path.GetFullPath(outputDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"Nome file non sicuro: {entry.Name}");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            source.Position = entry.Offset;
            await using var target = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, FileOptions.Asynchronous);
            int remaining = entry.Size;
            while (remaining > 0)
            {
                int count = await source.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), cancellationToken);
                if (count == 0) throw new EndOfStreamException($"ARCHIVE0.AR troncato durante l'estrazione di {entry.Name}.");
                await target.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                remaining -= count;
            }
        }
        progress?.Report((entries.Count, entries.Count, "Completato"));
    }

    public ArcSummary? InspectArc(ArchiveEntry entry)
    {
        if (!entry.Name.EndsWith(".ARC", StringComparison.OrdinalIgnoreCase) || entry.Size < 128) return null;
        byte[] h = Read(entry, 128);
        if (!h.AsSpan(0, 4).SequenceEqual("ARC3"u8)) return null;
        int count = checked((int)(BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(4, 4)) & 0x00ffffff));
        ushort[] fields = new ushort[26];
        for (int i = 0; i < fields.Length; i++) fields[i] = BinaryPrimitives.ReadUInt16BigEndian(h.AsSpan(8 + i * 2, 2));
        return new ArcSummary(count, fields[0], fields[1], fields[2], fields[4], fields[8], fields[9], fields[10], fields[16]);
    }

    private static string ResolveIndex(string input)
    {
        string path = Path.GetFullPath(input);
        if (File.Exists(path)) return path;
        if (!Directory.Exists(path)) throw new FileNotFoundException("Percorso PS3 non trovato.", path);
        string? direct = Directory.EnumerateFiles(path, "CDFILES.DAT", SearchOption.AllDirectories).FirstOrDefault();
        return direct ?? throw new FileNotFoundException("CDFILES.DAT non trovato nella cartella selezionata.", path);
    }

    private static string SafeRelativeName(string name)
    {
        string normalized = name.Replace('\\', '/').TrimStart('/');
        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(x => x != "." && x != "..")
            .Select(x => string.Concat(x.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)));
        string safe = Path.Combine(parts.ToArray());
        return string.IsNullOrWhiteSpace(safe) ? "unnamed.bin" : safe;
    }

    private static IReadOnlyList<CarAssetGroup> BuildCars(IEnumerable<ArchiveEntry> entries)
    {
        static string? Key(string name)
        {
            string upper = Path.GetFileName(name).ToUpperInvariant();
            string[] suffixes = [".UPC.ARC", "1_ALLOY_0.ARC", "1_ALLOY_X.ARC", "_ALLOY_0.ARC", "_ALLOY_X.ARC", "_BODY_0.ARC", "_BODY_X.ARC", "_BRAKES_0.ARC", "_BRAKES_X.ARC", "_PHY.ARC", "_SCR.ARC", "_TEXTURES.ARC"];
            foreach (string suffix in suffixes)
                if (upper.EndsWith(suffix, StringComparison.Ordinal)) return upper[..^suffix.Length];
            return null;
        }

        return entries.Select(x => (Entry: x, Key: Key(x.Name))).Where(x => x.Key != null)
            .GroupBy(x => x.Key!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new CarAssetGroup(g.Key, g.Select(x => x.Entry).OrderBy(x => x.Name).ToList()))
            .Where(x => x.Assets.Any(a => a.Name.Contains("_BODY_", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}

internal sealed record ArchiveEntry(int Index, int FileId, int Type, string Name, long Offset, int Size)
{
    public bool IsStored => Type == 4;
    public string Extension => Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
    public string Category
    {
        get
        {
            string n = Name.ToUpperInvariant();
            if (n.Contains("FERRARI") || n.StartsWith("FECAR_") || n.Contains("VEHICLE_")) return "Auto";
            if (n.Contains("REGION") || n.Contains("TRACK") || n.Contains("CIRCUIT")) return "Circuiti";
            if (Extension is "RAW" or "HDR" || n.Contains("MUSIC") || n.Contains("SOUND")) return "Audio";
            if (Extension is "FX" or "FXB" or "VPO" or "FPO" or "ALLFX") return "Shader";
            if (n.Contains("MENU") || n.Contains("HUD") || n.Contains("IMAGE") || n.Contains("SCREEN")) return "UI";
            return "Altro";
        }
    }
}

internal sealed record CarAssetGroup(string Name, IReadOnlyList<ArchiveEntry> Assets)
{
    public long Bytes => Assets.Sum(x => (long)x.Size);
}

internal sealed record ArcSummary(int Entries, int Textures, int Models, int Attachments, int Skeletons, int Materials, int Meshes, int Unknown, int IndexBuffers)
{
    public override string ToString() => $"ARC3: {Entries:N0} elementi · {Models:N0} modelli · {Meshes:N0} mesh · {Textures:N0} texture · {Materials:N0} materiali · {Skeletons:N0} skeleton · {IndexBuffers:N0} index buffer";
}

internal sealed class BigEndianReader(byte[] data)
{
    public int Position { get; private set; }
    public string ReadAscii(int count) { Ensure(count); string s = Encoding.ASCII.GetString(data, Position, count); Position += count; return s; }
    public uint ReadUInt32() { Ensure(4); uint v = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(Position, 4)); Position += 4; return v; }
    public float ReadSingle() => BitConverter.Int32BitsToSingle(unchecked((int)ReadUInt32()));
    public int ReadCount() { uint value = ReadUInt32(); if (value > int.MaxValue) throw new InvalidDataException("Conteggio CDFILES troppo grande."); return (int)value; }
    public uint[] ReadUInt32Array(int count) { if (count < 0 || count > 10_000_000) throw new InvalidDataException("Conteggio CDFILES non valido."); var a = new uint[count]; for (int i = 0; i < count; i++) a[i] = ReadUInt32(); return a; }
    public void Skip(int count) { Ensure(count); Position += count; }
    public string ReadFixedString(int count) { Ensure(count); int end = Position; while (end < Position + count && data[end] != 0) end++; string s = Encoding.UTF8.GetString(data, Position, end - Position); Position += count; return s; }
    public string ReadStringAt(int offset) { if ((uint)offset >= data.Length) throw new InvalidDataException("Offset stringa CDFILES non valido."); int end = Array.IndexOf(data, (byte)0, offset); if (end < 0) end = data.Length; return Encoding.UTF8.GetString(data, offset, end - offset); }
    private void Ensure(int count) { if (count < 0 || Position > data.Length - count) throw new EndOfStreamException("CDFILES.DAT troncato."); }
}
