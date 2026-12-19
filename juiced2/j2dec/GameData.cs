using System.Globalization;
using System.Numerics;

namespace Juiced2;

/// <summary>A part of a car definition: STANDARD / CUSTOM / WIDECOMP slot piece [maker or matching exhaust].</summary>
public sealed record CarPiece(string Slot, string Piece, string Maker, string? Exhaust);
public sealed record WideKit(string Name, List<CarPiece> Pieces);
public sealed record CatalogueItem(string Mesh, string Maker, string Model);

/// <summary>A model of cars\shared.jfs: kind, name, maker and model from the catalogue (Listed), its meshes (a seat has a left and a right one).</summary>
public sealed record SharedPiece(string Kind, string Name, string Maker, string Model, bool Listed, (string name, uint hash)[] Meshes);

/// <summary>cardefs\CarDef_X.txt.</summary>
public sealed class CarDef
{
    public string Id = "", Maker = "", Country = "", Drive = "";
    public readonly Dictionary<string, string> Standard = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<CarPiece> Custom = new();
    public readonly List<WideKit> WideKits = new();
    public readonly List<(string kind, Vector3 rgb)> Colours = new();
    /// <summary>[WheelColour] r g b (0..1).</summary>
    public readonly List<Vector3> WheelColours = new();

    public static CarDef Parse(byte[] b)
    {
        var d = new CarDef();
        foreach (var l in J2Script.Parse(b))
        {
            string S(int i) => i < l.Length ? Convert.ToString(l[i], CultureInfo.InvariantCulture) ?? "" : "";
            switch (S(0).ToUpperInvariant())
            {
                case "[BEGINCAR]": d.Id = S(1); break;
                case "MANUFACTURER": d.Maker = S(1); d.Country = S(2); break;
                case "RWD" or "FWD" or "AWD": d.Drive = S(0); break;
                case "STANDARD": d.Standard[S(1)] = S(2); break;
                case "CUSTOM": d.Custom.Add(new(S(1), S(2), S(3), l.Length > 4 ? S(4) : null)); break;
                case "WIDEKIT": d.WideKits.Add(new(S(1), new())); break;
                case "WIDECOMP": if (d.WideKits.Count > 0) d.WideKits[^1].Pieces.Add(new(S(1), S(2), "", l.Length > 3 ? S(3) : null)); break;
                case "[WHEELCOLOUR]": if (l.Length > 3) d.WheelColours.Add(new Vector3(F(l[1]), F(l[2]), F(l[3])) / 255f); break;
                case "[BEGINCOLOUR]": d.Colours.Add((S(1), default)); break;
                case "BASECOLOUR": if (d.Colours.Count > 0 && l.Length > 3) d.Colours[^1] = (d.Colours[^1].kind, new(F(l[1]), F(l[2]), F(l[3]))); break;
            }
        }
        return d;
        static float F(object o) => Convert.ToSingle(o, CultureInfo.InvariantCulture);
    }
}

/// <summary>The installed game: shared archives (opened once), car list, parts catalogue, factory palette. Read only.</summary>
public sealed class GameData : IDisposable
{
    public string Root { get; }
    public JfsArchive Scripts { get; }
    public JfsArchive Shared { get; }
    public IReadOnlyList<CarDef> Cars { get; }
    public IReadOnlyList<CatalogueItem> Wheels { get; }
    /// <summary>Bought seats: meshes X_FL and X_FR.</summary>
    public IReadOnlyList<CatalogueItem> Seats { get; }
    public IReadOnlyList<CatalogueItem> SteeringWheels { get; }
    /// <summary>The 31 factory colours (CarDef_None.txt).</summary>
    public IReadOnlyList<(string kind, Vector3 rgb)> Palette { get; }
    public IReadOnlyList<Vector3> WheelColours { get; }
    /// <summary>Car definitions listed by the game that cannot be opened, with the reason.</summary>
    public IReadOnlyList<string> Skipped { get; }

    public static bool IsGame(string d) => File.Exists(Path.Combine(d, "scripts.jfshdr")) && File.Exists(Path.Combine(d, "cars", "shared.jfshdr"));

