using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace FerrariStudio;

/// <summary>
/// The BFF table stores only a 64-bit UID per entry. Names are recovered by hashing every file name that the
/// archive's own text/binary XML (bmt, bml, vhf, xml) references and matching the UID.
/// UID hash ported from Nenkai's PCarsTools (MIT License).
/// </summary>
internal static class BffNames
{
    public static ulong Uid(string name)
    {
        byte[] data = Encoding.ASCII.GetBytes(name.ToLowerInvariant().Replace('/', '\\'));
        ulong a = 0, b = 0, c = 0x9e3779b97f4a7c13;
        int n = data.Length, p = 0;
        while (n - p >= 24)
        {
            a += BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(p));
            b += BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(p + 8));
            c += BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(p + 16));
            Mix(ref a, ref b, ref c);
            p += 24;
        }
        c += (ulong)n;
        a += Little(data, p, Math.Min(8, n - p));
        b += Little(data, p + 8, Math.Clamp(n - p - 8, 0, 8));
        c += Little(data, p + 16, Math.Clamp(n - p - 16, 0, 8)) << 8;
        Mix(ref a, ref b, ref c);
        return c;
    }

    private static ulong Little(byte[] d, int p, int len)
    {
        ulong v = 0;
        for (int i = len - 1; i >= 0; i--) v = (v << 8) | d[p + i];
        return v;
    }

    private static void Mix(ref ulong a, ref ulong b, ref ulong c)
    {
        (int x, int y, int z)[] steps = [(43, 9, 8), (38, 23, 5), (35, 49, 11), (12, 18, 22)];
        foreach (var (x, y, z) in steps)
        {
            a = (a - b - c) ^ (c >> x);
            b = (b - c - a) ^ (a << y);
            c = (c - a - b) ^ (b >> z);
        }
    }

    /// <summary>Names every entry whose UID matches a file name referenced inside the archive.</summary>
    public static void Resolve(BffArchive archive, IReadOnlyDictionary<BffEntry, byte[]> referencing)
    {
        var byUid = archive.Entries.GroupBy(e => e.Hash).ToDictionary(g => g.Key, g => g.First());
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pattern = new Regex(@"[A-Za-z0-9_\\/ .-]+\.(?:dds|xtx|mtx|bmt|meb|vhf|xml|bml)", RegexOptions.IgnoreCase);
        foreach (var bytes in referencing.Values)
            foreach (Match m in pattern.Matches(Encoding.ASCII.GetString(bytes)))
                candidates.Add(m.Value.Trim());
        foreach (string name in candidates)
            foreach (string candidate in new[] { name, Regex.Replace(name, @"\.dds$", ".xtx", RegexOptions.IgnoreCase), Regex.Replace(name, @"\.mtx$", ".bmt", RegexOptions.IgnoreCase) })
                if (byUid.TryGetValue(Uid(candidate), out var entry))
                    entry.Name = candidate.Replace('/', '\\');
    }
}
