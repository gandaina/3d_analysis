using System.Globalization;
using System.Numerics;

namespace Juiced2;

/// <summary>A part of a car definition: STANDARD / CUSTOM / WIDECOMP slot piece [maker or matching exhaust].</summary>
public sealed record CarPiece(string Slot, string Piece, string Maker, string? Exhaust);
public sealed record WideKit(string Name, List<CarPiece> Pieces);
public sealed record CatalogueItem(string Mesh, string Maker, string Model);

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
        Wheels = ReadWheels();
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

    /// <summary>The aftermarket list: the compiled script with "WHEEL mesh maker model" lines (found by content: hash 0D62E011).</summary>
    List<CatalogueItem> ReadWheels()
    {
        var r = new List<CatalogueItem>();
        if (Scripts.Read(0x0D62E011) is not { } b) return r;
        foreach (var l in J2Script.Parse(b))
            if (l.Length >= 4 && l[0] is "WHEEL" && l[1] is string m && Shared.Contains(@"mesh\" + m + ".d9m"))
                r.Add(new(m, Convert.ToString(l[2], CultureInfo.InvariantCulture)!, Convert.ToString(l[3], CultureInfo.InvariantCulture)!));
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

    byte[]? Read(string p) => own.Read(p) ?? shared.Read(p);
    public bool HasMesh(string n) => own.Contains(@"mesh\" + n + ".d9m") || shared.Contains(@"mesh\" + n + ".d9m");
    public J2Node? Hierarchy(string n) => Read(@"models\" + n + ".boh") is { } b ? J2Node.Parse(b) : null;
    public TyreProfile? Profile => (own.Read(TyreProfile.Hash) ?? shared.Read(TyreProfile.Hash)) is { } b ? TyreProfile.Parse(b) : null;
    public J2Mesh? Mesh(uint hash) => byHash.TryGetValue(hash, out var m) ? m : byHash[hash] = (own.Read(hash) ?? shared.Read(hash)) is { } b ? J2Mesh.Parse(b) : null;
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

    public void Dispose() => own.Dispose();
}
