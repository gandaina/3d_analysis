using Analysis3D;
using Tdu2;
using CarEntry = Analysis3D.CarEntry;

namespace Tdu2View;

/// <summary>
/// Test Drive Unlimited 2 (Xbox 360) on the common base. Data folder = the game folder with bigfile0..2.map/.big; every file
/// is found through the decoder's game index (built once, about a minute, then cached by the decoder in
/// %LOCALAPPDATA%\tdu2view\index_&lt;hash&gt;.tsv - the same cache the old viewer used). A car = an exterior model
/// .../vehicules/cars/&lt;make&gt;/&lt;model&gt;/&lt;model&gt;.3dg (old viewer CarList, tdu2view_old\Shot.cs:75): 111 cars.
/// </summary>
sealed class Tdu2Game : IGame
{
    public string ToolName => "tdu2view";
    public string WindowTitle => "Test Drive Unlimited 1 / 2 Viewer (Xbox 360)";
    public string DataFolderHint => "TDU2: the Xbox 360 folder with bigfile0..2.map / .big. TDU1: the extracted folder with EuroZ\\Bnk, or the <id>.data folder (Data0000...) of the Games on Demand package";
    public string? DefaultDataFolder => @"E:\DEV\TDU_DEV\TDU2_DEV";

    // One index per game folder, shared by the window and the "Export every car" worker (GameIndex.Read locks its own cache).
    readonly Dictionary<string, GameIndex> indexes = new(StringComparer.OrdinalIgnoreCase);

    internal GameIndex Index(string dataFolder)
    {
        string key = Path.GetFullPath(dataFolder);
        lock (indexes)
        {
            if (!indexes.TryGetValue(key, out var gi)) indexes[key] = gi = GameIndex.Open(key);
            return gi;
        }
    }

    public string? ResolveDataFolder(string picked, out string message)
    {
        message = "";
        string full = Path.GetFullPath(picked).TrimEnd('\\', '/');
        if (GameIndex.IsGameFolder(full)) return full;
        try
        {
            foreach (var sub in Directory.GetDirectories(full))
                if (GameIndex.IsGameFolder(sub)) return sub;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        if (Path.GetDirectoryName(full) is { } up && GameIndex.IsGameFolder(up)) return up;
        message = $"No bigfile*.map (TDU2) nor EuroZ\\Bnk or Data0000 (TDU1) in {full}.";
        return null;
    }

    /// <summary>Exterior car models: vehicules/cars/&lt;make&gt;/&lt;model&gt;/&lt;model&gt;.3dg (no _i interior, no _med).</summary>
    internal static List<GameEntry> CarModels(GameIndex gi) => gi.Models()
        .Where(e =>
        {
            var p = e.Short.Split('/');
            int i = Array.FindIndex(p, x => x == "cars" || x == "bikes" && gi.IsTdu1);
            return i > 0 && p.Length == i + 4 && p[^1] == p[i + 2] + ".3dg" && p[i - 1] == "vehicules";
        })
        .GroupBy(e => e.Short).Select(g => g.First())
        .OrderBy(e => e.Short, StringComparer.Ordinal).ToList();

    public IReadOnlyList<CarEntry> ListCars(string dataFolder)
    {
        var gi = Index(dataFolder);
        var r = new List<CarEntry>();
        foreach (var e in CarModels(gi))
        {
            var p = e.Short.Split('/');
            int i = Array.FindIndex(p, x => x is "cars" or "bikes");
            // list text as the old viewer: "make / model"; the search also matches the game path
            r.Add(new CarEntry(e.Short, $"{p[i + 1]} / {p[i + 2]}", gi.IsTdu1 ? p[i] : "", e.Short));
        }
        return r;
    }

    public ICar OpenCar(string dataFolder, CarEntry entry)
    {
        var gi = Index(dataFolder);
        var e = CarModels(gi).FirstOrDefault(x => x.Short == entry.Id) ?? throw new InvalidDataException("Car model not in the game index: " + entry.Id);
        return new Tdu2Car(gi, e);
    }

    public IGameTextures? GameTextures(string dataFolder) => new Tdu2GameTextures(Index(dataFolder));
}

/// <summary>
/// The "Game textures" tab: every .2db of the index (25,984 in the Xbox 360 game), one row per game path, as the old
/// viewer's tab (tdu2view_old\MainForm.cs:216). Name = file name, Info = folder (the filter matches both, e.g.
/// "ibiza road", "avatar", "sunflare"). The size is only known once decoded (reading 26k headers means decompressing
/// every bank): Width/Height are 0 in the list and <see cref="TextureEntry.PixelSize"/> gives it after Pixels.
/// </summary>
sealed class Tdu2GameTextures(GameIndex gi) : IGameTextures
{
    public IReadOnlyList<TextureEntry> List()
    {
        var r = new List<TextureEntry>();
        foreach (var e in gi.Entries.Where(e => e.Ext == ".2db").GroupBy(e => e.Short).Select(g => g.First()).OrderBy(e => e.Short, StringComparer.Ordinal))
        {
            var entry = e;
            (int W, int H, string Fmt) got = (0, 0, "");
            r.Add(new TextureEntry
            {
                Name = Path.GetFileNameWithoutExtension(e.Short),
                Info = e.Folder,
                Pixels = () =>
                {
                    var t = Tex2db.Parse(gi.Read(entry));
                    var px = t.DecodeRgba();
                    got = (t.Width, t.Height, t.Describe);
                    return px;
                },
                PixelSize = () => (got.W, got.H),
            });
        }
        return r;
    }
}
