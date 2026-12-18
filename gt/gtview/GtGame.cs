using System.Text;
using System.Text.RegularExpressions;
using Analysis3D;
using GTFormats.Mdl3;
using GTFormats.SpecDb;
using CarEntry = Analysis3D.CarEntry;

namespace GtView;

/// <summary>What a list entry opens: its files (label, key, path), carried in CarEntry.Id so that an entry can be opened
/// on any thread without the list (Export every car).</summary>
sealed record GtSpec(string Kind, string Game, string Code, string CarName, string Info, string? Thumbnail, List<(string Label, string Key, string Path)> Files)
{
    public string Encode()
    {
        var sb = new StringBuilder();
        sb.Append(string.Join("\t", Kind, Game, Code, CarName, Info, Thumbnail ?? "")).Append('\n');
        foreach (var f in Files) sb.Append(f.Label).Append('\t').Append(f.Key).Append('\t').Append(f.Path).Append('\n');
        return sb.ToString();
    }

    public static GtSpec Decode(string id)
    {
        var lines = id.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var h = lines[0].Split('\t');
        var files = lines.Skip(1).Select(l => l.Split('\t')).Where(p => p.Length >= 3).Select(p => (p[0], p[1], p[2])).ToList();
        return new GtSpec(h[0], h[1], h[2], h[3], h[4], h[5].Length > 0 ? h[5] : null, files);
    }

    public string Describe() => $"{Kind} {CarName}" + (Game.Length > 0 ? $", {Game} code {Code}" : "") + (Info.Length > 0 ? $", {Info}" : "");
}

/// <summary>
/// Gran Turismo 5 / 6 (PS3) on the common base. Data folder = an extracted GT5_VOL or GT6_VOL, or a folder holding both
/// (F:\GT_DEV): the cars by name from CarCatalog (GT6 spec database, GT5 string databases, else names guessed from the
/// model's texture paths), plus the aftermarket wheels and wing parts of GT6 carparts and the GT5 rim variants (the old
/// car list's Wheels and Wing parts tabs). File > Open file (Ctrl+O, drag-drop) opens one MDL3 file, or a TXS3 texture
/// file (thumbnails, decken) in the Textures tab.
/// </summary>
sealed class GtGame : IGame
{
    public string ToolName => "gtview";
    public string WindowTitle => "Gran Turismo 5 / 6 Viewer (PS3)";
    public string DataFolderHint => "Gran Turismo data: the extracted GT5_VOL or GT6_VOL folder, or the folder that holds both (e.g. F:\\GT_DEV)";

    public string? DefaultDataFolder =>
        new[] { @"F:\GT_DEV", @"E:\DEV\gt_dev" }.FirstOrDefault(d => Directory.Exists(d) && Vols(d).Count > 0) ?? @"F:\GT_DEV";

    /// <summary>An extracted volume: a car folder with GT5 car\hq or GT6 car\MMMM.</summary>
    static bool IsVol(string d)
    {
        string car = Path.Combine(d, "car");
        if (!Directory.Exists(car)) return false;
        if (Directory.Exists(Path.Combine(car, "hq"))) return true;
        try { return Directory.EnumerateDirectories(car).Any(x => Regex.IsMatch(Path.GetFileName(x), @"^\d{4}$")); } catch { return false; }
    }

    /// <summary>The volumes of a data folder: itself, or its sub-folders that are volumes (GT5_VOL, GT6_VOL).</summary>
    static List<string> Vols(string d)
    {
        if (IsVol(d)) return [d];
        try { return [.. Directory.GetDirectories(d).Where(IsVol).Order(StringComparer.OrdinalIgnoreCase)]; } catch { return []; }
    }

    public string? ResolveDataFolder(string picked, out string message)
    {
        message = "";
        string full = Path.GetFullPath(picked).TrimEnd('\\', '/');
        if (Vols(full).Count > 0) return full;
        // a folder inside a volume (car, car\hq, car\0001\0001...): the volume above it
        for (var d = Path.GetDirectoryName(full); d != null; d = Path.GetDirectoryName(d))
            if (IsVol(d)) return d;
        message = $"No GT5 / GT6 car folder in {full}: pick the extracted GT5_VOL or GT6_VOL folder (it holds 'car'), or the folder that holds them.";
        return null;
    }

