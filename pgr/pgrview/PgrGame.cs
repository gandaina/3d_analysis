using Analysis3D;

namespace PgrView;

/// <summary>
/// Project Gotham Racing 3 / 4 (Xbox 360) on the common base. A car is one <c>&lt;car&gt;.pak_hrd</c> (same format in
/// both games; the decoder tells PGR3 from PGR4 by the draw-record tail). The data folder is any of:
/// a folder of .pak_hrd files, an extracted game (its Game\Cars is found), or a folder holding several extracted games /
/// car folders (e.g. E:\DEV\X360Ext with PGR3_Extracted and PGR4_Extracted): each car folder found is then a group
/// ("PGR4_Extracted", "PGR3_Extracted"). This replaces the old window's remembered folder combo (folders.txt) and PGR_CARS.
/// </summary>
sealed class PgrGame : IGame
{
    const string Ext = "*.pak_hrd";

    public PgrGame()
    {
        // material rename tables: pgr\tools\names (the old tool's names\<car>.txt); PGR_NAMES still wins. The viewer only
        // reads them: no template is written when a car has none (the CLI still writes one).
        PgrCar.NamesDir = Environment.GetEnvironmentVariable("PGR_NAMES") ?? FindNamesDir() ?? PgrCar.NamesDir;
        PgrCar.WriteNamesTemplate = false;
    }

    static string? FindNamesDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            foreach (var c in new[] { Path.Combine(d.FullName, "tools", "names"), Path.Combine(d.FullName, "pgr", "tools", "names") })
                if (Directory.Exists(c)) return c;
        return null;
    }

    public string ToolName => "pgrview";
    public string WindowTitle => "PGR Viewer (PGR3 / PGR4, Xbox 360)";
    public string DataFolderHint => "PGR3 / PGR4 data folder: an extracted game (its Game\\Cars holds the .pak_hrd cars), a folder of .pak_hrd files, or a folder holding several extracted games (one group each)";

    // the extracted DVDs of this PC: the folder holding PGR3_Extracted and PGR4_Extracted (both games as groups)
    static readonly string[] Candidates = { @"E:\DEV\X360Ext", @"F:\Xenia\Games" };
    string? defaultFolder; bool defaultDone;
    public string? DefaultDataFolder
    {
        get
        {
            if (!defaultDone) { defaultDone = true; defaultFolder = Candidates.FirstOrDefault(c => Directory.Exists(c) && CarFolders(c, deep: false).Count > 0); }
            return defaultFolder;
        }
    }

    static bool HasCars(string d)
    {
        try { return Directory.Exists(d) && Directory.EnumerateFiles(d, Ext).Any(); } catch { return false; }
    }

    /// <summary>Group label of a car folder below the data folder: its relative path, "\Game\Cars" left out.</summary>
    static string Label(string root, string folder)
    {
        string rel = Path.GetRelativePath(root, folder);
        if (rel == ".") rel = Path.GetFileName(root.TrimEnd('\\', '/'));
        string tail = Path.Combine("Game", "Cars");
        if (rel.Equals(tail, StringComparison.OrdinalIgnoreCase)) rel = Path.GetFileName(root.TrimEnd('\\', '/'));
        else if (rel.EndsWith(Path.DirectorySeparatorChar + tail, StringComparison.OrdinalIgnoreCase)) rel = rel[..^(tail.Length + 1)];
        return rel;
    }

    /// <summary>The folders holding .pak_hrd cars: the folder itself, its Game\Cars, each sub-folder and its Game\Cars;
    /// when none of those has cars (deep only), every folder below that has some (the old FindCarFolder searched there too).</summary>
    static List<string> CarFolders(string root, bool deep)
    {
        var r = new List<string>();
        void Try(string d) { if (HasCars(d) && !r.Contains(d, StringComparer.OrdinalIgnoreCase)) r.Add(d); }
        Try(root);
        Try(Path.Combine(root, "Game", "Cars"));
        string[] subs;
        try { subs = Directory.GetDirectories(root).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray(); } catch { subs = Array.Empty<string>(); }
        foreach (var s in subs) { Try(s); Try(Path.Combine(s, "Game", "Cars")); }
        if (r.Count == 0 && deep)
            try
            {
                r.AddRange(Directory.EnumerateFiles(root, Ext, SearchOption.AllDirectories).Select(f => Path.GetDirectoryName(f)!)
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
            }
            catch { }
        return r;
    }

    public string? ResolveDataFolder(string picked, out string message)
    {
        message = "";
        string full = Path.GetFullPath(picked).TrimEnd('\\', '/');
        if (full.Length == 2 && full[1] == ':') full += "\\";
        if (CarFolders(full, deep: true).Count > 0) return full;
        message = $"No .pak_hrd car file found in {full}: pick the extracted PGR3 / PGR4 game (its Game\\Cars is found) or a folder of .pak_hrd files.";
        return null;
    }

    public IReadOnlyList<CarEntry> ListCars(string dataFolder)
    {
        var folders = CarFolders(dataFolder, deep: true);
        var r = new List<CarEntry>();
        foreach (var f in folders)
        {
            string group = folders.Count > 1 ? Label(dataFolder, f) : "";
            foreach (var file in Directory.GetFiles(f, Ext).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                r.Add(new CarEntry(file, Path.GetFileNameWithoutExtension(file), group, group));
        }
        return r;
    }

    public ICar OpenCar(string dataFolder, CarEntry entry) => new PgrViewCar(entry.Id);

    // the old window's File > Open car file (Ctrl+O) and drag-drop of a .pak_hrd
    public string? OpenFileFilter => "PGR3 / PGR4 car (*.pak_hrd)|*.pak_hrd|All files|*.*";

    public CarEntry? EntryForFile(string path)
    {
        if (!File.Exists(path) || !path.EndsWith(".pak_hrd", StringComparison.OrdinalIgnoreCase)) return null;
        string full = Path.GetFullPath(path), dir = Path.GetDirectoryName(full)!;
        // group = the extracted game when the file sits in <game>\Game\Cars, else its folder
        string? game = Path.GetFileName(dir).Equals("Cars", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(dir) is { } g
            && Path.GetFileName(g).Equals("Game", StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(Path.GetDirectoryName(g)) : null;
        string group = game ?? Path.GetFileName(dir);
        return new CarEntry(full, Path.GetFileNameWithoutExtension(full), group, group);
    }
}
