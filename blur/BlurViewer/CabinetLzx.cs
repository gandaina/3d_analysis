using System.Buffers.Binary;

namespace BlurViewer;

internal static class CabinetLzx
{
    private sealed record Frame(byte[] Data, ushort Unpacked);

    public static bool IsFrameSequence(byte[] packed, int expectedSize)
    {
        try { _ = ReadFrames(packed, expectedSize); return true; }
        catch (InvalidDataException) { return false; }
    }

    public static byte[] Decompress(byte[] packed, int expectedSize) => DecompressChunks([(packed, expectedSize)])[0];

    public static byte[][] DecompressChunks(IReadOnlyList<(byte[] Packed, int ExpectedSize)> chunks) =>
        chunks.Select(c => Xbox360.XMemLzx.Decompress(c.Packed, c.ExpectedSize)).ToArray();

    private static List<Frame> ReadFrames(byte[] packed, int expectedSize)
    {
        var frames = new List<Frame>();
        int cursor = 0;
        int unpackedTotal = 0;
        while (unpackedTotal < expectedSize)
        {
            if (cursor + 2 > packed.Length) throw new InvalidDataException("Fine prematura dei frame LZX.");
            if (packed[cursor] == 0 && packed[cursor + 1] == 0)
            {
                while (cursor < packed.Length && packed[cursor] == 0) cursor++;
                if (cursor + 2 > packed.Length) throw new InvalidDataException("Padding finale prima della dimensione attesa.");
            }

            ushort unpacked;
            ushort compressed;
            int dataOffset;
            if (packed[cursor] == 0xFF)
            {
                if (cursor + 5 > packed.Length) throw new InvalidDataException("Intestazione frame LZX Xbox troncata.");
                unpacked = BinaryPrimitives.ReadUInt16BigEndian(packed.AsSpan(cursor + 1, 2));
                compressed = BinaryPrimitives.ReadUInt16BigEndian(packed.AsSpan(cursor + 3, 2));
                dataOffset = cursor + 5;
            }
            else
            {
                compressed = BinaryPrimitives.ReadUInt16BigEndian(packed.AsSpan(cursor, 2));
                unpacked = 0x8000;
                dataOffset = cursor + 2;
            }
            if (unpacked == 0 || compressed == 0 || dataOffset + (long)compressed > packed.Length)
                throw new InvalidDataException($"Intestazione frame LZX non valida a 0x{cursor:X}.");
            if (unpackedTotal + unpacked > expectedSize)
                throw new InvalidDataException("I frame LZX superano la dimensione dichiarata dal PAK.");

            frames.Add(new Frame(packed.AsSpan(dataOffset, compressed).ToArray(), unpacked));
            unpackedTotal += unpacked;
            cursor = dataOffset + compressed;
        }

        while (cursor < packed.Length && packed[cursor] == 0) cursor++;
        if (unpackedTotal != expectedSize || cursor != packed.Length)
            throw new InvalidDataException($"Dati frame LZX residui o dimensioni discordanti ({unpackedTotal}/{expectedSize}, offset {cursor}/{packed.Length}).");
        return frames;
    }
}
