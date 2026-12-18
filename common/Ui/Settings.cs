using System.Globalization;

namespace Analysis3D.Ui;

/// <summary>%APPDATA%\3d_analysis\&lt;tool&gt;\settings.ini: "key=value" lines (game folder, export folder, view options).
/// Unknown keys are kept. Never throws: a broken file just gives the defaults.</summary>
public sealed class Settings
{
    readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
    public string Path { get; }

    public Settings(string tool)
    {
        Path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "3d_analysis", tool, "settings.ini");
        try
        {
            if (File.Exists(Path))
                foreach (var line in File.ReadAllLines(Path))
                {
                    int e = line.IndexOf('=');
                    if (e > 0 && !line.StartsWith('#') && !line.StartsWith(';')) values[line[..e].Trim()] = line[(e + 1)..].Trim();
                }
        }
        catch { }
    }

    public string? Get(string key) => values.TryGetValue(key, out var v) && v.Length > 0 ? v : null;
    public bool GetBool(string key, bool fallback) => Get(key) is { } v ? v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) : fallback;
    public int GetInt(string key, int fallback) => int.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

    public void Set(string key, string? value) => values[key] = value ?? "";
    public void Set(string key, bool value) => values[key] = value ? "1" : "0";
    public void Set(string key, int value) => values[key] = value.ToString(CultureInfo.InvariantCulture);

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllLines(Path, new[] { "# 3d_analysis viewer settings" }.Concat(values.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => $"{k.Key}={k.Value}")));
        }
        catch { }
    }
}
