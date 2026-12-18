using System.Globalization;
using System.Text;

namespace Tdu2;

/// <summary>One file inside the game: bigfile entry -> bank (-> nested bank) -> bytes.</summary>
internal sealed record GameEntry(int Big, int BigIndex, int OuterOffset, int OuterSize, int Offset, int Size, string Path, ulong Key)
{
    /// <summary>Lower-case path after ".../5prepared/xenon/" (or 4build / resources).</summary>
    public string Short => GameFiles.ShortPath(Path);
    public string Ext => System.IO.Path.GetExtension(Path).ToLowerInvariant();
    public string Folder => System.IO.Path.GetDirectoryName(Short.Replace('/', '\\'))?.Replace('\\', '/') ?? "";
}

/// <summary>
/// Index of every file in the bigfiles of a TDU2 Xbox 360 folder. Built once (about a minute: every bank is decompressed)
/// and cached in %LOCALAPPDATA%\tdu2view\index_&lt;hash of folder&gt;.tsv. Key = name8 of .2db textures (matches material slots).
/// </summary>
internal sealed class GameIndex
{
    public string Root = "";
    public readonly List<GameEntry> Entries = new();
    readonly List<(string Map, List<BigEntry> Files)> bigs = new();
    readonly Dictionary<(int, int), byte[]> cache = new();
    readonly LinkedList<(int, int)> lru = new();
    ILookup<ulong, GameEntry>? byKey;

    public static bool IsGameFolder(string dir) => Directory.Exists(dir) && (Directory.GetFiles(dir, "bigfile*.map").Length > 0 || Tdu1Source.Is(dir));
    Tdu1Source? tdu1;   // TDU1: one bank per file instead of bigfiles (Big = 0, BigIndex = place in its list)
    public bool IsTdu1 => tdu1 != null;

