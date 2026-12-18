using System.Globalization;
using FerrariStudio;

namespace FerrariView;

// ferrariview [data folder]                                    the window (data folder = PakFiles\Vehicles, the .bff files)
// ferrariview --shot <data folder> <car search> <out.png> ...  off-screen render + report (README.md of 3d_analysis)
// ferrariview --ui-check <data folder> <report.txt> [car]       the real window off screen, saved with DrawToBitmap
// ferrariview --export-all <data folder> <out dir> [fmt] [car]  every car, read back
//
// Console tool of the old FerrariStudio, kept before the common entry point takes over (decoder side, no window):
// ferrariview --info <car.bff> [bmt]                            parts, materials, textures, warnings
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--info")
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            var car = new FerrariCar(args[1]);
            Console.WriteLine($"{car.Name}: {car.Parts.Count} parts, LOD {string.Join(",", car.Lods)}, {car.Materials.Count} materials, {car.Textures.Count} textures");
            foreach (var p in car.Parts) Console.WriteLine($"  part {p.Name} lod {p.Lod} v {p.Mesh.Positions.Length} normals {(p.Mesh.Normals != null)} uv {(p.Mesh.Uv != null)} skin {p.Mesh.Skinned} prims {string.Join(",", p.Mesh.Primitives.Select(x => Path.GetFileNameWithoutExtension(x.Material.Replace('\\', '/'))))}");
            foreach (var m in car.Materials.Values) Console.WriteLine($"  mat {m.Name} shader {m.Shader} {string.Join(" ", m.Textures.Select(kv => kv.Key + "=" + kv.Value))}");
            if (args.Length > 2) foreach (var m in car.Materials.Values.Take(3)) foreach (var el in m.Elements) Console.WriteLine($"    {m.Name}: {string.Join(" | ", el)}");
            foreach (var t in car.Textures) Console.WriteLine($"  tex {t.Name} {t.Width}x{t.Height}");
            foreach (var w in car.Warnings) Console.WriteLine($"  WARN {w}");
            return 0;
        }
        return Analysis3D.ViewerApp.Run(new FerrariGame(), args);
    }
}
