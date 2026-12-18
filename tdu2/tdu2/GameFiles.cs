using System.Text.RegularExpressions;

namespace Tdu2;

/// <summary>Walks bigfile -> BANK -> inner file (nested banks too).</summary>
internal static class GameFiles
{
    public static IEnumerable<(string Path, byte[] Data)> Enumerate(string gameDir, Regex filter)
    {
        foreach (var map in Directory.GetFiles(gameDir, "bigfile*.map").Order())
        {
            using var big = File.OpenRead(Path.ChangeExtension(map, ".big"));
            foreach (var e in Bigfile.ReadMap(map))
            {
                var data = Bigfile.Read(big, e);
                if (!Bank.IsBank(data)) continue;
                foreach (var r in InBank(data, filter, 0)) yield return r;
            }
        }
    }

    static IEnumerable<(string, byte[])> InBank(byte[] data, Regex filter, int depth)
    {
        Bank bk;
        try { bk = Bank.Parse(data); } catch { yield break; }
        foreach (var f in bk.Files)
        {
            if (f.Offset + (long)f.Size > data.Length) continue;
            bool match = filter.IsMatch(f.Path);
            bool nested = f.Path.EndsWith(".bnk", StringComparison.OrdinalIgnoreCase) && depth < 3;
            if (!match && !nested) continue;
            var bytes = bk.Extract(f);
            if (nested && Bank.IsBank(bytes)) { foreach (var r in InBank(bytes, filter, depth + 1)) yield return r; continue; }
            if (match) yield return (f.Path, bytes);
        }
    }

    public static string ShortPath(string p)
    {
        string l = p.ToLowerInvariant();
        foreach (var key in new[] { "/5prepared/xenon/", "/4build/xenon/", "/resources/" })
        {
            int i = l.IndexOf(key, StringComparison.Ordinal);
            if (i >= 0) return l[(i + key.Length)..];
        }
        return l.Replace(":", "");
    }
}