    public IReadOnlyList<CarEntry> ListCars(string dataFolder)
    {
        var r = new List<CarEntry>();
        foreach (var vol in Vols(dataFolder))
        {
            var cars = CarCatalog.Scan(vol);
            Gt6SpecDb? db = null;
            try { if (CarCatalog.FindGt6SpecDb(vol) is { } f) db = Gt6SpecDb.Open(f); } catch { db = null; }
            List<PartEntry> parts;
            try { parts = CarCatalog.ScanParts(vol, cars, db); } finally { db?.Dispose(); }
            string game = cars.FirstOrDefault()?.Game ?? (Directory.Exists(Path.Combine(vol, "car", "hq")) ? "GT5" : "GT6");
            // cars: by name, unnamed last (old car list order)
            foreach (var c in cars.OrderBy(e => e.Name.Length == 0 ? 1 : 0).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Code))
                r.Add(Entry(CarSpec(c), $"{game} cars", $"{c.Code} {c.Label} {c.Game} {(c.NameSource.EndsWith("specdb") ? "" : "guessed")}"));
            // wheels that are not a car's own (GT6 aftermarket wheels, GT5 CODE.NN rim variants: the old whole-car export
            // left those out) and the GT6 wing parts
            foreach (var p in parts.Where(p => p.Kind == "aftermarket wheel" || p.Kind == "car wheel" && p.Car?.Game == "GT5" && Path.GetFileName(p.File).Contains('.'))
                         .OrderBy(p => p.Kind == "aftermarket wheel" ? 0 : 1).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
                r.Add(Entry(PartSpec(p), $"{game} wheels", $"{p.Code} {p.Kind} {p.Info}"));
            foreach (var p in parts.Where(p => p.Kind == "wing part").OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
                r.Add(Entry(PartSpec(p), $"{game} wing parts", $"{p.Code} {p.Kind}"));
        }
        return r;
    }

    static CarEntry Entry(GtSpec s, string group, string search) => new(s.Encode(), s.CarName, group, search);

    /// <summary>A car: hq body, race body, cockpit (interior), its own wheels (GT6 hq\wheel and race\wheel, GT5 wheel\hq\CODE),
    /// as the old "Export the whole car" (ObjExport.WriteCar) took them.</summary>
    static GtSpec CarSpec(GTFormats.SpecDb.CarEntry c)
    {
        var files = new List<(string, string, string)>();
        if (c.HqBody != null) files.Add(("hq body", "hq", c.HqBody));
        if (c.RaceBody != null) files.Add(("race body", "race", c.RaceBody));
        if (c.Interior != null) files.Add(("cockpit", "cockpit", c.Interior));
        foreach (var w in c.Wheels.Where(w => c.Game == "GT6" || !Path.GetFileName(w).Contains('.')))
        {
            string sub = c.Game == "GT6" ? Path.GetFileName(Path.GetDirectoryName(w))! : "hq";
            files.Add(($"wheel {sub}", "wheel_" + sub, w));
        }
        string name = (c.Name.Length > 0 ? c.Name : "(no name)") + $" {c.Game} {c.Code}";
        string info = c.NameSource switch { "model paths" => "name guessed from the model's texture paths", "" => "no name found", var s => "name from the " + s } + (c.Year > 0 ? $", year {c.Year}" : "") + (c.Label.Length > 0 ? $", label {c.Label}" : "");
        return new GtSpec("car", c.Game, c.Code, name, info, c.Thumbnail, files);
    }

    static GtSpec PartSpec(PartEntry p)
    {
        var files = new List<(string, string, string)> { (p.RaceFile != null ? $"{p.Kind} (hq)" : p.Kind, "hq", p.File) };
        if (p.RaceFile != null) files.Add(($"{p.Kind} (race)", "race", p.RaceFile));
        return new GtSpec(p.Kind, p.Car?.Game ?? "GT6", p.Code, $"{p.Name} {p.Code}", p.Info, p.Thumbnail, files);
    }

    public ICar OpenCar(string dataFolder, CarEntry entry) => new GtCar(GtSpec.Decode(entry.Id));

    // ------------------------------------------------------------------ single files (Ctrl+O, drag-drop)

    public string? OpenFileFilter => "GT5 / GT6 model or texture file (MDL3, TXS3)|*.*";

    public CarEntry? EntryForFile(string path)
    {
        if (!File.Exists(path)) return null;
        string full = Path.GetFullPath(path);
        if (full.EndsWith("body_s", StringComparison.OrdinalIgnoreCase)) full = full[..^2];
        byte[] head = new byte[4];
        try { using var fs = File.OpenRead(full); if (fs.Read(head, 0, 4) < 4) return null; } catch { return null; }
        string magic = Encoding.ASCII.GetString(head);
        var car = CarCatalog.FromModelPath(full);
        string what = car == null ? Path.GetFileName(full) : $"{car.Game} {car.Code} {Path.GetFileName(Path.GetDirectoryName(full))}\\{Path.GetFileName(full)}";
        if (magic == "TXS3")
            return Entry(new GtSpec("txs3", car?.Game ?? "", car?.Code ?? "", "texture file " + Safe(what), full, null, [("texture file", "txs3", full)]), "files", full);
        if (magic != "MDL3") return null;
        return Entry(new GtSpec("file", car?.Game ?? "", car?.Code ?? "", Safe(what), full, null, [(Path.GetFileName(full), "file", full)]), "files", full);
    }

    static string Safe(string s) => s.Replace('\\', ' ').Replace('/', ' ');
}
