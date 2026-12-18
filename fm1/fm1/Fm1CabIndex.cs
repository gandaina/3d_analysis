// Fast listing for the viewer: the full paths of a plain .cab, read from its header + path table only (the payloads
// are not read). A .ca2 is one zlib piece after another and must be inflated whole: use Fm1Cab.Load for it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

static class Fm1CabIndex
{
    public static List<string> Paths(string cabFile)
    {
        using var f = File.OpenRead(cabFile);
        var head = new byte[Fm1Cab.RecordTable];
        if (f.Read(head, 0, head.Length) != head.Length || BitConverter.ToUInt32(head, 0) != Fm1Cab.Magic)
            throw new InvalidDataException("not an FM1 CAB (magic): " + cabFile);
        uint count = BitConverter.ToUInt32(head, 8), tableSize = BitConverter.ToUInt32(head, 0x18);
        int z = Array.IndexOf(head, (byte)0, Fm1Cab.BasePathOffset, Fm1Cab.BasePathSize);
        string basePath = Encoding.ASCII.GetString(head, Fm1Cab.BasePathOffset, (z < 0 ? Fm1Cab.BasePathOffset + Fm1Cab.BasePathSize : z) - Fm1Cab.BasePathOffset);
        long tableStart = Fm1Cab.RecordTable + (long)count * Fm1Cab.RecordSize;
        if (count == 0 || tableStart + tableSize > f.Length) throw new InvalidDataException("path table out of file: " + cabFile);
        var table = new byte[tableSize];
        f.Position = tableStart;
        f.ReadExactly(table, 0, table.Length);
        var r = new List<string>((int)count);
        int pos = 0;
        while (pos < table.Length && r.Count < count)
        {
            int e = Array.IndexOf(table, (byte)0, pos);
            if (e < 0) break;
            r.Add(basePath + Encoding.ASCII.GetString(table, pos, e - pos));
            pos = e + 1;
        }
        return r;
    }
}
