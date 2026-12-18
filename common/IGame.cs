using System.Drawing;

namespace Analysis3D;

/// <summary>One car of the game's list. <see cref="Id"/> is opaque to the shell (a path, a code...) and is passed back to
/// <see cref="IGame.OpenCar"/>; <see cref="Name"/> is what the list shows; <see cref="Group"/> fills the group/set combo
/// (the combo is hidden when every car has the same group); <see cref="SearchText"/> is matched by the search box
/// besides Name (codes, make, model...).</summary>
public sealed record CarEntry(string Id, string Name, string Group = "", string SearchText = "")
{
    public override string ToString() => Name;
}

/// <summary>One entry of a picker: label, optional colour swatch drawn before it.</summary>
public sealed record OptionValue(string Label, Color? Swatch = null);

/// <summary>A picker of the opened car (paint, rim, interior, switch...). The shell shows one combo per option, after the
/// LOD combo, and calls <see cref="ICar.SetOption"/> when the user changes it; every scene is then rebuilt.</summary>
public sealed class CarOption
{
    public required string Name { get; init; }
    public required IReadOnlyList<OptionValue> Values { get; init; }
    public int Index { get; set; }
}

/// <summary>One level of detail the car has. <see cref="Index"/> is what BuildScene takes and what the exports call
/// lod&lt;Index&gt;; <see cref="Label"/> is the combo text.</summary>
public sealed record LodInfo(int Index, string Label);

/// <summary>A row of the Textures / Game textures tab. Pixels are fetched lazily (RGBA8, top row first; null = cannot be
/// decoded, e.g. a runtime texture). Name is also the file name of "Export the car's textures" and "Save the previewed
/// texture".</summary>
public sealed class TextureEntry
{
    public required string Name { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string Format { get; init; } = "";
    /// <summary>Game-specific detail (e.g. "TBP 2B4 CLUT 18", source folder).</summary>
    public string Info { get; init; } = "";
    public string State { get; init; } = "";
    public string UsedBy { get; init; } = "";
    public required Func<byte[]?> Pixels { get; init; }
    /// <summary>Optional (added for TDU2's Game textures, 25,984 rows whose headers cannot all be read up front): the size of
    /// what Pixels just returned, for rows listed with Width/Height 0. Called after Pixels; null = use Width/Height.</summary>
    public Func<(int Width, int Height)>? PixelSize { get; init; }
}

/// <summary>An opened car. Everything is called on the UI thread, or on the export worker for "Export every car" (each car
/// then gets its own instance).</summary>
public interface ICar : IDisposable
{
    /// <summary>File-safe name: export folder and file names (&lt;car&gt;\obj\&lt;car&gt;_lod0.obj).</summary>
    string Name { get; }

    /// <summary>The LODs that exist, best first. Never empty.</summary>
    IReadOnlyList<LodInfo> Lods { get; }

    /// <summary>Pickers besides the LOD; empty when the game has none.</summary>
    IReadOnlyList<CarOption> Options { get; }

    /// <summary>Change option <paramref name="option"/> (index into Options) to value <paramref name="value"/>. The adapter
    /// re-tints, re-decodes or re-opens whatever it needs; the shell then calls BuildScene again for what it shows.</summary>
    void SetOption(int option, int value);

    /// <summary>The scene of one LOD with the current options. May be called often: cache inside if it is slow.
    /// Must return new SceneTexture objects (or new Names) when an option changes their pixels.</summary>
    Scene BuildScene(int lod);

    /// <summary>The car's textures for the Textures tab and "Export the car's textures".</summary>
    IReadOnlyList<TextureEntry> Textures { get; }

    /// <summary>Extra lines for the --shot report and the status (decoder notes). Optional.</summary>
    IReadOnlyList<string> Report(int lod) => Array.Empty<string>();
}

/// <summary>A game-wide texture source (the "Game textures" tab), e.g. every texture of the TDU2 index.</summary>
public interface IGameTextures
{
    IReadOnlyList<TextureEntry> List();
}

/// <summary>A game: how to find its data, list and open its cars.</summary>
public interface IGame
{
    /// <summary>Short tool name: settings folder %APPDATA%\3d_analysis\&lt;ToolName&gt;, export "generator" field (e.g. "enthview").</summary>
    string ToolName { get; }

    /// <summary>Window title, e.g. "Enthusia Viewer (PS2)".</summary>
    string WindowTitle { get; }

    /// <summary>Text of the folder dialog: which folder to pick.</summary>
    string DataFolderHint { get; }

    /// <summary>Folder used when the settings have none (may not exist). Null = ask.</summary>
    string? DefaultDataFolder { get; }

    /// <summary>Accept a folder the user picked: return the folder the game reads from (it may be a sub or parent folder of
    /// <paramref name="picked"/>) or null with a message that says what is missing.</summary>
    string? ResolveDataFolder(string picked, out string message);

    /// <summary>Every car of the data folder, in list order.</summary>
    IReadOnlyList<CarEntry> ListCars(string dataFolder);

    /// <summary>Open a listed car (or one returned by EntryForFile).</summary>
    ICar OpenCar(string dataFolder, CarEntry entry);

    /// <summary>OpenFileDialog filter for File > Open file (Ctrl+O) and drag-drop; null = the game has no single files.</summary>
    string? OpenFileFilter => null;

    /// <summary>A file or folder the user opened or dropped, as a car entry; null when it is not one.</summary>
    CarEntry? EntryForFile(string path) => null;

    /// <summary>The "Game textures" tab source; null = no such tab.</summary>
    IGameTextures? GameTextures(string dataFolder) => null;
}
