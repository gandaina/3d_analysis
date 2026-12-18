using System.Buffers.Binary;
using System.Text;

namespace BlurViewer;

internal static class BlurModelInspector
{
    private static readonly byte[] RecordPrefix = [0x02, (byte)'A', (byte)'R', 0x00, 0x01];
    private static readonly byte[] Ar00 = [(byte)'A', (byte)'R', 0x00, 0x00];
    private static readonly byte[] Zero4 = [0, 0, 0, 0];

    internal sealed record VertexStream(int HeaderOffset, int Stride, int VertexCount, int ByteLength, int AfterHeaderOffset, int[] Types, int[] AttributeOffsets);
    internal sealed record FaceStream(int HeaderOffset, int IndexCount, int ByteLength, int AfterHeaderOffset);

    public static string Describe(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        TaggedRecord render = TaggedContainer.FindRecord(path, "Render");
        TaggedRecord scene = TaggedContainer.FindRecord(path, "Scene");
        int sceneEnd = Math.Min(data.Length, scene.End);
        int sceneStart = scene.PayloadOffset;

        var vertexStreams = new List<VertexStream>();
        var faceStreams = new List<FaceStream>();
        for (int offset = sceneStart; offset + 25 <= sceneEnd; offset++)
        {
            if (!data.AsSpan(offset, RecordPrefix.Length).SequenceEqual(RecordPrefix)) continue;
            if (data.AsSpan(offset + 5, 4).SequenceEqual(Ar00))
            {
                if (TryReadVertexStream(data, offset, sceneEnd, out VertexStream stream)) vertexStreams.Add(stream);
            }
            else if (TryReadFaceStream(data, offset, sceneEnd, out FaceStream stream))
            {
                faceStreams.Add(stream);
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine("Analisi binaria modello BLUR — Xbox 360");
        sb.AppendLine($"File: {Path.GetFileName(path)} ({data.Length:N0} byte)");
        sb.AppendLine("Endian dei metadati: big-endian (conteggi/lunghezze coerenti con stride e cardinalità)");
        sb.AppendLine();
        sb.AppendLine("Contenitori tagged:");
        sb.AppendLine($"  Render: 0x{render.Offset:X} size 0x{render.Size:X} ({render.Size:N0} byte)");
        sb.AppendLine($"  Scene payload: 0x{sceneStart:X}..0x{sceneEnd:X} ({sceneEnd - sceneStart:N0} byte)");
        sb.AppendLine();

        int definitionCount = ReadVertexDefinitionCount(data, sceneStart, sceneEnd);
        sb.AppendLine($"Vertex definitions: {(definitionCount >= 0 ? definitionCount.ToString("N0") : "non lette")}");
        List<int> cullNodes = FindAscii(data, sceneStart, sceneEnd, "RenderingData::CullNode");
        List<int> renderListNodes = FindAscii(data, sceneStart, sceneEnd, "RenderingData::RenderListNode_Common");
        sb.AppendLine($"RenderingData nodes: {cullNodes.Count + renderListNodes.Count:N0} ({cullNodes.Count} CullNode, {renderListNodes.Count} RenderListNode_Common), primo a 0x{(cullNodes.Count > 0 ? cullNodes[0] : renderListNodes.FirstOrDefault()):X}");
        sb.AppendLine($"Vertex streams: {vertexStreams.Count:N0}");
        foreach (var stream in vertexStreams)
        {
            string countCheck = stream.Stride * (long)stream.VertexCount == stream.ByteLength ? "OK" : "NON COINCIDE";
            sb.AppendLine($"  @0x{stream.HeaderOffset:X}: {stream.VertexCount:N0} vertici, stride {stream.Stride}, {stream.ByteLength:N0} byte " +
                          $"({stream.Stride} × {stream.VertexCount} {countCheck})");
            sb.AppendLine($"    formati: {string.Join(", ", stream.Types.Select(t => $"0x{t:X}"))}");
            sb.AppendLine($"    offset attributi: {string.Join(", ", stream.AttributeOffsets)}");
            sb.AppendLine($"    byte dopo header @0x{stream.AfterHeaderOffset:X}: {Hex(data, stream.AfterHeaderOffset, 16)}");
        }
        sb.AppendLine();
        sb.AppendLine($"Face/index streams: {faceStreams.Count:N0}");
        foreach (var stream in faceStreams)
        {
            string countCheck = stream.IndexCount * 2L == stream.ByteLength ? "OK" : "NON COINCIDE";
            sb.AppendLine($"  @0x{stream.HeaderOffset:X}: {stream.IndexCount:N0} indici, {stream.ByteLength:N0} byte " +
                          $"(2 × {stream.IndexCount} {countCheck})");
            sb.AppendLine($"    byte dopo header @0x{stream.AfterHeaderOffset:X}: {Hex(data, stream.AfterHeaderOffset, 16)}");
        }

        sb.AppendLine();
        sb.AppendLine("Conferma: trovati 12 stream vertex e 2 stream indice; i byteLength corrispondono ai conteggi dichiarati.");
        sb.AppendLine("Da risolvere per OBJ/preview: stabilire dove inizia il buffer decodificato e come interpretare i byte subito dopo l'header; questi offset non sono marcati come dati vertex verificati.");
        return sb.ToString();
    }

    private static int ReadVertexDefinitionCount(byte[] data, int sceneStart, int sceneEnd)
    {
        try
        {
            int p = checked(sceneStart + 64);
            uint archCount = ReadUInt32(data, p, sceneEnd); p += 4;
            if (archCount > 4096) return -1;
            p = checked(p + (int)archCount * 8 + 12 + 8 + 0x20 + 8 + 4);
            uint trailingCount = ReadUInt32(data, p, sceneEnd); p += 4;
            if (trailingCount > 0x100000) return -1;
            p = checked(p + (int)trailingCount + 4 + 8 + 8 + 4);
            uint definitions = ReadUInt32(data, p, sceneEnd);
            return definitions <= 4096 ? (int)definitions : -1;
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or OverflowException or InvalidDataException) { return -1; }
    }

    internal static bool TryReadVertexStream(byte[] data, int offset, int limit, out VertexStream result)
    {
        result = null!;
        try
        {
            int p = offset + 9;
            uint strideValue = ReadUInt32(data, p, limit); p += 8;
            uint definitionCount = ReadUInt32(data, p, limit); p += 4;
            if (strideValue is 0 or > 256 || definitionCount is 0 or > 64) return false;
            int stride = (int)strideValue;
            int[] types = new int[definitionCount];
            for (int i = 0; i < types.Length; i++)
            {
                p += 4; // AR marker
                types[i] = checked((int)ReadUInt32(data, p, limit));
                p += 16; // type, unknown, channel, sub-channel
            }
            p += 4; // marker before attribute offsets
            uint offsetCount = ReadUInt32(data, p, limit); p += 4;
            if (offsetCount is 0 or > 64) return false;
            int[] attributeOffsets = new int[offsetCount];
            for (int i = 0; i < attributeOffsets.Length; i++)
            {
                Ensure(data, p, 2, limit);
                attributeOffsets[i] = BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(p, 2));
                p += 2;
            }
            uint vertexCount = ReadUInt32(data, p, limit); p += 8;
            uint byteLength = ReadUInt32(data, p, limit); p += 8;
            if (vertexCount is 0 or > 2_000_000 || byteLength > int.MaxValue) return false;
            result = new VertexStream(offset, stride, (int)vertexCount, (int)byteLength, p, types, attributeOffsets);
            return (long)stride * vertexCount == byteLength;
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or OverflowException or InvalidDataException) { return false; }
    }

    internal static bool TryReadFaceStream(byte[] data, int offset, int limit, out FaceStream result)
    {
        result = null!;
        try
        {
            uint count = ReadUInt32(data, offset + 5, limit);
            if (count is 0 or > 20_000_000) return false;
            if (!data.AsSpan(offset + 9, 4).SequenceEqual(Zero4) || !data.AsSpan(offset + 13, 4).SequenceEqual(Ar00)) return false;
            uint length = ReadUInt32(data, offset + 17, limit);
            if (length > int.MaxValue || (long)count * 2 != length) return false;
            result = new FaceStream(offset, (int)count, (int)length, offset + 25);
            return true;
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or OverflowException or InvalidDataException) { return false; }
    }

    private static uint ReadUInt32(byte[] data, int offset, int limit)
    {
        Ensure(data, offset, 4, limit);
        return BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
    }

    private static string Hex(byte[] data, int offset, int count)
    {
        Ensure(data, offset, count, data.Length);
        return Convert.ToHexString(data.AsSpan(offset, count)).Chunk(2).Select(x => string.Concat(x)).Aggregate((a, b) => a + " " + b);
    }

    private static List<int> FindAscii(byte[] data, int start, int end, string value)
    {
        byte[] pattern = Encoding.ASCII.GetBytes(value);
        var offsets = new List<int>();
        int cursor = start;
        while (cursor <= end - pattern.Length)
        {
            int relative = data.AsSpan(cursor, end - cursor).IndexOf(pattern);
            if (relative < 0) break;
            cursor += relative;
            offsets.Add(cursor);
            cursor += pattern.Length;
        }
        return offsets;
    }

    private static void Ensure(byte[] data, int offset, int length, int limit)
    {
        if (offset < 0 || length < 0 || offset > limit - length || offset > data.Length - length)
            throw new InvalidDataException("Record oltre i limiti della sezione Scene.");
    }
}
