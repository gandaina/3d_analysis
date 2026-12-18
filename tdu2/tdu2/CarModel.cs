using System.Numerics;

namespace Tdu2;

internal sealed class PlacedMesh
{
    public string Name = "";          // instance name
    public string Path = "";          // node path for hierarchy
    public Geom Geom = null!;
    public Matrix4x4 World;
    public int Lod;                   // 0 high, 1 medium, 2 low, -1 helper
    public List<ulong> MatKeys = new();
    public CarLook Look = null!;
    public string Source = "body";    // body, rim, tire

    public Material? MaterialOf(int primIndex)
    {
        if (Look.Mats == null) return null;
        int mi = Geom.Prims[primIndex].Material;
        return mi >= 0 && mi < MatKeys.Count ? Look.Mats.ByKey.GetValueOrDefault(MatKeys[mi]) : null;
    }
}

/// <summary>A .3dg + .3dd pair placed in the world (+ optional rims and tyres from their own files).</summary>
internal sealed class CarModel
{
    public Geo3dg Geo = null!;
    public Scene3dd Scene = null!;
    public readonly List<PlacedMesh> Meshes = new();
    public readonly List<string> Warnings = new();
    public string RimName = "", TireName = "";

    public static CarModel Load(string path3dg) =>
        Load(File.ReadAllBytes(path3dg), File.ReadAllBytes(System.IO.Path.ChangeExtension(path3dg, ".3dd")), CarLook.For(path3dg));

    public static CarModel Load(byte[] g3dg, byte[] d3dd, CarLook look)
    {
        var m = new CarModel { Geo = Geo3dg.Load(g3dg), Scene = Scene3dd.Load(d3dd) };
        m.Place(m.Geo, m.Scene, look, Matrix4x4.Identity, "body", null, n => true);
        return m;
    }

    static Dictionary<ulong, Geom> GeomsByKey(Geo3dg geo)
    {
        var byKey = new Dictionary<ulong, Geom>();
        var gd = geo.File.D;
        var hash = geo.File.Chunks.First(c => c.Tag == "GEOA").Find("HASH");
        if (hash == null) return byKey;
        for (int p = hash.Offset + 16; p + 16 <= hash.Offset + hash.Size; p += 16)
        {
            int off = (int)Xmbf.U32(gd, p + 8);
            if (geo.Geoms.FirstOrDefault(x => x.Offset == off) is { } g) byKey[Xmbf.U64(gd, p)] = g;
        }
        return byKey;
    }

    /// <summary>Every scene node that points to a geometry object of <paramref name="geo"/>, placed by node world * parent.</summary>
    void Place(Geo3dg geo, Scene3dd scene, CarLook look, Matrix4x4 parent, string source, string? pathPrefix, Func<SceneNode, bool> take)
    {
        var byKey = GeomsByKey(geo);
        foreach (var n in scene.Nodes)
        {
            if (n.ObjKey == 0 || !take(n)) continue;
            if (!byKey.TryGetValue(n.ObjKey, out var g)) { Warnings.Add($"{n.InsName}: object {n.ObjName} not in 3dg"); continue; }
            var names = new List<string>();
            for (var q = n; q != null; q = q.Parent) names.Insert(0, q.InsName);
            Meshes.Add(new PlacedMesh
            {
                Name = n.InsName, Geom = g, World = n.World * parent, Lod = LodOf(n, g), MatKeys = n.MatKeys, Look = look, Source = source,
                Path = (pathPrefix != null ? pathPrefix + "/" : "") + string.Join("/", names),
            });
        }
    }

    /// <summary>LOD from the branch: BODY_MR subtree = 1, BODY_LR subtree = 2, position-only boxes = -1.</summary>
    static int LodOf(SceneNode n, Geom g)
    {
        if (g.Prims.All(p => p.IsHelper)) return -1;
        for (var q = n; q != null; q = q.Parent)
        {
            if (q.InsName.StartsWith("WLR_") && g.Prims.Any(p => p.V1)) return 2;   // TDU1: flat wheel of the far model
            if (q.InsName.EndsWith("_MR")) return 1;
            if (q.InsName.EndsWith("_LR") && q.InsName.StartsWith("BODY")) return 2;
        }
        return 0;
    }

