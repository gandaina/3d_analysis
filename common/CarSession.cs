namespace Analysis3D;

/// <summary>An opened car as the shell keeps it: the adapter's ICar, the scene cache per LOD (dropped when an option
/// changes) and the current LOD.</summary>
public sealed class CarSession : IDisposable
{
    public IGame Game { get; }
    public CarEntry Entry { get; }
    public ICar Car { get; }
    readonly Dictionary<int, Scene> scenes = new();
    public int Version { get; private set; }

    public CarSession(IGame game, string dataFolder, CarEntry entry)
    {
        Game = game; Entry = entry;
        Car = game.OpenCar(dataFolder, entry);
        if (Car.Lods.Count == 0) throw new InvalidDataException("the car has no LOD");
        lod = Car.Lods[0].Index;
    }

    int lod;
    public int Lod { get => lod; set { if (Car.Lods.Any(l => l.Index == value)) lod = value; } }

    public Scene Scene(int l)
    {
        if (!scenes.TryGetValue(l, out var s)) scenes[l] = s = Car.BuildScene(l);
        return s;
    }

    public Scene Current => Scene(lod);

    public void SetOption(int option, int value)
    {
        if (option < 0 || option >= Car.Options.Count) return;
        var o = Car.Options[option];
        value = Math.Clamp(value, 0, o.Values.Count - 1);
        if (o.Index == value) return;
        Car.SetOption(option, value);
        scenes.Clear();
        Version++;
    }

    /// <summary>Set an option by name and value text (index, or a label containing the text); false when not found.</summary>
    public bool Pick(string name, string value)
    {
        int oi = Car.Options.ToList().FindIndex(o => o.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (oi < 0) oi = Car.Options.ToList().FindIndex(o => o.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        if (oi < 0) return false;
        var vals = Car.Options[oi].Values;
        int vi = int.TryParse(value, out int n) && n >= 0 && n < vals.Count ? n
            : vals.ToList().FindIndex(v => v.Label.Equals(value, StringComparison.OrdinalIgnoreCase));
        if (vi < 0) vi = vals.ToList().FindIndex(v => v.Label.Contains(value, StringComparison.OrdinalIgnoreCase));
        if (vi < 0) return false;
        SetOption(oi, vi);
        return true;
    }

    public void Dispose() => Car.Dispose();

    /// <summary>The car of a list that matches a search text: exact name, then name/id/search text containing it.</summary>
    public static CarEntry? Find(IReadOnlyList<CarEntry> cars, string search)
    {
        return cars.FirstOrDefault(c => c.Name.Equals(search, StringComparison.OrdinalIgnoreCase))
            ?? cars.FirstOrDefault(c => Matches(c, search));
    }

    public static bool Matches(CarEntry c, string search) => search.Length == 0
        || c.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
        || c.SearchText.Contains(search, StringComparison.OrdinalIgnoreCase);
}
