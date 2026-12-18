using System.Buffers.Binary;
using System.Text;

namespace BlurViewer;

internal sealed record TaggedRecord(string Name, int Offset, int Size, int PayloadOffset, byte Marker, List<TaggedRecord> Children)
{
    public int End => Offset + Size;
}

internal static class TaggedContainer
{
    private static readonly HashSet<string> Containers = ["MdlDat", "Render"];

    public static string Describe(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        string root = ReadAscii(data, 0, Math.Min(12, data.Length)).TrimEnd('\0', ' ');
        if (!root.StartsWith("360 ", StringComparison.Ordinal)) return "Nessun contenitore tagged 360 riconosciuto.";
        var records = ReadSiblings(data, 0x14, data.Length, 0);
        var sb = new StringBuilder();
        sb.AppendLine($"Contenitore: {root}");
        sb.AppendLine("Sezioni (offset / dimensione / tipo):");
        foreach (var record in records) Append(record, sb, 0);
        if (records.Count == 0) sb.AppendLine("Nessuna sezione valida trovata.");
        return sb.ToString();
    }

    public static int FindPayloadOffset(string path, string sectionName)
    {
        byte[] data = File.ReadAllBytes(path);
        string signature = ReadAscii(data, 0, Math.Min(12, data.Length)).TrimEnd('\0', ' ');
        List<TaggedRecord> records;
        if (signature.StartsWith("360 ", StringComparison.Ordinal))
        {
            records = ReadSiblings(data, 0x14, data.Length, 0);
        }
        else if (TryReadRecord(data, 0, data.Length, out _, out int rootSize, out int rootPayload, out _))
        {
            records = ReadSiblings(data, rootPayload, Math.Min(data.Length, rootSize), 0);
        }
        else throw new InvalidDataException("Questo file non ha un contenitore tagged riconosciuto.");
        var match = Find(records, sectionName);
        return match?.PayloadOffset ?? throw new InvalidDataException($"Sezione {sectionName} non trovata nel file.");
    }

    public static TaggedRecord FindRecord(string path, string sectionName)
    {
        byte[] data = File.ReadAllBytes(path);
        string signature = ReadAscii(data, 0, Math.Min(12, data.Length)).TrimEnd('\0', ' ');
        List<TaggedRecord> records;
        if (signature.StartsWith("360 ", StringComparison.Ordinal))
            records = ReadSiblings(data, 0x14, data.Length, 0);
        else if (TryReadRecord(data, 0, data.Length, out _, out int rootSize, out int rootPayload, out _))
            records = ReadSiblings(data, rootPayload, Math.Min(data.Length, rootSize), 0);
        else throw new InvalidDataException("Questo file non ha un contenitore tagged riconosciuto.");
        return Find(records, sectionName) ?? throw new InvalidDataException($"Sezione {sectionName} non trovata nel file.");
    }

    private static TaggedRecord? Find(IEnumerable<TaggedRecord> records, string name)
    {
        foreach (var record in records)
        {
            if (record.Name.Equals(name, StringComparison.Ordinal)) return record;
            var child = Find(record.Children, name);
            if (child != null) return child;
        }
        return null;
    }

    private static List<TaggedRecord> ReadSiblings(byte[] data, int start, int limit, int depth)
    {
        var records = new List<TaggedRecord>();
        if (depth > 8) return records;
        int cursor = start;
        while (cursor + 16 <= limit)
        {
            if (!TryReadRecord(data, cursor, limit, out string name, out int size, out int payload, out byte marker)) break;
            int end = checked(cursor + size);
            var children = Containers.Contains(name) ? ReadSiblings(data, payload, end, depth + 1) : [];
            records.Add(new TaggedRecord(name, cursor, size, payload, marker, children));
            if (end <= cursor) break;
            cursor = end;
        }
        return records;
    }

    private static bool TryReadRecord(byte[] data, int start, int limit, out string name, out int size, out int payload, out byte marker)
    {
        name = ""; size = 0; payload = 0; marker = 0;
        if (start < 0 || start + 12 > limit || start + 12 > data.Length) return false;
        int end = start;
        while (end < limit && end < data.Length && end - start < 128 && data[end] != 0)
        {
            if (data[end] is < 32 or > 126) return false;
            end++;
        }
        if (end == start || end >= limit || data[end] != 0) return false;
        name = Encoding.ASCII.GetString(data, start, end - start);
        int paddedName = Align(end - start + 1, 4);
        int sizeOffset = checked(start + paddedName);
        if (sizeOffset + 7 > limit || sizeOffset + 7 > data.Length) return false;
        size = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(sizeOffset, 4)));
        if (size < paddedName + 7 || (long)start + size > data.Length || (long)start + size > (long)limit + 1) return false;
        marker = data[sizeOffset + 6];
        payload = start + Align(paddedName + 7, 4);
        return payload <= start + size;
    }

    private static int Align(int value, int alignment) => (value + alignment - 1) & ~(alignment - 1);

    private static string ReadAscii(byte[] data, int offset, int count) => Encoding.ASCII.GetString(data, offset, count);

    private static void Append(TaggedRecord record, StringBuilder sb, int depth)
    {
        sb.Append(' ', depth * 2)
          .Append(record.Name)
          .Append("  0x").Append(record.Offset.ToString("X"))
          .Append("  ").Append(record.Size.ToString("N0"))
          .Append(" bytes  marker ").Append((char)record.Marker)
          .AppendLine();
        foreach (var child in record.Children) Append(child, sb, depth + 1);
    }
}
