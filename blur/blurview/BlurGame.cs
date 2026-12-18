using Analysis3D;
using BlurViewer;

namespace BlurView;

/// <summary>
/// BLUR (Xbox 360) on the common base. Data folder = the extracted game (the one holding cache\root.pak). The cars are
/// the PAK2 entries \models\vehicles\&lt;car&gt;.model (top folder only: \models\vehicles\wheels\ holds the rim models,
/// same names), as the old StudioForm listed them. A car is extracted once to cache\models beside the exe (old
/// behaviour; the PAK is never written), its rim model to cache\models\wheels.
/// </summary>
sealed class BlurGame : IGame
{
    const string VehicleFolder = @"\models\vehicles\";

    /// <summary>The decoder shares static caches (CarMaterials coverage/seam maps, the xcompress context): the window
    /// and the "Export every car" worker go through this lock for extract, open and LOD decode.</summary>
    internal static readonly object DecodeLock = new();

    readonly Dictionary<string, Pak2Archive> paks = new(StringComparer.OrdinalIgnoreCase);

    public string ToolName => "blurview";
    public string WindowTitle => "BLUR Viewer (Xbox 360)";
    public string DataFolderHint => "BLUR data folder: the extracted game that holds cache\\root.pak (e.g. X360Ext\\Blur_Extracted)";
    public string? DefaultDataFolder => @"E:\DEV\X360Ext\Blur_Extracted";

    static string PakPath(string folder) => Path.Combine(folder, "cache", "root.pak");

    public string? ResolveDataFolder(string picked, out string message)
    {
        message = "";
        string full = Path.GetFullPath(picked).TrimEnd('\\', '/');
        if (File.Exists(PakPath(full))) return full;
        if (Path.GetFileName(full).Equals("cache", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(full, "root.pak")) && Path.GetDirectoryName(full) is { } up) return up;
        foreach (var sub in new[] { "Blur_Extracted", Path.Combine("X360Ext", "Blur_Extracted") })
            if (File.Exists(PakPath(Path.Combine(full, sub)))) return Path.Combine(full, sub);
        message = $"No cache\\root.pak in {full}: pick the extracted BLUR folder (the one that holds cache\\root.pak).";
        return null;
    }

    Pak2Archive Pak(string dataFolder)
    {
        lock (DecodeLock)
        {
            if (!paks.TryGetValue(dataFolder, out var pak)) paks[dataFolder] = pak = new Pak2Archive(PakPath(dataFolder));
            return pak;
        }
    }

    static string CarName(Pak2Entry e) => Path.GetFileNameWithoutExtension(e.Name.Replace('\\', '/'));

    static bool IsCar(Pak2Entry e) => e.DataOffset >= 0 && e.Name.EndsWith(".model", StringComparison.OrdinalIgnoreCase)
        && e.Name.Contains(VehicleFolder, StringComparison.OrdinalIgnoreCase)
        && e.Name.LastIndexOf('\\') == e.Name.IndexOf(VehicleFolder, StringComparison.OrdinalIgnoreCase) + VehicleFolder.Length - 1;

    public IReadOnlyList<CarEntry> ListCars(string dataFolder) =>
        Pak(dataFolder).Entries.Where(IsCar).OrderBy(CarName, StringComparer.OrdinalIgnoreCase)
            .Select(e => new CarEntry(e.Name, CarName(e), "", e.Name)).ToList();

    static string CacheDir => Path.Combine(AppContext.BaseDirectory, "cache", "models");

    public ICar OpenCar(string dataFolder, CarEntry entry)
    {
        if (entry.Id.StartsWith("file:", StringComparison.Ordinal)) return new BlurCar(entry.Id[5..], entry.Name);
        var pak = Pak(dataFolder);
        string model;
        lock (DecodeLock)
        {
            var e = pak.Entries.FirstOrDefault(x => x.Name.Equals(entry.Id, StringComparison.OrdinalIgnoreCase))
                ?? throw new FileNotFoundException("Car not in root.pak: " + entry.Id);
            string name = CarName(e);
            // the model is extracted once into cache\models (beside the exe), then read from there (old StudioForm)
            model = Path.Combine(CacheDir, name + ".model");
            if (!File.Exists(model) || new FileInfo(model).Length != e.Size)
            {
                Directory.CreateDirectory(CacheDir);
                File.WriteAllBytes(model, pak.Extract(e));
            }
            // rims: a separate model in \models\vehicles\wheels\ (longest common name prefix), extracted beside it
            var wheels = pak.Entries.Where(x => x.DataOffset >= 0 && x.Name.StartsWith(VehicleFolder + "wheels\\", StringComparison.OrdinalIgnoreCase)
                && x.Name.EndsWith(".model", StringComparison.OrdinalIgnoreCase)).ToList();
            string? wheelName = BlurGeometry.WheelModelName(name, wheels.Select(CarName));
            if (wheelName != null)
            {
                var we = wheels.First(x => CarName(x).Equals(wheelName, StringComparison.OrdinalIgnoreCase));
                string wm = Path.Combine(CacheDir, "wheels", wheelName + ".model");
                if (!File.Exists(wm) || new FileInfo(wm).Length != we.Size) { Directory.CreateDirectory(Path.GetDirectoryName(wm)!); File.WriteAllBytes(wm, pak.Extract(we)); }
            }
        }
        return new BlurCar(model, entry.Name);
    }

    // A loose .model file (with its rims in a "wheels" folder beside it, as --pak-extract writes them) can be opened too.
    public string? OpenFileFilter => "BLUR model (*.model)|*.model|All files|*.*";

    public CarEntry? EntryForFile(string path) =>
        File.Exists(path) && path.EndsWith(".model", StringComparison.OrdinalIgnoreCase)
            ? new CarEntry("file:" + Path.GetFullPath(path), Path.GetFileNameWithoutExtension(path), "", path) : null;
}
