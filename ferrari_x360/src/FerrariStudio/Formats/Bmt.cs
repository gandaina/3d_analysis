using System.Buffers.Binary;
using System.Text;

namespace FerrariStudio;

/// <summary>
/// .bmt material = big-endian binary XML ("YMLB"): chunks ATTR (5 u32), ELMT (7 u32) and STRS. Each element has an
/// attribute range and a first-child / next-sibling link. A texture parameter is an element whose values contain
/// EPT_TEXTURE; its first value is the shader parameter name and a descendant holds the .dds path.
/// Layout after PCarsTools (MIT).
/// </summary>
internal sealed class BmtMaterial
{
    public string Name { get; }
    public string? Shader { get; }
    /// <summary>Shader parameter → source texture path (".dds" as authored; the archive stores ".xtx").</summary>
    public Dictionary<string, string> Textures { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Every element's string values, for inspection.</summary>
    public List<string[]> Elements { get; } = [];

    public BmtMaterial(byte[] b)
    {
        if (Encoding.ASCII.GetString(b, 0, 4) != "YMLB") throw new InvalidDataException("BMT: firma YMLB attesa.");
        var chunks = new Dictionary<string, (int Offset, int Size)>();
        int n = (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(4));
        for (int i = 0; i < n; i++)
        {
            var c = b.AsSpan(16 + i * 16);
            string tag = new string(Encoding.ASCII.GetString(c[..4]).Reverse().ToArray());
            int size = (int)BinaryPrimitives.ReadUInt32BigEndian(c[4..]), offset = (int)BinaryPrimitives.ReadUInt32BigEndian(c[8..]);
            if (offset + size > b.Length) throw new InvalidDataException("BMT: chunk oltre la fine del file.");
            chunks[tag] = (offset, size);
        }
        uint W(string chunk, int index, int field, int stride) => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(chunks[chunk].Offset + (index * stride + field) * 4));
        int attrCount = chunks["ATTR"].Size / 20, elCount = chunks["ELMT"].Size / 28;
        var strs = chunks["STRS"];
        string Str(uint at) { int s = strs.Offset + (int)at, e = Array.IndexOf(b, (byte)0, s); return Encoding.UTF8.GetString(b, s, e - s); }
        string[] Values(int el)
        {
            var list = new List<string>();
            int first = (int)W("ELMT", el, 1, 7), count = (int)W("ELMT", el, 2, 7);
            for (int a = first; a < first + count && a < attrCount; a++)
                if ((W("ATTR", a, 1, 5) & 3) == 2) list.Add(Str(W("ATTR", a, 2, 5)));
            return list.ToArray();
        }
        List<string> Descendants(int el, HashSet<int> seen)
        {
            if (!seen.Add(el)) throw new InvalidDataException("BMT ciclico.");
            var result = Values(el).ToList();
            int child = (int)W("ELMT", el, 4, 7);
            for (int k = 0; k < W("ELMT", el, 3, 7) && child < elCount; k++) { result.AddRange(Descendants(child, seen)); child = (int)W("ELMT", child, 5, 7); }
            return result;
        }
        string? name = null;
        for (int i = 0; i < elCount; i++)
        {
            var values = Values(i);
            Elements.Add(values);
            if (values.Contains("EPT_TEXTURE"))
            {
                string? path = Descendants(i, []).FirstOrDefault(v => v.EndsWith(".dds", StringComparison.OrdinalIgnoreCase));
                if (path != null && values.Length > 0) Textures[values[0]] = path;
            }
            if (name == null && values.Any(v => v.EndsWith(".fx", StringComparison.OrdinalIgnoreCase)) && values.Length > 1)
            { name = values[1]; Shader = values.First(v => v.EndsWith(".fx", StringComparison.OrdinalIgnoreCase)); }
        }
        Name = name ?? throw new InvalidDataException("BMT senza nome materiale.");
    }
}