    public GameData(string root)
    {
        Root = root;
        Scripts = new JfsArchive(Path.Combine(root, "scripts"));
        Shared = new JfsArchive(Path.Combine(root, "cars", "shared"));
        var common = Scripts.Read(@"cardefs\CarDef_None.txt") is { } none ? CarDef.Parse(none) : new CarDef();
        Palette = common.Colours; WheelColours = common.WheelColours;
        var cars = new List<CarDef>(); var skipped = new List<string>();
        var index = Scripts.Read(@"cardefs\CarDefs_07.txt") ?? throw new InvalidDataException("scripts.jfs has no cardefs\\CarDefs_07.txt");
        foreach (var l in J2Script.Parse(index))
        {
            if (l.Length < 2 || l[1] is not string file) continue;
            if (Scripts.Read(@"cardefs\" + file) is not { } b) { skipped.Add(file + ": not in scripts.jfs"); continue; }
            var d = CarDef.Parse(b);
            if (!File.Exists(Archive(d.Id) + ".jfshdr")) { skipped.Add(d.Id + ": no archive in cars\\"); continue; }
            cars.Add(d);
        }
        Cars = cars; Skipped = skipped;
        Wheels = ReadCatalogue("WHEEL", ""); Seats = ReadCatalogue("SEAT", "_FL"); SteeringWheels = ReadCatalogue("STWHEEL", "");
    }

    /// <summary>physics\X.txt: the tyre sizes of the front and rear wheels.</summary>
    public (TyreSize? front, TyreSize? rear) Tyres(string car)
    {
        TyreSize? front = null, rear = null; bool back = false;
        if (Scripts.Read(@"physics\" + car + ".txt") is { } b)
            foreach (var l in J2Script.Parse(b))
                if (l.Length > 1 && l[0] is "Location") back = l[1] is "REAR";
                else if (l.Length > 1 && l[0] is "TyreCode" && l[1] is string s) { if (back) rear = TyreSize.Parse(s); else front = TyreSize.Parse(s); }
        return (front ?? rear, rear ?? front);
    }

    public string Archive(string car) => Path.Combine(Root, "cars", car.ToLowerInvariant());

    /// <summary>The aftermarket list: the compiled script with "WHEEL | SEAT | STWHEEL mesh maker model" lines (found by content: hash 0D62E011).</summary>
    List<CatalogueItem> ReadCatalogue(string kind, string suffix)
    {
        var r = new List<CatalogueItem>();
        if (Scripts.Read(0x0D62E011) is not { } b) return r;
        foreach (var l in J2Script.Parse(b))
            if (l.Length >= 4 && l[0] is string k && k == kind && l[1] is string m && Shared.Contains(@"mesh\" + m + suffix + ".d9m"))
                r.Add(new(m, Convert.ToString(l[2], CultureInfo.InvariantCulture)!, Convert.ToString(l[3], CultureInfo.InvariantCulture)!));
        return r;
    }

    IReadOnlyList<SharedPiece>? pieces;
    /// <summary>Everything in cars\shared.jfs that can be looked at on its own: the catalogue, then the models the game ships without
    /// listing them, named after their material. Left out: the blurred copies of the rims and scraps under 100 triangles.</summary>
    public IReadOnlyList<SharedPiece> Pieces => pieces ??= ReadPieces();

    List<SharedPiece> ReadPieces()
    {
        var r = new List<SharedPiece>(); var known = new HashSet<uint>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string kind, string name, string maker, string model, params string[] meshes)
        {
            var list = meshes.Where(m => Shared.Contains(@"mesh\" + m + ".d9m")).Select(m => (m, JfsName.Hash(@"mesh\" + m + ".d9m"))).ToArray();
            foreach (var (_, h) in list) known.Add(h);
            if (list.Length > 0 && names.Add(name)) r.Add(new(kind, name, maker, model, maker.Length > 0, list));
        }
        foreach (var s in Seats) Add("Seats", s.Mesh, s.Maker, s.Model, s.Mesh + "_FL", s.Mesh + "_FR");
        foreach (var s in SteeringWheels) Add("Steering wheels", s.Mesh, s.Maker, s.Model, s.Mesh);
        foreach (var w in Wheels) Add("Wheels", w.Mesh, w.Maker, w.Model, w.Mesh);
        foreach (var h in Shared.Entries.Keys.OrderBy(h => h))
        {
            if (known.Contains(h) || Shared.Read(h) is not { Length: > 64 } b || BitConverter.ToUInt32(b) > 0xFFFFFF) continue;
            J2Mesh m;
            try { m = J2Mesh.Parse(b); } catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException) { continue; }
            int all = m.Subs.Sum(s => s.Indices.Length / 3), blur = m.Subs.Where(s => s.Material.EndsWith("_BLUR", StringComparison.OrdinalIgnoreCase)).Sum(s => s.Indices.Length / 3);
            if (all < 100 || blur > 0 && all < 1000 || m.Subs[0].Material.Contains("_BLUR", StringComparison.OrdinalIgnoreCase)) continue;
            bool complete = m.Subs.Any(s => s.Material.Contains("tyre", StringComparison.OrdinalIgnoreCase));
            string name = (complete ? m.Subs.FirstOrDefault(s => s.Material.StartsWith("OZ_", StringComparison.OrdinalIgnoreCase)) : null)?.Material ?? m.Subs[0].Material;
            if (Shared.Contains(@"mesh\" + name + "_FL.d9m"))
            {
                if (!known.Contains(JfsName.Hash(@"mesh\" + name + "_FL.d9m"))) Add("Seats", name, "", "", name + "_FL", name + "_FR");
                if (known.Contains(h)) continue;
            }
            string kind = complete || name.StartsWith("WHEEL_", StringComparison.OrdinalIgnoreCase) ? "Wheels" : name.Contains("SEAT", StringComparison.OrdinalIgnoreCase) ? "Seats" : "Brakes";
            string n = name; for (int i = 2; !names.Add(n); i++) n = name + "_" + i;
            r.Add(new(kind, n, "", "", false, new[] { (n, h) }));
        }
        return r;
    }

    public void Dispose() { Scripts.Dispose(); Shared.Dispose(); }
}

/// <summary>One car's archive with the shared archive behind it. Parsed files are cached per instance.</summary>
public sealed class CarFiles : IDisposable
{
    readonly JfsArchive own, shared;
    readonly Dictionary<string, J2Mesh?> meshes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, J2Material?> materials = new(StringComparer.OrdinalIgnoreCase);
    public readonly SortedSet<string> Missing = new(StringComparer.OrdinalIgnoreCase);

    public CarFiles(GameData g, string car) { shared = g.Shared; own = new JfsArchive(g.Archive(car)); }
    /// <summary>The shared archive alone.</summary>
    public CarFiles(GameData g) { shared = own = g.Shared; }

    byte[]? Read(string p) => own.Read(p) ?? shared.Read(p);
    public bool HasMesh(string n) => own.Contains(@"mesh\" + n + ".d9m") || shared.Contains(@"mesh\" + n + ".d9m");
    public J2Node? Hierarchy(string n) => Read(@"models\" + n + ".boh") is { } b ? J2Node.Parse(b) : null;
    public TyreProfile? Profile => (own.Read(TyreProfile.Hash) ?? shared.Read(TyreProfile.Hash)) is { } b ? TyreProfile.Parse(b) : null;
    public J2Mesh? Mesh(uint hash)
    {
        if (byHash.TryGetValue(hash, out var m)) return m;
        if ((own.Read(hash) ?? shared.Read(hash)) is { } b) Sides.Separate(m = J2Mesh.Parse(b));
        return byHash[hash] = m;
    }
    readonly Dictionary<uint, J2Mesh?> byHash = new();

    public J2Mesh? Mesh(string n)
    {
        if (meshes.TryGetValue(n, out var m)) return m;
        if (Read(@"mesh\" + n + ".d9m") is { } b) Sides.Separate(m = J2Mesh.Parse(b)); else Missing.Add("mesh " + n);
        return meshes[n] = m;
    }

    public J2Material? Material(string n)
    {
        if (materials.TryGetValue(n, out var m)) return m;
        if (Read(@"mesh\mats\" + n + ".pmd") is { } b) m = J2Material.Parse(b); else Missing.Add("material " + n);
        return materials[n] = m;
    }

    public J2Texture? Texture(string n)
    {
        if (Read(@"textures\" + n + ".ddt") is { } b) return J2Texture.Parse(b);
        Missing.Add("texture " + n); return null;
    }

    public void Dispose() { if (own != shared) own.Dispose(); }
}
