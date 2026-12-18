using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Tdu2;

/// <summary>
/// Test Drive Unlimited 1 (Xbox 360) has no bigfiles: every bank is a file EuroZ\Bnk\...\X.bnk.zc. They are read either from an
/// extracted folder or straight from the "Games on Demand" package (the X.data folder with Data0000, Data0001...), read only.
/// </summary>
internal sealed class Tdu1Source
{
    /// <summary>Path inside the game ("EuroZ/Bnk/Vehicules/300_C.bnk.zc") and how to read it. Sorted by path.</summary>
    public readonly List<(string Path, long Size, Func<byte[]> Read)> Banks = new();

    static string? BnkFolder(string dir) => new[] { Path.Combine(dir, "EuroZ", "Bnk"), Path.Combine(dir, "Euro", "Bnk") }.FirstOrDefault(Directory.Exists);
    public static bool Is(string dir) => Directory.Exists(dir) && (File.Exists(Path.Combine(dir, "Data0000")) || BnkFolder(dir) != null);

    public static Tdu1Source Open(string dir)
    {
        var s = new Tdu1Source();
        if (BnkFolder(dir) is { } bnk)
            foreach (var f in new DirectoryInfo(bnk).EnumerateFiles("*.bnk*", SearchOption.AllDirectories))
                s.Add(Path.GetRelativePath(dir, f.FullName).Replace('\\', '/'), f.Length, () => File.ReadAllBytes(f.FullName));
        else
        {
            var god = new GodPackage(dir);
            foreach (var f in god.Files) s.Add(f.Path, f.Size, () => god.Read(f.Sector, f.Size));
        }
        s.Banks.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
        return s;
    }

    void Add(string path, long size, Func<byte[]> read)
    {
        string l = path.ToLowerInvariant();
        if ((l.EndsWith(".bnk") || l.EndsWith(".bnk.zc")) && !l.Contains("/sound/")) Banks.Add((path, size, () => Unpack(read())));
    }

    /// <summary>.zc = "2E 5A 43 00" (.ZC), u32 size, then { u16 packed size, zlib stream } per 65,400 bytes. Anything else comes back as it is.</summary>
    public static byte[] Unpack(byte[] d)
    {
        if (d.Length < 10 || d[0] != '.' || d[1] != 'Z' || d[2] != 'C') return d;
        var o = new byte[Xmbf.U32(d, 4)];
        for (int p = 8, q = 0; q < o.Length;)
        {
            int n = Xmbf.U16(d, p);
            using var z = new ZLibStream(new MemoryStream(d, p + 2, n), CompressionMode.Decompress);
            int got = z.ReadAtLeast(o.AsSpan(q), Math.Min(65400, o.Length - q), throwOnEndOfStream: false);
            if (got == 0) throw new InvalidDataException(".zc block is empty");
            q += got; p += 2 + n;
        }
        return o;
    }
}

/// <summary>
/// Read-only view of an Xbox 360 "Games on Demand" package: Data0000... = one hash block, then groups of one hash block + 0xCC data
/// blocks of 4 KB; the data blocks put together are a disc image with the usual XDVDFS file system.
/// </summary>
internal sealed class GodPackage
{
    const int Block = 0x1000, Group = 0xCC, PerFile = Group * 0xCB;
    readonly List<SafeFileHandle> parts = new();
    public readonly List<(string Path, uint Sector, int Size)> Files = new();

    public GodPackage(string dataFolder)
    {
        foreach (var f in Directory.GetFiles(dataFolder, "Data*").Order(StringComparer.OrdinalIgnoreCase)) parts.Add(File.OpenHandle(f, options: FileOptions.RandomAccess));
        var h = Read(0x20, 0x800);
        if (!h.AsSpan().StartsWith("MICROSOFT*XBOX*MEDIA"u8)) throw new InvalidDataException("not a Games on Demand package (no disc file system)");
        Walk(BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(0x14)), BinaryPrimitives.ReadInt32LittleEndian(h.AsSpan(0x18)), "", 0);
    }

    public byte[] Read(uint sector, int size)
    {
        var o = new byte[size]; long pos = sector * 0x800L;
        for (int q = 0; q < size;)
        {
            long block = pos / Block; int skip = (int)(pos % Block), part = (int)(block / PerFile);
            int n = (int)Math.Min((Group - block % PerFile % Group) * Block - skip, size - q);   // data blocks of a group are contiguous
            if (part >= parts.Count) throw new EndOfStreamException("the package is cut: a Data file is missing");
            long r = block % PerFile, at = Block * (1 + r / Group + 1 + r) + skip;
            if (RandomAccess.Read(parts[part], o.AsSpan(q, n), at) != n) throw new EndOfStreamException("the package is cut");
            q += n; pos += n;
        }
        return o;
    }

    void Walk(uint sector, int size, string path, int depth)
    {
        if (size <= 0 || depth > 32) return;
        var b = Read(sector, size); var todo = new Stack<int>(); var seen = new HashSet<int>(); todo.Push(0);
        while (todo.Count > 0)
        {
            int o = todo.Pop();
            if (o + 14 > b.Length || !seen.Add(o)) continue;
            int left = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o)), right = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o + 2)), n = b[o + 13];
            if (left == 0xFFFF || o + 14 + n > b.Length) continue;
            if (left != 0) todo.Push(left * 4);
            if (right != 0) todo.Push(right * 4);
            uint at = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o + 4)); int len = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(o + 8));
            string name = path + Encoding.Latin1.GetString(b, o + 14, n);
            if ((b[o + 12] & 0x10) != 0) Walk(at, len, name + "/", depth + 1); else Files.Add((name, at, len));
        }
    }
}
