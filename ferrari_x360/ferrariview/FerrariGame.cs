using Analysis3D;
using FerrariStudio;

namespace FerrariView;

/// <summary>
/// Test Drive: Ferrari Racing Legends (Xbox 360) on the common base (the old FerrariStudio). Data folder = the extracted
/// game's PakFiles\Vehicles (one .bff archive per car, cockpit and livery). The list holds the archives that carry a
/// model (MEB entries): &lt;car&gt;.bff (group "Cars") and &lt;car&gt;_Cockpit.bff (group "Cockpits"). &lt;car&gt;_Livery.bff
/// (materials + textures only) and VehiclesGlobal/VehiclesPersistent (data only) are left out of the list so "Export
/// every car" stays a model export; a livery opens with File > Open file (Ctrl+O) or drag-drop and shows its textures.
/// </summary>
sealed class FerrariGame : IGame
{
    public const string Cars = "Cars", Cockpits = "Cockpits", Liveries = "Liveries (textures only)", Other = "Other archives";

    /// <summary>Decoding goes through one lock (XMem/xcompress context, texture cache files): window and export worker.</summary>
    internal static readonly object DecodeLock = new();

    public string ToolName => "ferrariview";
    public string WindowTitle => "Ferrari Racing Legends Viewer (Xbox 360)";
    public string DataFolderHint => "Ferrari Racing Legends data folder: the extracted game's PakFiles\\Vehicles (the .bff archives)";
    public string? DefaultDataFolder => @"E:\DEV\FERRARI_DEV\Ferrari_Racing_Legends_Extracted\PakFiles\Vehicles";

    static bool HasBff(string d) => Directory.Exists(d) && Directory.EnumerateFiles(d, "*.bff").Any();

    public string? ResolveDataFolder(string picked, out string message)
    {
        message = "";
        string full = Path.GetFullPath(picked).TrimEnd('\\', '/');
        if (HasBff(full)) return full;
        foreach (var sub in new[] { "Vehicles", Path.Combine("PakFiles", "Vehicles"), Path.Combine("Ferrari_Racing_Legends_Extracted", "PakFiles", "Vehicles") })
            if (HasBff(Path.Combine(full, sub))) return Path.Combine(full, sub);
        message = $"No .bff archives in {full}: pick the extracted game's PakFiles\\Vehicles folder.";
        return null;
    }

    public static string GroupOf(string file)
    {
        string n = Path.GetFileNameWithoutExtension(file);
        return n.EndsWith("_Cockpit", StringComparison.OrdinalIgnoreCase) ? Cockpits
            : n.EndsWith("_Livery", StringComparison.OrdinalIgnoreCase) ? Liveries
            : n.StartsWith("Vehicles", StringComparison.OrdinalIgnoreCase) ? Other : Cars;
    }

    public IReadOnlyList<CarEntry> ListCars(string dataFolder)
    {
        var r = new List<CarEntry>();
        foreach (var f in Directory.EnumerateFiles(dataFolder, "*.bff").OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                // only archives with a model: the table of contents is read (cheap), not the entries
                if (!new BffArchive(f).Entries.Any(e => e.Extension == "meb")) continue;
            }
            catch (Exception) { continue; }
            string n = Path.GetFileNameWithoutExtension(f);
            r.Add(new CarEntry(f, n, GroupOf(f), Path.GetFileName(f)));
        }
        return r;
    }

    public ICar OpenCar(string dataFolder, CarEntry entry) => new FerrariCarAdapter(entry.Id);

    public string? OpenFileFilter => "Ferrari BFF archive (*.bff)|*.bff|All files|*.*";

    public CarEntry? EntryForFile(string path) =>
        File.Exists(path) && path.EndsWith(".bff", StringComparison.OrdinalIgnoreCase)
            ? new CarEntry(Path.GetFullPath(path), Path.GetFileNameWithoutExtension(path), GroupOf(path), Path.GetFileName(path)) : null;
}
