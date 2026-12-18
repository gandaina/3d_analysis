using System.Globalization;
using Ps3FerrariStudio;

namespace FerrariPs3View;

// ferrarips3view [data folder]                                    the window (data folder = ...\PS3\BURN, holds CDFILES.DAT)
// ferrarips3view --shot <data folder> <car search> <out.png> ...  off-screen render + report (README.md of 3d_analysis)
// ferrarips3view --ui-check <data folder> <report.txt> [car]       the real window off screen, saved with DrawToBitmap
// ferrarips3view --export-all <data folder> <out dir> [fmt] [car]  every car, read back
//
// Console tool of the old PS3FerrariStudio, kept before the common entry point takes over (decoder side, no window):
// ferrarips3view --info <CDFILES.DAT> <CAR>                        banks, meshes, nodes, materials, warnings
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length >= 3 && args[0] == "--info")
        {
            var archive = Ps3FerrariArchive.Open(args[1]);
            var car = new Ps3Car(archive, args[2]);
            foreach (var b in car.Banks) Console.WriteLine($"{b.Name}: {b.Entries.Count} entries, {b.Data.Length} bytes; " + string.Join(" ", b.Entries.GroupBy(e => e.Type).OrderBy(g => g.Key).Select(g => $"{g.Key:X2}x{g.Count()}")));
            foreach (var (m, t, p) in car.Meshes) Console.WriteLine($"mesh {m}: {p.Count} primitives, VB {string.Join(",", p.Select(x => x.VertexBuffer).Distinct())}, tri {p.Sum(x => x.Indices.Length / 3)}");
            foreach (var b in car.Banks)
                foreach (var e in b.Entries.Where(e => e.Type is Arc3Bank.Model or Arc3Bank.Attachment))
                {
                    var s = b.Span(e).ToArray();
                    var f = Enumerable.Range(0, Math.Min(20, s.Length / 4)).Select(i => System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(s[(i * 4)..]).ToString("0.###", CultureInfo.InvariantCulture));
                    Console.WriteLine($"node {b.Name} {e.Type:X2} {e.Name}: {string.Join(" ", f)}");
                }
            foreach (var b in car.Banks.Where(b => b.Name.Contains("_0.ARC")))
            {
                var tl = b.Entries.Where(e => e.Type is Arc3Bank.Texture or Arc3Bank.ReferencedTexture).Select(e => e.Name).ToList();
                foreach (var e in b.Entries.Where(e => e.Type == Arc3Bank.Material))
                {
                    var m = Ps3Car.ReadMaterial(b, e);
                    Console.WriteLine($"mat {b.Name} {m.Name}: {string.Join(", ", m.Textures.Select(i => i >= 0 && i < tl.Count ? tl[i] : $"#{i}?"))} | {string.Join(" ", m.Params.Select(kv => $"{kv.Key:X}=[{string.Join(",", kv.Value.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture)))}]"))}");
                }
            }
            foreach (var w in car.Warnings) Console.WriteLine("WARN " + w);
            return 0;
        }
        return Analysis3D.ViewerApp.Run(new Ps3Game(), args);
    }
}
