using Analysis3D;

namespace EnthView;

/// <summary>
/// Enthusia Professional Racing (PS2) on the common base. Data folder = the extracted volume ("out\vol") with cars_A
/// (race models, 4 LODs) and cars_B (showroom models); a car is a sub-folder with 000.pc (PcModel) and its colour file.
/// </summary>
sealed class EnthusiaGame : IGame
{
    public const string SetA = "Set A (race models, 4 LODs)", SetB = "Set B (showroom models)";

    public string ToolName => "enthview";
    public string WindowTitle => "Enthusia Viewer (PS2)";
    public string DataFolderHint => "Enthusia data folder: the extracted volume that holds cars_A and cars_B (e.g. ENTHUSIA\\out\\vol)";
    public string? DefaultDataFolder => @"E:\DEV\ENTHUSIA\out\vol";

    static bool HasSets(string d) => Directory.Exists(Path.Combine(d, "cars_A")) || Directory.Exists(Path.Combine(d, "cars_B"));

    public string? ResolveDataFolder(string picked, out string message)
    {
        message = "";
        string full = Path.GetFullPath(picked).TrimEnd('\\', '/');
        if (HasSets(full)) return full;
        string name = Path.GetFileName(full);
        if ((name.Equals("cars_A", StringComparison.OrdinalIgnoreCase) || name.Equals("cars_B", StringComparison.OrdinalIgnoreCase)) && Path.GetDirectoryName(full) is { } up) return up;
        if (File.Exists(Path.Combine(full, "000.pc")) && Path.GetDirectoryName(Path.GetDirectoryName(full)) is { } top && HasSets(top)) return top;   // a car folder
        foreach (var sub in new[] { "vol", Path.Combine("out", "vol") })
            if (HasSets(Path.Combine(full, sub))) return Path.Combine(full, sub);
        message = $"No cars_A / cars_B folder in {full}: pick the extracted Enthusia volume (e.g. ENTHUSIA\\out\\vol).";
        return null;
    }

    public IReadOnlyList<CarEntry> ListCars(string dataFolder)
    {
        var r = new List<CarEntry>();
        foreach (var (set, group) in new[] { ("A", SetA), ("B", SetB) })
        {
            string d = Path.Combine(dataFolder, "cars_" + set);
            if (!Directory.Exists(d)) continue;
            foreach (var c in Directory.GetDirectories(d).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(Path.Combine(c, "000.pc"))) continue;
                string n = Path.GetFileName(c);
                r.Add(new CarEntry(c, n, group, "set " + set));
            }
        }
        return r;
    }

    public ICar OpenCar(string dataFolder, CarEntry entry) => new EnthusiaCar(entry.Id);

    // A car folder (the one holding 000.pc) or its 000.pc can be opened / dropped on its own.
    public string? OpenFileFilter => "Enthusia car model (000.pc)|000.pc|All files|*.*";

    public CarEntry? EntryForFile(string path)
    {
        string dir = File.Exists(path) ? Path.GetDirectoryName(Path.GetFullPath(path))! : path;
        if (!File.Exists(Path.Combine(dir, "000.pc"))) return null;
        string set = Path.GetFileName(Path.GetDirectoryName(dir) ?? "");
        return new CarEntry(dir, Path.GetFileName(dir), set.EndsWith("_B", StringComparison.OrdinalIgnoreCase) ? SetB : SetA);
    }
}