    /// <summary>
    /// Rims (vehicules/rim/&lt;make&gt;/&lt;car&gt;_f_NN) on the RIM_xx nodes and tyres (common tire.3dg, object T_&lt;inch&gt;P
    /// picked from the rim size: rim radius x node scale) on the TIRE nodes.
    /// </summary>
    public void AddWheels(Geo3dg rimGeo, Scene3dd rimScene, CarLook rimLook, string rimName, Geo3dg? tireGeo, Scene3dd? tireScene, CarLook? tireLook)
    {
        RimName = rimName;
        var rimNodes = Scene.Nodes.Where(n => n.InsName.Contains("RIM_") && n.ObjKey == 0).ToList();
        foreach (var rn in rimNodes)
            Place(rimGeo, rimScene, rimLook, rn.World, "rim", rn.InsName, n => true);
        if (tireGeo == null || tireScene == null || tireLook == null || rimNodes.Count == 0) return;
        var allY = rimGeo.Geoms.SelectMany(g => g.Prims).SelectMany(p => Enumerable.Range(0, p.Pos.Length / 3).Select(i => MathF.Abs(p.Pos[i * 3 + 1]))).DefaultIfEmpty(0.2f);
        float rimR = allY.Max() * new Vector3(rimNodes[0].Local.M21, rimNodes[0].Local.M22, rimNodes[0].Local.M23).Length();
        int inch = (int)MathF.Round(rimR * 2 / 0.0254f);
        var byKey = GeomsByKey(tireGeo);
        var tireNode = tireScene.Nodes.Where(n => n.ObjKey != 0 && byKey.ContainsKey(n.ObjKey))
            .OrderBy(n => Math.Abs(InchOf(n.InsName) - inch)).ThenBy(n => n.InsName.Length).FirstOrDefault();
        if (tireNode == null) return;
        TireName = tireNode.InsName;
        foreach (var tn in Scene.Nodes.Where(n => n.InsName.Contains("TIRE_") && n.ObjKey == 0))
            Place(tireGeo, tireScene, tireLook, tn.World, "tire", tn.InsName, n => n == tireNode);
    }

    static int InchOf(string name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(name, @"T_(\d+)");
        return m.Success ? int.Parse(m.Groups[1].Value) : 999;
    }

    public static Vector3 Transform(float x, float y, float z, Matrix4x4 m) => Vector3.Transform(new Vector3(x, y, z), m);
}

/// <summary>A texture found for a material slot: display name + lazy bytes of the .2db.</summary>
internal sealed record TexRef(string Name, string Path, Func<byte[]> Load);

/// <summary>Materials (.2dm) of a model + a resolver from texture key (name8) to a .2db.</summary>
internal sealed class CarLook
{
    public Mat2dm? Mats;
    public Func<ulong, TexRef?> Resolve = _ => null;
    readonly Dictionary<ulong, TexRef?> resolved = new();

    /// <summary>Loose files: .2dm next to the .3dg, textures = every .2db below the model folder (+ extra folders).</summary>
    public static CarLook For(string path3dg, IEnumerable<string>? extraTexDirs = null)
    {
        var l = new CarLook();
        string p2dm = System.IO.Path.ChangeExtension(path3dg, ".2dm");
        if (File.Exists(p2dm)) l.Mats = Mat2dm.Load(File.ReadAllBytes(p2dm));
        var files = new Dictionary<ulong, string>();
        var dirs = new List<string> { System.IO.Path.GetDirectoryName(path3dg)! };
        if (extraTexDirs != null) dirs.AddRange(extraTexDirs);
        foreach (var dir in dirs.Where(Directory.Exists))
            foreach (var f in Directory.GetFiles(dir, "*.2db", SearchOption.AllDirectories))
            {
                var b = new byte[0x28];
                using (var s = File.OpenRead(f)) s.ReadExactly(b);
                files.TryAdd(Xmbf.U64(b, 0x20), f);
            }
        l.Resolve = k => files.TryGetValue(k, out var f) ? new TexRef(System.IO.Path.GetFileNameWithoutExtension(f), f, () => File.ReadAllBytes(f)) : null;
        return l;
    }

