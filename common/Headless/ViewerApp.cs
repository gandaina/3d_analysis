using System.Globalization;
using System.Text;
using Analysis3D.Export;
using Analysis3D.Rendering;
using Analysis3D.Ui;

namespace Analysis3D;

/// <summary>
/// Entry point of every viewer: <c>static int Main(string[] args) =&gt; ViewerApp.Run(new MyGame(), args);</c>
/// <list type="bullet">
/// <item>no argument / a folder: the window (the folder = the game data folder)</item>
/// <item>--shot &lt;data folder&gt; &lt;car search&gt; &lt;out.png&gt; [options]: off-screen render + report (see Shot)</item>
/// <item>--ui-check &lt;data folder&gt; &lt;report.txt&gt; [car search]: the real window off screen, exercised, saved with DrawToBitmap</item>
/// <item>--export-all &lt;data folder&gt; &lt;out dir&gt; [obj|fbx|glb|all|parts] [car filter]: every car, read back, export_all.txt/.tsv</item>
/// </list>
/// Exit code 0 = OK, 1 = problems, 2 = bad arguments. Headless modes never show a dialog and never save the settings.
/// </summary>
public static class ViewerApp
{
    public static int Run(IGame game, string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            if (args.Length > 0 && args[0] == "--shot") return Shot.Run(game, args);
            if (args.Length > 0 && args[0] == "--export-all") return ExportAllCli(game, args);
            if (args.Length > 0 && args[0] == "--ui-check") return UiCheck(game, args);
            if (args.Length > 0 && args[0].StartsWith("--")) { Usage(game, "unknown option " + args[0]); return 2; }
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, game.ToolName + "_error.txt"), ex.ToString());
            return 1;
        }
        Application.Run(new ViewerForm(game, args.Length > 0 ? args[0] : null));
        return 0;
    }

    static void Usage(IGame game, string why)
    {
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, game.ToolName + "_usage.txt"),
            why + "\n" + game.ToolName + " [data folder]\n" +
            "  --shot <data folder> <car search> <out.png> [--lod N] [--pick name=value]... [--size WxH] [--yaw D] [--pitch D] [--dist F]\n" +
            "         [--wire] [--flat] [--no-tex] [--no-alpha] [--no-env] [--aa N] [--hide part,part] [--export <dir> [--format obj|fbx|glb|all]]\n" +
            "  --ui-check <data folder> <report.txt> [car search]\n" +
            "  --export-all <data folder> <out dir> [obj|fbx|glb|all|parts] [car filter]\n");
    }

    internal static string? Resolve(IGame game, string picked, out string message)
    {
        message = $"Folder not found: {picked}";
        return Directory.Exists(picked) ? game.ResolveDataFolder(picked, out message) : null;
    }

    static int ExportAllCli(IGame game, string[] args)
    {
        if (args.Length < 3) { Usage(game, "--export-all needs <data folder> <out dir>"); return 2; }
        var folder = Resolve(game, args[1], out string msg);
        string outDir = args[2];
        Directory.CreateDirectory(outDir);
        if (folder == null) { File.WriteAllText(Path.Combine(outDir, "export_all.txt"), msg); return 2; }
        var formats = ExportAll.ParseFormat(args.Length > 3 ? args[3] : "all");
        if (formats == null) { File.WriteAllText(Path.Combine(outDir, "export_all.txt"), "unknown format " + args[3] + " (obj, fbx, glb, all or parts)"); return 2; }
        string filter = args.Length > 4 ? args[4] : "";
        var cars = game.ListCars(folder).Where(c => CarSession.Matches(c, filter)).ToList();
        string summary = ExportAll.Run(game, folder, cars, outDir, formats, null, null);
        return summary.Contains("with problems 0") && cars.Count > 0 ? 0 : 1;
    }

    static int UiCheck(IGame game, string[] args)
    {
        if (args.Length < 3) { Usage(game, "--ui-check needs <data folder> <report.txt>"); return 2; }
        string report = args[2], carSearch = args.Length > 3 ? args[3] : "";
        string result = "";
        using var form = new ViewerForm(game, args[1], headless: true) { StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000), ShowInTaskbar = false };
        form.Shown += (_, _) =>
        {
            try { result = form.UiCheck(carSearch, Path.ChangeExtension(report, ".png")); }
            catch (Exception ex) { result += "\nFAIL exception: " + ex; }
            form.BeginInvoke(form.Close);
        };
        Application.Run(form);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report))!);
        File.WriteAllText(report, result);
        return result.Split('\n').Any(l => l.TrimStart().StartsWith("FAIL")) ? 1 : 0;
    }
}