    static string CacheFile(string root)
    {
        uint h = 2166136261;
        foreach (char c in Path.GetFullPath(root).ToLowerInvariant()) h = (h ^ c) * 16777619;
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "tdu2view");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"index_{h:X8}.tsv");
    }

    public static GameIndex Open(string root, Action<string>? progress = null)
    {
        var g = OpenIndex(root, progress);
        Names.Learn(g.Entries.Select(e => System.IO.Path.GetFileNameWithoutExtension(e.Path)).Distinct());
        return g;
    }

    static GameIndex OpenIndex(string root, Action<string>? progress)
    {
        var g = new GameIndex { Root = root };
        foreach (var map in Directory.GetFiles(root, "bigfile*.map").Order(StringComparer.OrdinalIgnoreCase))
            g.bigs.Add((map, Bigfile.ReadMap(map)));
        if (g.bigs.Count == 0) g.tdu1 = Tdu1Source.Open(root);
        string cf = CacheFile(root);
        string stamp = string.Join("|", g.bigs.Select(b => $"{Path.GetFileName(b.Map)}:{new FileInfo(Path.ChangeExtension(b.Map, ".big")).Length}"));
        if (g.tdu1 != null) stamp = $"tdu1:{g.tdu1.Banks.Count}:{g.tdu1.Banks.Sum(b => b.Size)}";
        if (File.Exists(cf))
        {
            var lines = File.ReadAllLines(cf);
            if (lines.Length > 0 && lines[0] == "#" + stamp)
            {
                foreach (var l in lines.Skip(1))
                {
                    var p = l.Split('\t');
                    if (p.Length < 8) continue;
                    g.Entries.Add(new GameEntry(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]), int.Parse(p[4]), int.Parse(p[5]), p[7], ulong.Parse(p[6], NumberStyles.HexNumber)));
                }
                return g;
            }
        }
        g.Build(progress);
        var sb = new StringBuilder("#" + stamp + "\n");
        foreach (var e in g.Entries) sb.Append($"{e.Big}\t{e.BigIndex}\t{e.OuterOffset}\t{e.OuterSize}\t{e.Offset}\t{e.Size}\t{e.Key:X16}\t{e.Path}\n");
        File.WriteAllText(cf, sb.ToString());
        return g;
    }

    void Build(Action<string>? progress)
    {
        if (tdu1 != null)
        {
            int done = 0;
            foreach (var found in Enumerable.Range(0, tdu1.Banks.Count).AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(i =>
            {
                if (Interlocked.Increment(ref done) % 100 == 0) progress?.Invoke($"Indexing banks {done}/{tdu1.Banks.Count}...");
                var into = new List<GameEntry>();
                byte[] data;
                try { data = tdu1.Banks[i].Read(); } catch (InvalidDataException) { return into; }
                if (Bank.IsBank(data)) AddBank(0, i, data, 0, 0, into);
                return into;
            })) Entries.AddRange(found);
            return;
        }
        for (int b = 0; b < bigs.Count; b++)
        {
            using var big = File.OpenRead(Path.ChangeExtension(bigs[b].Map, ".big"));
            var files = bigs[b].Files;
            for (int i = 0; i < files.Count; i++)
            {
                if (i % 200 == 0) progress?.Invoke($"Indexing {Path.GetFileName(bigs[b].Map)} {i}/{files.Count}...");
                byte[] data;
                try { data = Bigfile.Read(big, files[i]); } catch { continue; }
                if (!Bank.IsBank(data)) continue;
                AddBank(b, i, data, 0, 0, Entries);
            }
        }
    }

    void AddBank(int b, int i, byte[] data, int outerOff, int outerSize, List<GameEntry> into)
    {
        Bank bk;
        try { bk = Bank.Parse(data); } catch { return; }
        foreach (var f in bk.Files)
        {
            if (f.Offset + (long)f.Size > data.Length) continue;
            if (outerSize == 0 && f.Path.EndsWith(".bnk", StringComparison.OrdinalIgnoreCase) && f.Size > 0x48)
            {
                var inner = bk.Extract(f);
                if (Bank.IsBank(inner)) { AddBank(b, i, inner, (int)f.Offset, (int)f.Size, into); continue; }
            }
            ulong key = 0;
            if (f.Path.EndsWith(".2db", StringComparison.OrdinalIgnoreCase) && f.Size >= 0x28) key = Xmbf.U64(data, (int)f.Offset + 0x20);
            into.Add(new GameEntry(b, i, outerOff, outerSize, (int)f.Offset, (int)f.Size, f.Path, key));
        }
    }

    byte[] BigData(int b, int i)
    {
        if (cache.TryGetValue((b, i), out var d)) { lru.Remove((b, i)); lru.AddFirst((b, i)); return d; }
        if (tdu1 != null) d = tdu1.Banks[i].Read();
        else using (var big = File.OpenRead(Path.ChangeExtension(bigs[b].Map, ".big"))) d = Bigfile.Read(big, bigs[b].Files[i]);
        cache[(b, i)] = d; lru.AddFirst((b, i));
        long total = cache.Values.Sum(x => (long)x.Length);
        while (lru.Count > 1 && total > 256L << 20) { var last = lru.Last!.Value; lru.RemoveLast(); total -= cache[last].Length; cache.Remove(last); }
        return d;
    }

    public byte[] Read(GameEntry e)
    {
        lock (cache)
        {
            var d = BigData(e.Big, e.BigIndex);
            if (e.OuterSize > 0) d = d.AsSpan(e.OuterOffset, e.OuterSize).ToArray();
            return d.AsSpan(e.Offset, e.Size).ToArray();
        }
    }

    /// <summary>Every .2db with this header name; callers pick the nearest one to their folder.</summary>
    public IEnumerable<GameEntry> Textures(ulong key) => (byKey ??= Entries.Where(e => e.Key != 0).ToLookup(e => e.Key))[key];

    /// <summary>Best texture for a key, seen from a model folder: same folder, then the longest common folder prefix.</summary>
    public GameEntry? NearestTexture(ulong key, string folder)
    {
        GameEntry? best = null; int bestLen = -1;
        foreach (var e in Textures(key))
        {
            string f = e.Folder; int n = 0;
            while (n < f.Length && n < folder.Length && f[n] == folder[n]) n++;
            if (tdu1 != null && !f.StartsWith(folder) && f.Contains("/common/")) n = Math.Max(n, folder.Length - 1);   // shared maps before another car's
            if (n > bestLen) { best = e; bestLen = n; }
        }
        return best;
    }

    /// <summary>Car models: .../vehicules/cars/&lt;make&gt;/&lt;model&gt;/&lt;model&gt;.3dg (exterior; _i = interior, _med = medium).</summary>
    public IEnumerable<GameEntry> Models(string ext = ".3dg") => Entries.Where(e => e.Ext == ext);

    public GameEntry? Sibling(GameEntry e, string newExt)
    {
        string p = Path.ChangeExtension(e.Short, newExt);
        return Entries.FirstOrDefault(x => x.Short == p && x.Big == e.Big && x.BigIndex == e.BigIndex) ?? Entries.FirstOrDefault(x => x.Short == p);
    }
}
