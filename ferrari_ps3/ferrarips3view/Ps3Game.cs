using Analysis3D;
using Ps3FerrariStudio;

namespace FerrariPs3View;

/// <summary>
/// Ferrari: The Race Experience (PS3, BLES01453) on the common base (the old PS3FerrariStudio). Data folder = the folder
/// of CDFILES.DAT and ARCHIVE0.AR (PS3_GAME\USRDIR\FER\PS3\BURN); the archive index is read once per folder. The cars are
/// the archive's car groups (Ps3FerrariArchive.Cars: &lt;CAR&gt;_BODY_0.ARC + its ALLOY/BRAKES/TEXTURES banks), as the old
/// list showed them.
/// </summary>
sealed class Ps3Game : IGame
{
    /// <summary>Opening/decoding a car goes through one lock (window and the export worker share the archive index and
    /// the texture cache folder).</summary>
    internal static readonly object DecodeLock = new();

    readonly Dictionary<string, Ps3FerrariArchive> archives = new(StringComparer.OrdinalIgnoreCase);

    public string ToolName => "ferrarips3view";
    public string WindowTitle => "Ferrari: The Race Experience Viewer (PS3)";
    public string DataFolderHint => "Ferrari: The Race Experience data folder: the one with CDFILES.DAT and ARCHIVE0.AR (PS3_GAME\\USRDIR\\FER\\PS3\\BURN)";
    public string? DefaultDataFolder => @"E:\DEV\FERRARI_DEV\PS3_Ferrari_Extracted\PS3_GAME\USRDIR\FER\PS3\BURN";

    static bool HasIndex(string d) => File.Exists(Path.Combine(d, "CDFILES.DAT"));

    public string? ResolveDataFolder(string picked, out string message)
    {
        message = "";
        string full = Path.GetFullPath(picked).TrimEnd('\\', '/');
        if (HasIndex(full)) return full;
        string burn = Path.Combine("FER", "PS3", "BURN");
        foreach (var sub in new[] { "BURN", Path.Combine("PS3", "BURN"), burn, Path.Combine("USRDIR", burn), Path.Combine("PS3_GAME", "USRDIR", burn) })
            if (HasIndex(Path.Combine(full, sub))) return Path.Combine(full, sub);
        message = $"No CDFILES.DAT in {full}: pick PS3_GAME\\USRDIR\\FER\\PS3\\BURN (CDFILES.DAT next to ARCHIVE0.AR).";
        return null;
    }

    internal Ps3FerrariArchive Archive(string dataFolder)
    {
        lock (DecodeLock)
        {
            if (!archives.TryGetValue(dataFolder, out var a)) archives[dataFolder] = a = Ps3FerrariArchive.Open(Path.Combine(dataFolder, "CDFILES.DAT"));
            return a;
        }
    }

    public IReadOnlyList<CarEntry> ListCars(string dataFolder) =>
        Archive(dataFolder).Cars.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => new CarEntry(c.Name, c.Name)).ToList();

    public ICar OpenCar(string dataFolder, CarEntry entry) => new Ps3CarAdapter(Archive(dataFolder), entry.Id);
}