/// <summary>
/// --shot &lt;data folder&gt; &lt;car search&gt; &lt;out.png&gt; [--lod N] [--pick name=value]... [--size WxH] [--yaw D] [--pitch D]
/// [--dist F] [--wire] [--flat] [--no-tex] [--no-alpha] [--no-env] [--aa N] [--hide part,part] [--export &lt;dir&gt; [--format f]]
/// Renders off screen with the real renderer (no window, no mouse, no screen capture) and writes &lt;out&gt;.txt with the
/// parts and materials. --hide takes part names or keys; --export writes &lt;dir&gt;\&lt;car&gt;\obj|fbx|gltf as the window does.
/// </summary>
public static class Shot
{
    public static int Run(IGame game, string[] args)
    {
        if (args.Length < 4) return 2;
        string output = args[3];
        var report = new List<string>();
        var folder = ViewerApp.Resolve(game, args[1], out string msg);
        if (folder == null) { Write(output, [msg]); return 2; }
        var cars = game.ListCars(folder);
        var entry = CarSession.Find(cars, args[2]);
        if (entry == null) { Write(output, [$"no car matches '{args[2]}' among {cars.Count}"]); return 2; }

        int w = 1024, h = 768; int? lod = null; float? dist = null;
        string? export = null, hide = null, format = "all";
        var picks = new List<(string, string)>();
        var cam = new OrbitCamera();
        using var renderer = new Renderer();
        for (int i = 4; i < args.Length; i++)
            switch (args[i])
            {
                case "--lod": lod = int.Parse(args[++i]); break;
                case "--pick": { var kv = args[++i].Split('=', 2); picks.Add((kv[0], kv.Length > 1 ? kv[1] : "")); break; }
                case "--size": { var p = args[++i].Split('x'); w = int.Parse(p[0]); h = p.Length > 1 ? int.Parse(p[1]) : w; break; }
                case "--yaw": cam.Yaw = float.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--pitch": cam.Pitch = float.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--dist": dist = float.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--wire": renderer.Wireframe = true; break;
                case "--flat": renderer.Smooth = false; break;
                case "--no-tex": renderer.Textured = false; break;
                case "--no-alpha": renderer.TextureAlpha = false; break;
                case "--no-env": renderer.Reflections = false; break;
                case "--no-occlusion": renderer.VertexOcclusion = false; break;
                case "--aa": renderer.Antialiasing = int.Parse(args[++i]); break;
                case "--hide": hide = args[++i]; break;
                case "--export": export = args[++i]; break;
                case "--format": format = args[++i]; break;
                default: report.Add("unknown option ignored: " + args[i]); break;
            }

        using var session = new CarSession(game, folder, entry);
        foreach (var (k, v) in picks) report.Add(session.Pick(k, v) ? $"pick {k}={v}: {Describe(session, k)}" : $"pick {k}={v}: NOT FOUND");
        if (lod != null) { session.Lod = lod.Value; if (session.Lod != lod.Value) report.Add($"LOD {lod} does not exist, LOD {session.Lod} shown"); }
        var scene = session.Current;
        var vis = new Visibility();
        if (hide != null)
            foreach (var hname in hide.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = scene.AllParts().Where(p => p.Key.Equals(hname, StringComparison.OrdinalIgnoreCase) || p.Name.Equals(hname, StringComparison.OrdinalIgnoreCase)).ToList();
                if (parts.Count == 0) report.Add($"hide {hname}: no such part");
                foreach (var p in parts) vis.Set(p.Key, false);
            }

        using var gpu = new SceneGpu(renderer);
        var items = gpu.Items(scene, vis, null, out var min, out var max);
        cam.Frame(min, max);
        if (dist != null) cam.Distance = dist.Value;
        using var target = renderer.CreateOffscreenTarget(w, h);
        renderer.Render(target, cam, items, min, max);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        using (var bmp = renderer.ReadBitmap(target)) bmp.Save(output, System.Drawing.Imaging.ImageFormat.Png);

        var car = session.Car;
        report.Insert(0, $"{car.Name}: {(renderer.Software ? "WARP (software)" : "hardware")} device, {w}x{h}, MSAA {target.Samples}, LOD {scene.Lod} of [{string.Join(",", car.Lods.Select(l => l.Index))}]" +
            (car.Options.Count > 0 ? ", " + string.Join(", ", car.Options.Select(o => $"{o.Name} {o.Index} '{o.Values.ElementAtOrDefault(o.Index)?.Label}' of {o.Values.Count}")) : ""));
        report.Insert(1, $"drawn {items.Count} meshes: textured {items.Count(i => i.Texture != null)}, cutout {items.Count(i => i.Mode == AlphaMode.Cutout)}, blend {items.Count(i => i.Mode == AlphaMode.Blend)}, additive {items.Count(i => i.Mode == AlphaMode.Additive)}; box {Fmt(min)} .. {Fmt(max)}");
        report.Insert(2, $"triangles {scene.TriangleCount} (shown {vis.ShownTriangles(scene)}), parts {scene.AllParts().Count()}, vertex colours {(scene.HasVertexColors ? "yes" : "no")}");
        report.AddRange(car.Report(scene.Lod));
        foreach (var p in scene.AllParts())
        {
            report.Add($"part {p.Name} [key {p.Key}] {p.TriangleCount} tris{(vis.IsShown(p) ? "" : " HIDDEN")}");
            foreach (var m in p.Meshes)
                report.Add($"  {m.Name}: {m.TriangleCount} tris, {m.Positions.Length} verts, material {m.Material.Name} ({SceneExport.AlphaText(m.Material)}, texture {m.Material.Texture?.Name ?? "-"}" +
                    $"{(m.Material.Texture != null ? $" {m.Material.Texture.Width}x{m.Material.Texture.Height}" : "")}, colour {Fmt(m.Material.BaseColor)}, metal {m.Material.Metallic:0.##} rough {m.Material.Roughness:0.##}){(string.IsNullOrEmpty(m.Material.Note) ? "" : " - " + m.Material.Note)}");
        }
        bool ok = true;
        if (export != null)
        {
            var formats = ExportAll.ParseFormat(format ?? "all") ?? ExportAll.Formats;
            var job = new ExportJob { Car = car, Scene = session.Scene, Lods = car.Lods.Select(l => l.Index).ToList(), Visibility = vis, Tool = game.ToolName };
            string carDir = SceneExport.CarFolder(export, car);
            foreach (var f in formats)
            {
                var r = f switch
                {
                    "obj" => SceneExport.Obj(job, Path.Combine(carDir, "obj")),
                    "fbx" => SceneExport.Fbx(job, Path.Combine(carDir, "fbx")),
                    _ => SceneExport.Glb(job, Path.Combine(carDir, "gltf")),
                };
                report.Add(r.ToString());
                ok &= r.Ok;
            }
            var t = SceneExport.Textures(car, Path.Combine(carDir, "textures"));
            report.Add(t.ToString());
        }
        Write(output, report);
        return ok ? 0 : 1;
    }

    static string Describe(CarSession s, string name)
    {
        var o = s.Car.Options.FirstOrDefault(x => x.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        return o == null ? "-" : $"{o.Name} = {o.Index} '{o.Values[o.Index].Label}'";
    }

    static string Fmt(System.Numerics.Vector3 v) => string.Create(CultureInfo.InvariantCulture, $"({v.X:0.###}, {v.Y:0.###}, {v.Z:0.###})");
    static string Fmt(System.Numerics.Vector4 v) => string.Create(CultureInfo.InvariantCulture, $"({v.X:0.##}, {v.Y:0.##}, {v.Z:0.##}, {v.W:0.##})");

    static void Write(string png, IEnumerable<string> lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(png))!);
        File.WriteAllLines(Path.ChangeExtension(png, ".txt"), lines, new UTF8Encoding(false));
    }
}
