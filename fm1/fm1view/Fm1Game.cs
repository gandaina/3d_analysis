using Analysis3D;

namespace Fm1View;

/// <summary>
/// Forza Motorsport (2005, original Xbox) on the common base. Data folder = the game's media\cabs (car_*.cab, Mega.ca2,
/// MegaXPR.ca2), read straight from the archives (nothing is extracted).
/// <list type="bullet">
/// <item>Cars: every .cab that holds a cars\&lt;car&gt;\car.carbin (one car per car_*.cab); its livery0hi atlas and
/// livery&lt;n&gt;.livery paints are in the same archive.</item>
/// <item>Wheels: every .carbin of Mega.ca2 (tires\art\&lt;style&gt;\tire.carbin and tires\art\rotors.carbin) plus the
/// tire.carbin files inside a few car archives. Their textures (tires\art\&lt;style&gt;\*.xpr) are in MegaXPR.ca2.</item>
/// </list>
/// This is what the old fm1studio showed when it imported a car .cab or Mega.ca2. The car -> stock wheel link is in the
/// undecoded forzadb\cardb\*.dat (fm1_names.md, open point 1), so wheels are not placed on the cars.
/// </summary>
sealed class Fm1Game : IGame
{
    public const string Cars = "Cars", Wheels = "Wheels";
    const string MegaModels = "Mega.ca2", MegaTextures = "MegaXPR.ca2";

    public string ToolName => "fm1view";
    public string WindowTitle => "FM1 Viewer (Xbox)";
    public string DataFolderHint => "FM1 data folder: the extracted game's media\\cabs (car_*.cab, Mega.ca2, MegaXPR.ca2)";
    public string? DefaultDataFolder => @"F:\Xenia\Games\FM1_Extracted\media\cabs";   // the old fm1studio's import folder

    static bool IsCabs(string d) => Directory.Exists(d) && (File.Exists(Path.Combine(d, MegaModels)) || Directory.EnumerateFiles(d, "car_*.cab").Any());

    public string? ResolveDataFolder(string picked, out string message)
    {
        message = "";
        string full = Path.GetFullPath(picked).TrimEnd('\\', '/');
        if (IsCabs(full)) return full;
        foreach (var sub in new[] { "cabs", Path.Combine("media", "cabs") })
            if (IsCabs(Path.Combine(full, sub))) return Path.Combine(full, sub);
        message = $"No car_*.cab / Mega.ca2 in {full}: pick the extracted FM1 game folder or its media\\cabs.";
        return null;
    }

    // ---- archives shared by the cars of one data folder (read-only after loading: safe for the export worker) ----

    readonly object gate = new();
    readonly Dictionary<string, Lazy<Fm1Cab?>> shared = new(StringComparer.OrdinalIgnoreCase);

    internal Fm1Cab? Shared(string dataFolder, string file)
    {
        string path = Path.Combine(dataFolder, file);
        Lazy<Fm1Cab?> l;
        lock (gate)
            if (!shared.TryGetValue(path, out l!))
                shared[path] = l = new Lazy<Fm1Cab?>(() => File.Exists(path) ? Fm1Cab.Load(path) : null, LazyThreadSafetyMode.ExecutionAndPublication);
        return l.Value;
    }

    // ---- car list ----

    // CarEntry.Id = "<archive file>|<path inside>" for archive models, or the file path of a loose .carbin.
    internal static string ArchiveId(string archive, string inner) => archive + "|" + inner;

    public IReadOnlyList<CarEntry> ListCars(string dataFolder)
    {
        var cars = new List<CarEntry>();
        var wheels = new List<CarEntry>();
        foreach (var cab in Directory.GetFiles(dataFolder, "*.cab").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            List<string> paths;
            try { paths = Fm1CabIndex.Paths(cab); } catch { continue; }
            foreach (var p in paths.Where(IsCarbin))
            {
                var e = Entry(ArchiveId(cab, p), p, Path.GetFileName(cab));
                (e.Group == Cars ? cars : wheels).Add(e);
            }
        }
        var mega = Shared(dataFolder, MegaModels);
        if (mega != null)
            foreach (var en in mega.Entries.Select(mega.FullPath).Where(IsCarbin).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                wheels.Add(Entry(ArchiveId(Path.Combine(dataFolder, MegaModels), en), en, MegaModels));
        return Unique(cars.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Concat(wheels.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)));
    }

