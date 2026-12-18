// ONEX sound graph (.dat of PGR3/PGR4): "ONEX" u32 size | "SRTS" u32 len | strings (NUL separated) | "ATAD" u32 len | tree.
// Element: u32 0x8000xxxx (string index) + u32 size (container, size includes the 8-byte header) or u32 value (leaf).
// Words without the 0x80000000 bit inside a container are raw data (arrays). Container vs leaf is decided by trying to parse.
static class Onex
{
    public static string[] Strings(byte[] f, out int dataStart, out int dataEnd)
    {
        var list = new List<string>(); int p = 0x10;
        // strings up to "ATAD" (the string table length in the header counts from 0x0C and includes padding)
        while (true)
        {
            while (f[p] == 0 && !IsAtad(f, p)) p++;
            if (IsAtad(f, p)) break;
            int q = p; while (f[q] != 0) q++; list.Add(System.Text.Encoding.ASCII.GetString(f, p, q - p)); p = q + 1;
        }
        dataStart = p + 8; dataEnd = p + (int)P.BE32(f, p + 4);
        return list.ToArray();
    }

    static bool IsAtad(byte[] f, int p) => f[p] == (byte)'A' && f[p + 1] == (byte)'T' && f[p + 2] == (byte)'A' && f[p + 3] == (byte)'D';

    // Can [p,end) be parsed as a sequence of elements and raw words?
    static int NStr;
    static bool IsTag(byte[] f, int p, int end) => p + 8 <= end && f[p] == 0x80 && f[p + 1] == 0 && (f[p + 2] << 8 | f[p + 3]) < NStr;

    static bool Fits(byte[] f, int p, int end, int depth = 0)
    {
        while (p < end)
        {
            if (!IsTag(f, p, end)) { p++; continue; }
            if (IsContainer(f, p, end, depth)) { p += (int)P.BE32(f, p + 4); continue; }
            p += 8;
        }
        return p == end;
    }

    static bool IsContainer(byte[] f, int p, int end, int depth)
    {
        uint v = P.BE32(f, p + 4);
        if (v < 8 || p + (long)v > end) return false;
        if (v == 8) return true;
        return depth > 40 || Fits(f, p + 8, p + (int)v, depth + 1);
    }

    public class Node { public string Name = ""; public uint Value; public bool Container; public List<Node> Kids = new(); public List<uint> Raw = new(); public int At; public int Size; }

    public static Node Parse(byte[] f, string[] str, int p, int end, string name = "root", int depth = 0)
    {
        NStr = str.Length; var n = new Node { Name = name, Container = true, At = p };
        while (p < end)
        {
            if (!IsTag(f, p, end)) { n.Kids.Add(new Node { Name = "#raw", Value = f[p], At = p }); p++; continue; }
            uint w = P.BE32(f, p);
            string nm = (w & 0xFFFF) < str.Length ? str[w & 0xFFFF] : "?" + (w & 0xFFFF);
            uint v = P.BE32(f, p + 4);
            if (IsContainer(f, p, end, depth))
            {
                var c = Parse(f, str, p + 8, p + (int)v, nm, depth + 1); c.At = p; c.Size = (int)v; n.Kids.Add(c); p += (int)v;
            }
            else { n.Kids.Add(new Node { Name = nm, Value = v, At = p }); p += 8; }
        }
        return n;
    }

    public static void Print(Node n, int ind, TextWriter w, int maxDepth = 99)
    {
        string pad = new string(' ', ind * 2);
        if (n.Name == "#raw") { w.WriteLine($"{pad}. {n.Value:X2}"); return; }
        if (!n.Container || n.Kids.Count == 0 && false) { }
        bool leaf = n.Kids.Count == 0 && n.Size == 0;
        if (leaf) { w.WriteLine($"{pad}{n.Name} = {n.Value} ({n.Value:X8}, f {BitConverter.Int32BitsToSingle((int)n.Value):G6})"); return; }
        w.WriteLine($"{pad}{n.Name} [{n.Size:X}] @{n.At:X}");
        if (ind < maxDepth) foreach (var k in n.Kids) Print(k, ind + 1, w, maxDepth);
    }
}

static class OnexDump
{
    static string Bytes(Onex.Node n) => string.Join("", n.Kids.Where(k => k.Name == "#raw").Select(k => k.Value.ToString("X2")));
    static string Fl(Onex.Node n)
    {
        var b = n.Kids.Where(k => k.Name == "#raw").Select(k => (byte)k.Value).ToArray();
        return string.Join(" ", Enumerable.Range(0, b.Length / 4).Select(i => BitConverter.Int32BitsToSingle(b[i * 4] << 24 | b[i * 4 + 1] << 16 | b[i * 4 + 2] << 8 | b[i * 4 + 3]).ToString("0.###")));
    }
    // Sound objects (LoopingSound, OneShotSound...) and PiecewiseLinearFunctions with their data, one line per object.
    public static void Run(Onex.Node root, string[] str, string filter)
    {
        void Walk(Onex.Node n)
        {
            if (n.Name is "LoopingSound" or "OneShotSound" or "PiecewiseLinearFunction")
            {
                var d = n.Kids.FirstOrDefault(k => k.Name == "Data");
                string who = d?.Kids.FirstOrDefault(k => k.Name != "#raw")?.Name ?? "?";
                if (filter == "" || who.Contains(filter))
                {
                    if (n.Name == "PiecewiseLinearFunction")
                    {
                        var pts = n.Kids.Where(k => k.Name == "StaticPoint" || k.Name == "DynamicPoint").Select(k => Fl(k.Kids.First(x => x.Name == "Data"))).ToList();
                        Console.WriteLine($"PLF {who} hdr {Bytes(d!)} pts {string.Join(" | ", pts)}");
                    }
                    else Console.WriteLine($"{n.Name} {who} {Bytes(d!)}");
                }
            }
            foreach (var k in n.Kids) Walk(k);
        }
        Walk(root);
    }
}