    /// <summary>From the game index: textures nearest to the model's folder.</summary>
    public static CarLook For(GameIndex gi, GameEntry model3dg)
    {
        var l = new CarLook();
        if (gi.Sibling(model3dg, ".2dm") is { } m) l.Mats = Mat2dm.Load(gi.Read(m));
        string folder = model3dg.Folder;
        l.Resolve = k => gi.NearestTexture(k, folder) is { } e ? new TexRef(System.IO.Path.GetFileNameWithoutExtension(e.Short), e.Short, () => gi.Read(e)) : null;
        return l;
    }

    public TexRef? Texture(ulong key)
    {
        if (key == 0) return null;
        lock (resolved)
        {
            if (!resolved.TryGetValue(key, out var r)) resolved[key] = r = Resolve(key);
            return r;
        }
    }

    public TexRef? Diffuse(Material? m) => m?.Diffuse is { } s ? Texture(s.TexKey) : null;
}

/// <summary>Opens car models from the game index: body + rims + tyres.</summary>
internal static class CarLoader
{
    /// <summary>Rim models of a car: vehicules/rim/&lt;make&gt;/&lt;car&gt;_f_NN (stock = _01).</summary>
    public static List<GameEntry> Rims(GameIndex gi, GameEntry car3dg)
    {
        var parts = car3dg.Short.Split('/');   // euro/vehicules/cars/<make>/<car>/<car>.3dg
        int i = Array.FindIndex(parts, x => x is "cars" or "bikes");
        if (i < 0 || i + 2 >= parts.Length) return new();
        string prefix = string.Join("/", parts.Take(i)) + $"/rim/{parts[i + 1]}/{parts[i + 2]}_";
        var own = gi.Models().Where(e => e.Short.StartsWith(prefix)).OrderBy(e => e.Short).ToList();
        if (own.Count > 0 || !gi.IsTdu1) return own;
        // TDU1 names some rims after the family or the tuner: the pairing is in the game's database (not read), so offer the make's
        string make = string.Join("/", parts.Take(i)) + $"/rim/{parts[i + 1]}/";
        return gi.Models().Where(e => e.Short.StartsWith(make)).OrderBy(e => e.Short).ToList();
    }

    public static CarModel Open(GameIndex gi, GameEntry car3dg, GameEntry? rim = null, bool wheels = true)
    {
        var look = CarLook.For(gi, car3dg);
        var cm = CarModel.Load(gi.Read(car3dg), gi.Read(gi.Sibling(car3dg, ".3dd") ?? throw new InvalidDataException("no .3dd")), look);
        if (!wheels) return cm;
        rim ??= Rims(gi, car3dg).FirstOrDefault();
        if (rim != null && gi.Sibling(rim, ".3dd") is { } rd)
        {
            var tire = gi.Models().FirstOrDefault(e => e.Short.EndsWith(gi.IsTdu1 ? "vehicules/tire/tire.3dg" : "vehicules/common/common_maps/tire.3dg"));
            Geo3dg? tg = null; Scene3dd? ts = null; CarLook? tl = null;
            if (tire != null && gi.Sibling(tire, ".3dd") is { } td) { tg = Geo3dg.Load(gi.Read(tire)); ts = Scene3dd.Load(gi.Read(td)); tl = CarLook.For(gi, tire); }
            cm.AddWheels(Geo3dg.Load(gi.Read(rim)), Scene3dd.Load(gi.Read(rd)), CarLook.For(gi, rim), System.IO.Path.GetFileNameWithoutExtension(rim.Short), tg, ts, tl);
        }
        return cm;
    }
}