    static bool IsCarbin(string p) => p.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase);

    static bool IsCarModel(string inner) => Path.GetFileName(inner).Equals("car.carbin", StringComparison.OrdinalIgnoreCase);

    // Names come from the archive paths: cars\abflugsupra\car.carbin -> "abflugsupra"; tires\art\abflugsupra\tire.carbin
    // -> "abflugsupra_tire"; tires\art\rotors.carbin -> "rotors"; cars\gto\tire.carbin (inside car_gto.cab) ->
    // "cars_gto_tire" (the full path: Mega.ca2 also has tires\art\gto\tire.carbin = "gto_tire").
    internal static string ModelName(string inner)
    {
        string p = inner.Replace('/', '\\');
        if (IsCarModel(p)) return Path.GetFileName(Path.GetDirectoryName(p)) is { Length: > 0 } car ? car : "car";
        const string prefix = "tires\\art\\";
        if (p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) p = p[prefix.Length..];
        return Path.ChangeExtension(p, null)!.Replace('\\', '_');
    }

    // ICar.Name must be unique (export folders): a repeated name gets _2, _3... (none in the retail data).
    static List<CarEntry> Unique(IEnumerable<CarEntry> list)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var r = new List<CarEntry>();
        foreach (var e in list)
        {
            seen[e.Name] = seen.TryGetValue(e.Name, out int n) ? n + 1 : 1;
            r.Add(seen[e.Name] == 1 ? e : e with { Name = e.Name + "_" + seen[e.Name] });
        }
        return r;
    }

    static CarEntry Entry(string id, string inner, string source) =>
        new(id, ModelName(inner), IsCarModel(inner) ? Cars : Wheels, source + " " + inner);

    public ICar OpenCar(string dataFolder, CarEntry entry)
    {
        int bar = entry.Id.IndexOf('|');
        if (bar < 0)
        {
            // Loose .carbin: the livery files are looked up next to it (liveries\standard\...), as fm1studio did.
            string file = entry.Id, dir = Path.GetDirectoryName(Path.GetFullPath(file))!;
            return new Fm1CarModel(entry.Name, file, File.ReadAllBytes(file), IsCarModel(file),
                rel => File.Exists(Path.Combine(dir, rel)) ? File.ReadAllBytes(Path.Combine(dir, rel)) : null,
                LooseTextures(dir));
        }
        string archive = entry.Id[..bar], inner = entry.Id[(bar + 1)..];
        bool isMega = Path.GetFileName(archive).Equals(MegaModels, StringComparison.OrdinalIgnoreCase);
        var cab = isMega ? Shared(Path.GetDirectoryName(archive)!, MegaModels) : Fm1Cab.Load(archive);
        if (cab == null) throw new FileNotFoundException("archive not found: " + archive);
        var index = cab.Entries.ToDictionary(e => cab.FullPath(e), StringComparer.OrdinalIgnoreCase);
        if (!index.TryGetValue(inner, out var me)) throw new FileNotFoundException($"{inner} is not in {archive}");
        string folder = Path.GetDirectoryName(inner) ?? "";
        Func<string, byte[]?> near = rel => index.TryGetValue(Path.Combine(folder, rel), out var e) ? cab.Payload(e) : null;

        // Textures tab: the .xpr files of the car's own folder (car archive), or of the wheel's folder in MegaXPR.ca2.
        var tex = new List<Fm1CarModel.XprSource>();
        if (!isMega)
            tex.AddRange(cab.Entries.Where(e => e.Path.EndsWith(".xpr", StringComparison.OrdinalIgnoreCase))
                .Select(e => new Fm1CarModel.XprSource(cab.FullPath(e), Path.GetFileName(archive), () => cab.Payload(e))));
        if (!IsCarModel(inner) && Shared(Path.GetDirectoryName(archive)!, MegaTextures) is { } xpr)
        {
            string wf = folder + "\\";
            tex.AddRange(xpr.Entries.Where(e => xpr.FullPath(e).StartsWith(wf, StringComparison.OrdinalIgnoreCase)
                    && xpr.FullPath(e).IndexOf('\\', wf.Length) < 0 && e.Path.EndsWith(".xpr", StringComparison.OrdinalIgnoreCase))
                .Select(e => new Fm1CarModel.XprSource(xpr.FullPath(e), MegaTextures, () => xpr.Payload(e))));
        }
        return new Fm1CarModel(entry.Name, archive + " " + inner, cab.Payload(me), IsCarModel(inner), near, tex);
    }

    static List<Fm1CarModel.XprSource> LooseTextures(string dir) =>
        Directory.EnumerateFiles(dir, "*.xpr", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .Select(f => new Fm1CarModel.XprSource(Path.GetRelativePath(dir, f), dir, () => File.ReadAllBytes(f))).ToList();

    // File > Open file / drag-drop: a car archive (its car.carbin) or a loose .carbin, as fm1studio's File > Import.
    public string? OpenFileFilter => "FM1 car archive or model (*.cab, *.carbin)|*.cab;*.carbin|All files|*.*";

    public CarEntry? EntryForFile(string path)
    {
        if (!File.Exists(path)) return null;
        string full = Path.GetFullPath(path);
        if (full.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase))
        {
            string inner = Path.GetFileName(Path.GetDirectoryName(full)) + "\\" + Path.GetFileName(full);
            return new CarEntry(full, ModelName(inner), IsCarModel(full) ? Cars : Wheels, full);
        }
        if (full.EndsWith(".cab", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var paths = Fm1CabIndex.Paths(full).Where(IsCarbin).ToList();
                string? inner = paths.FirstOrDefault(IsCarModel) ?? paths.FirstOrDefault();
                return inner == null ? null : Entry(ArchiveId(full, inner), inner, Path.GetFileName(full));
            }
            catch { return null; }
        }
        return null;
    }
}
