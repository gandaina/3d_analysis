using System.Text;

namespace Analysis3D.Export;

/// <summary>
/// "Export every car" (window File menu and headless --export-all): every listed car in every asked format with the default
/// options (all LODs, default pickers, default visibility), each read back; &lt;out&gt;\export_all.tsv (one row per car) and
/// &lt;out&gt;\export_all.txt (summary + problems). Cancellable between cars and formats; a failing car does not stop the run.
/// </summary>
public static class ExportAll
{
    public sealed record Progress(int Done, int Total, string Car, int Ok, int Failed);

    public static readonly string[] Formats = ["obj", "fbx", "glb"];

    /// <summary>Format word: obj, fbx, glb or all. Returns the list, or null when unknown.</summary>
    public static string[]? ParseFormat(string fmt) => fmt.ToLowerInvariant() switch
    {
        "all" => Formats,
        "obj" or "fbx" or "glb" => [fmt.ToLowerInvariant()],
        "gltf" => ["glb"],
        "parts" => ["parts"],   // every part in its own file, in the three formats
        _ => null,
    };

    /// <summary>Run; returns the summary text (also written to export_all.txt).</summary>
    public static string Run(IGame game, string dataFolder, IReadOnlyList<CarEntry> cars, string outDir, string[] formats,
        Action<Progress>? progress, Func<bool>? cancelled)
    {
        Directory.CreateDirectory(outDir);
        var tsv = new StringBuilder("car\tgroup\tlods\ttriangles\t" + string.Join("\t", formats) + "\tresult\n");
        var problems = new List<string>();
        var usedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int done = 0, ok = 0, failed = 0;
        foreach (var entry in cars)
        {
            if (cancelled?.Invoke() == true) break;
            var cells = new List<string> { entry.Name, entry.Group };
            var bad = new List<string>();
            try
            {
                using var car = game.OpenCar(dataFolder, entry);
                var cache = new Dictionary<int, Scene>();
                Scene Get(int l) => cache.TryGetValue(l, out var s) ? s : cache[l] = car.BuildScene(l);
                var vis = new Visibility();
                var lods = car.Lods.Select(l => l.Index).ToList();
                int want = lods.Sum(l => vis.ShownTriangles(Get(l)));
                cells.Add(lods.Count.ToString());
                cells.Add(want.ToString());
                // a unique folder per car: duplicate names get the group (or a number) appended
                string folderName = SceneExport.FileSafe(car.Name);
                if (!usedFolders.Add(folderName))
                {
                    string alt = SceneExport.FileSafe($"{car.Name} ({entry.Group})");
                    for (int k = 2; !usedFolders.Add(alt); k++) alt = SceneExport.FileSafe($"{car.Name} ({k})");
                    folderName = alt;
                }
                string carDir = Path.Combine(outDir, folderName);
                var job = new ExportJob { Car = car, Scene = Get, Lods = lods, Visibility = vis, Tool = game.ToolName };
                foreach (var f in formats)
                {
                    if (cancelled?.Invoke() == true) { cells.Add("cancelled"); continue; }
                    if (f == "parts")
                    {
                        var pieces = PartsExport.All(Get(lods[0]), vis); int shown = vis.ShownTriangles(Get(lods[0]));
                        var rs = Formats.Select(x => PartsExport.Run(job, lods[0], Path.Combine(carDir, "parts"), x, pieces)).ToList();
                        foreach (var x in rs) { if (!x.Ok) bad.Add($"{x.Format}: {x.Check}"); if (x.Triangles != shown) bad.Add($"{x.Format}: {x.Triangles} triangles, {shown} shown"); }
                        cells.Add(rs.All(x => x.Ok) ? $"OK {pieces.Count} pieces" : "FAIL");
                        continue;
                    }
                    var r = f switch
                    {
                        "obj" => SceneExport.Obj(job, Path.Combine(carDir, "obj")),
                        "fbx" => SceneExport.Fbx(job, Path.Combine(carDir, "fbx")),
                        _ => SceneExport.Glb(job, Path.Combine(carDir, "gltf")),
                    };
                    cells.Add(r.Ok ? $"OK {r.Triangles}" : "FAIL");
                    if (!r.Ok) bad.Add($"{f}: {r.Check}");
                }
                if (want == 0) bad.Add("no triangles");
            }
            catch (Exception ex)
            {
                bad.Add("FAIL " + ex.Message);
                while (cells.Count < 4 + formats.Length) cells.Add("-");
            }
            if (bad.Count == 0) ok++; else { failed++; problems.Add($"{entry.Name}: {string.Join("; ", bad)}"); }
            cells.Add(bad.Count == 0 ? "ok" : string.Join("; ", bad));
            tsv.Append(string.Join("\t", cells.Select(c => c.Replace('\t', ' ').Replace('\n', ' ')))).Append('\n');
            done++;
            progress?.Invoke(new Progress(done, cars.Count, entry.Name, ok, failed));
        }
        File.WriteAllText(Path.Combine(outDir, "export_all.tsv"), tsv.ToString(), new UTF8Encoding(true));
        var sb = new StringBuilder($"{done} of {cars.Count} cars exported ({string.Join(", ", formats)}) to {outDir}: ok {ok}, with problems {failed}");
        if (done < cars.Count) sb.Append(" (cancelled)");
        sb.Append('\n');
        foreach (var p in problems) sb.Append("  ").Append(p).Append('\n');
        File.WriteAllText(Path.Combine(outDir, "export_all.txt"), sb.ToString());
        return sb.ToString();
    }
}
