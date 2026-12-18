using System.Buffers.Binary;
using System.Text;

namespace Tdu2;

/// <summary>
/// XMBF = Eden binary XML (".map" index of the bigfiles, ".xmb" configs). Xbox 360 copy is big endian.
/// Raw view for study: header, string pool, schema records.
/// </summary>
internal sealed class Xmbf
{
    public byte[] Data = [];
    public uint Version, StringPool, Schema, DataStart, Count1, Count2;
    public readonly SortedDictionary<int, string> Strings = new();
    public readonly List<(ushort A, ushort B, uint NameOff)> SchemaRecs = new();

    public static Xmbf Load(string path)
    {
        var x = new Xmbf { Data = File.ReadAllBytes(path) };
        var d = x.Data;
        if (Encoding.ASCII.GetString(d, 0, 4) != "XMBF") throw new InvalidDataException("not XMBF");
        x.Version = U32(d, 4); x.StringPool = U32(d, 8); x.Schema = U32(d, 12); x.DataStart = U32(d, 16);
        x.Count1 = U32(d, 20); x.Count2 = U32(d, 24);
        for (int p = (int)x.StringPool; p < x.Schema;)
        {
            int e = Array.IndexOf(d, (byte)0, p);
            if (e < 0 || e > x.Schema) break;
            x.Strings[p - (int)x.StringPool] = Encoding.ASCII.GetString(d, p, e - p);
            p = e + 1;
        }
        for (int p = (int)x.Schema; p + 8 <= x.DataStart; p += 8)
            x.SchemaRecs.Add((U16(d, p), U16(d, p + 2), U32(d, p + 4)));
        return x;
    }

    public string Name(uint off) => Strings.TryGetValue((int)off, out var s) ? s : $"?{off:X}";

    public static uint U32(byte[] d, int p) => BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(p));
    public static ushort U16(byte[] d, int p) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p));
    public static ulong U64(byte[] d, int p) => BinaryPrimitives.ReadUInt64BigEndian(d.AsSpan(p));

    public void Dump(TextWriter w)
    {
        w.WriteLine($"version 0x{Version:X} strings@0x{StringPool:X} schema@0x{Schema:X} data@0x{DataStart:X} c1={Count1} c2={Count2} size={Data.Length}");
        foreach (var kv in Strings) w.WriteLine($"  str +0x{kv.Key:X2} {kv.Value}");
        int i = 0;
        foreach (var r in SchemaRecs) w.WriteLine($"  sch[{i++,2}] {r.A:X4} {r.B:X4} {Name(r.NameOff)}");
    }
}
