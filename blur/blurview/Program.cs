using BlurViewer;

namespace BlurView;

// blurview [data folder]                                    the window (data folder = extracted BLUR, holds cache\root.pak)
// blurview --shot <data folder> <car search> <out.png> ...  off-screen render + report (README.md of 3d_analysis)
// blurview --ui-check <data folder> <report.txt> [car]       the real window off screen, saved with DrawToBitmap
// blurview --export-all <data folder> <out dir> [fmt] [car]  every car, read back
//
// BLUR console tools of the old BlurViewer, kept before the common entry point takes over (decoder side, no window):
// blurview --pak-index <root.pak> [out.txt]                 entry list: name, size, data offset
// blurview --pak-extract <root.pak> <entry> <out file>      one entry (e.g. \models\vehicles\audi_s3_stock.model)
// blurview --pak-extract-all <root.pak> <dir>               every entry
// blurview --describe-360 <file> <out.txt>                  tagged container records
// blurview --inspect-model <file.model> [out.txt]           model structure report
// blurview --texture-png <file> <out dir>                   texture file -> PNG
// blurview --model-textures <file.model> <out dir>          the textures embedded in a model -> PNG
// blurview --lab <...>                                      texture binding lab (BindLab)
// blurview --model-textures-safe <file.model> <out dir>     internal: child process of the texture decode (xcompress64
//                                                           can crash on a chunk; the parent retries without it)
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length >= 3 && args[0] == "--model-textures-safe") return BlurTextureDecoder.RunSafeChild(args[1], args[2]);
        if (args.Length >= 3 && args[0] == "--lab") { BindLab.Run(args); return 0; }
        if (args.Length >= 2 && args[0] == "--pak-index")
        {
            var archive = new Pak2Archive(args[1]);
            string output = args.Length >= 3 ? args[2] : args[1] + ".index.txt";
            File.WriteAllLines(output, archive.Entries.Select(e => $"{e.Name}\t{e.Size}\t0x{e.DataOffset:X}"));
            return 0;
        }
        if (args.Length >= 4 && args[0] == "--pak-extract")
        {
            var archive = new Pak2Archive(args[1]);
            var entry = archive.Entries.FirstOrDefault(e => string.Equals(e.Name, args[2], StringComparison.OrdinalIgnoreCase))
                ?? throw new FileNotFoundException($"PAK entry not found: {args[2]}");
            File.WriteAllBytes(args[3], archive.Extract(entry));
            return 0;
        }
        if (args.Length >= 3 && args[0] == "--pak-extract-all")
        {
            var archive = new Pak2Archive(args[1]);
            var result = archive.ExtractAll(args[2], (done, total, name) => Console.WriteLine($"{done}/{total} {name}"));
            Console.WriteLine($"Done: {result.Files} files, {result.Directories} folders, {result.Bytes:N0} bytes, {result.Failures} extraction errors.");
            return result.Failures == 0 ? 0 : 1;
        }
        if (args.Length >= 3 && args[0] == "--describe-360") { File.WriteAllText(args[2], TaggedContainer.Describe(args[1])); return 0; }
        if (args.Length >= 3 && args[0] == "--texture-png")
        {
            foreach (string output in BlurTextureDecoder.ExportTextureFile(args[1], args[2])) Console.WriteLine(output);
            return 0;
        }
        if (args.Length >= 3 && args[0] == "--model-textures")
        {
            foreach (string output in BlurTextureDecoder.ExportModelTextures(args[1], args[2])) Console.WriteLine(output);
            return 0;
        }
        if (args.Length >= 2 && args[0] == "--inspect-model")
        {
            string report = BlurModelInspector.Describe(args[1]);
            if (args.Length >= 3) File.WriteAllText(args[2], report); else Console.WriteLine(report);
            return 0;
        }
        return Analysis3D.ViewerApp.Run(new BlurGame(), args);
    }
}
