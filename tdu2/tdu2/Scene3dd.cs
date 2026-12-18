using System.Numerics;

namespace Tdu2;

internal sealed class SceneNode
{
    public int HieOffset, InsOffset, ParentHie;
    public uint HieFlags;
    public string InsName = "", ObjName = "";
    public ulong ObjKey;                 // raw 8-byte name of the object (matches the .3dg HASH)
    public readonly List<ulong> MatKeys = new();   // MBNK: one material key per prim of the object (.2dm HASH key)
    public readonly List<string> MatNames = new();
    public Matrix4x4 Local, World;
    public SceneNode? Parent;
    public readonly List<SceneNode> Children = new();
}

/// <summary>
/// .3dd (Xbox 360): MBNA { MBNK }, OBJA { HASH, OBJ. }, INSA { HASH, INS. }, HIEA { HASH, HIE. }, REAL (pointer table).
/// INS. payload: 4x4 float matrix (row vectors, translation in row 3), +0x40 0, +0x44 MBNK ptr, +0x48 -1,
/// +0x4C CDCD0001, +0x50 ptr to the OBJA HASH entry of its object. Pointers are file offsets.
/// HIE. payload: +0x00 0, +0x04 INS offset, +0x08 flags, +0x0C parent HIE offset (0 = root).
/// INSA/HIEA HASH share the instance names.
/// </summary>
internal sealed class Scene3dd
{
    public RealFile File = null!;
    public readonly List<SceneNode> Nodes = new();
    public readonly List<string> Warnings = new();

    public static Scene3dd Load(byte[] data)
    {
        var s = new Scene3dd { File = RealFile.Load(data) };
        var d = data;
        var insNames = new Dictionary<int, string>();
        var insa = s.File.Chunks.FirstOrDefault(c => c.Tag == "INSA");
        var hiea = s.File.Chunks.FirstOrDefault(c => c.Tag == "HIEA");
        if (insa?.Find("HASH") is { } ih)
            for (int p = ih.Offset + 16; p + 16 <= ih.Offset + ih.Size; p += 16) insNames[(int)Xmbf.U32(d, p + 8)] = RealFile.Name8(d, p);

        // nodes from HIE. records; files without HIEA (rims) = one root node per INS.
        var recs = hiea != null
            ? hiea.All("HIE.").Select(h => (Hie: h.Offset, Ins: (int)Xmbf.U32(d, h.Offset + 20), Flags: Xmbf.U32(d, h.Offset + 24), Parent: (int)Xmbf.U32(d, h.Offset + 28))).ToList()
            : (insa?.All("INS.") ?? Enumerable.Empty<RealChunk>()).Select(c => (Hie: 0, Ins: c.Offset, Flags: 0u, Parent: 0)).ToList();
        var byHie = new Dictionary<int, SceneNode>();
        foreach (var r in recs)
        {
            var n = new SceneNode { HieOffset = r.Hie, InsOffset = r.Ins, HieFlags = r.Flags, ParentHie = r.Parent };
            if (RealFile.Tag4(d, n.InsOffset) != "INS.") { s.Warnings.Add($"HIE @{r.Hie:X} -> {n.InsOffset:X} not INS."); continue; }
            int q = n.InsOffset + 16;
            var m = new float[16];
            for (int i = 0; i < 16; i++) m[i] = BitConverter.Int32BitsToSingle((int)Xmbf.U32(d, q + i * 4));
            n.Local = new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
            n.InsName = insNames.TryGetValue(n.InsOffset, out var nm) ? nm : $"ins_{n.InsOffset:X}";
            int objHash = (int)Xmbf.U32(d, q + 0x50);
            if (objHash > 0 && objHash + 16 <= d.Length)
            {
                n.ObjName = RealFile.Name8(d, objHash);
                n.ObjKey = Xmbf.U64(d, objHash);
            }
            int mb = (int)Xmbf.U32(d, q + 0x44);
            if (mb > 0 && mb + 16 <= d.Length && RealFile.Tag4(d, mb) == "MBNK")
                for (int e = mb + 16; e + 16 <= mb + (int)Xmbf.U32(d, mb + 8); e += 16) { n.MatKeys.Add(Xmbf.U64(d, e)); n.MatNames.Add(RealFile.Name8(d, e)); }
            if (r.Hie != 0) byHie[r.Hie] = n;
            s.Nodes.Add(n);
        }
        foreach (var n in s.Nodes)
            if (n.ParentHie != 0)
            {
                if (byHie.TryGetValue(n.ParentHie, out var par)) { n.Parent = par; par.Children.Add(n); }
                else s.Warnings.Add($"HIE @{n.HieOffset:X} parent {n.ParentHie:X} missing");
            }
        foreach (var n in s.Nodes) n.World = WorldOf(n);
        return s;
    }

    static Matrix4x4 WorldOf(SceneNode n)
    {
        var m = n.Local;
        for (var p = n.Parent; p != null; p = p.Parent) m *= p.Local;
        return m;
    }

    public void Dump(TextWriter w)
    {
        void Rec(SceneNode n, string ind)
        {
            var t = n.World.Translation;
            var l = n.Local;
            w.WriteLine($"{ind}{n.InsName,-10} obj {(n.ObjName == "" ? "-" : n.ObjName),-10} flags {n.HieFlags:X8} world ({t.X:F3}, {t.Y:F3}, {t.Z:F3}) scale ({new System.Numerics.Vector3(l.M11, l.M12, l.M13).Length():F3}, {new System.Numerics.Vector3(l.M21, l.M22, l.M23).Length():F3}, {new System.Numerics.Vector3(l.M31, l.M32, l.M33).Length():F3}) det {n.World.GetDeterminant():F2} row0 ({n.World.M11:F2},{n.World.M12:F2},{n.World.M13:F2})");
            foreach (var c in n.Children) Rec(c, ind + "  ");
        }
        foreach (var r in Nodes.Where(n => n.Parent == null)) Rec(r, "");
        foreach (var x in Warnings) w.WriteLine("WARN " + x);
    }
}
