using System.Text.RegularExpressions;
using Analysis3D;
using Juiced2;

namespace J2View;

/// <summary>Juiced 2: Hot Import Nights (PC, 2007). Data folder = the installed game (scripts.jfs, cars\*.jfs), read only.</summary>
sealed class J2Game : IGame
{
    public string ToolName => "j2view";
    public string WindowTitle => "Juiced 2 Viewer (PC)";
    public string DataFolderHint => "Juiced 2: Hot Import Nights folder (the one with Juiced2_HIN.exe, scripts.jfs and cars\\)";
    public string? DefaultDataFolder => @"D:\Juiced 2 - Hot Import Nights";

    readonly object gate = new();
    GameData? data;

    GameData Data(string folder)
    {
        lock (gate)   // the export worker opens cars too
        {
            if (data?.Root != folder) data = new GameData(folder);   // an older one stays alive for the cars still using it
            return data;
        }
    }

    public string? ResolveDataFolder(string picked, out string message)
    {
        message = "";
        string full = Path.GetFullPath(picked).TrimEnd('\\', '/');
        if (GameData.IsGame(full)) return full;
        if (Path.GetDirectoryName(full) is { } up && GameData.IsGame(up)) return up;
        message = $"No scripts.jfs / cars\\shared.jfs in {full}: pick the Juiced 2 game folder.";
        return null;
    }

    public IReadOnlyList<CarEntry> ListCars(string dataFolder) =>
        Data(dataFolder).Cars.Select(c => new CarEntry(c.Id, $"{Pretty(c.Maker)} {c.Id}".Trim(), Pretty(c.Country), $"{c.Drive} {c.Maker}"))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Concat(Data(dataFolder).Pieces.Select(p => new CarEntry(SharedId + p.Name, Label(p), "Shared: " + p.Kind.ToLowerInvariant(), $"{p.Name} {p.Kind} shared")).OrderBy(c => c.Group).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
            .ToList();

    const string SharedId = "shared:";

    /// <summary>Maker and model; the seats of the game have no model name: what the mesh name says instead.</summary>
    internal static string Label(CatalogueItem i) => Pretty($"{i.Maker} {(i.Model.Length > 0 ? i.Mesh.StartsWith("STWHEEL_" + i.Maker + "_", StringComparison.OrdinalIgnoreCase) ? i.Mesh[(9 + i.Maker.Length)..] : i.Model : Seat(i.Mesh))}");
    static string Label(SharedPiece p) => p.Listed ? Label(new CatalogueItem(p.Name, p.Maker, p.Model)) : Pretty(p.Name.StartsWith("BUCKET_SEAT") ? Seat(p.Name) : p.Name.StartsWith("WHEEL_") ? p.Name[6..] : p.Name == "HARNESS" ? "seat harness" : p.Name) + " (not in the catalogue)";
    static string Seat(string mesh) => mesh.Length > 12 ? "bucket " + mesh[12..].ToLowerInvariant() : "bucket";
    internal static List<OptionValue> RimColours(GameData g)
    {
        static int B(float f) => (int)MathF.Round(Math.Clamp(f, 0, 1) * 255);
        return g.WheelColours.Select((c, i) => new OptionValue($"{i + 1}. ({B(c.X)}, {B(c.Y)}, {B(c.Z)})", System.Drawing.Color.FromArgb(B(c.X), B(c.Y), B(c.Z)))).Prepend(new("as made")).ToList();
    }

    internal static string Pretty(string s) => s.Replace('_', ' ').Trim();

    public ICar OpenCar(string dataFolder, CarEntry entry)
    {
        var g = Data(dataFolder);
        if (entry.Id.StartsWith(SharedId)) return new J2Piece(g, g.Pieces.First(p => p.Name == entry.Id[SharedId.Length..]));
        return new J2Car(g, g.Cars.First(c => c.Id == entry.Id));
    }

    public IGameTextures? GameTextures(string dataFolder) => new SharedTextures(Data(dataFolder));

    /// <summary>cars\shared.jfs textures, named through the shared materials that use them (the archive keeps only hashes).</summary>
    sealed class SharedTextures(GameData g) : IGameTextures
    {
        public IReadOnlyList<TextureEntry> List()
        {
            var names = new Dictionary<uint, string>(); var tex = new List<uint>();
            foreach (var h in g.Shared.Entries.Keys)
            {
                var b = g.Shared.Read(h)!;
                if (b.Length > 4 && (b.AsSpan(0, 3).SequenceEqual("DXT"u8) || b.AsSpan(0, 4).SequenceEqual("ATI2"u8))) tex.Add(h);
                else if (b.AsSpan().StartsWith("Material Program"u8))
                    foreach (Match m in Regex.Matches(System.Text.Encoding.Latin1.GetString(b), @"\{texture\} \w+ = ([^\s)]+)"))
                        names[JfsName.Hash(@"textures\" + m.Groups[1].Value + ".ddt")] = m.Groups[1].Value;
            }
            return tex.Select(h =>
            {
                var t = J2Texture.Parse(g.Shared.Read(h)!);
                return new TextureEntry
                {
                    Name = names.GetValueOrDefault(h) ?? $"hash_{h:X8}", Width = t.Width, Height = t.Height, Format = t.Format, Info = $"cars\\shared.jfs {h:X8}",
                    Pixels = () => J2Texture.Parse(g.Shared.Read(h)!).Decode(),
                };
            }).OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
