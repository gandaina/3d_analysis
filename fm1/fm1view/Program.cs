namespace Fm1View;

// fm1view [data folder]                                   the window
// fm1view --shot <data folder> <car search> <out.png> ... off-screen render + report (README.md of 3d_analysis)
// fm1view --ui-check <data folder> <report.txt> [car]      the real window off screen, saved with DrawToBitmap
// fm1view --export-all <data folder> <out dir> [fmt] [car] every car, read back
static class Program
{
    [STAThread]
    static int Main(string[] args) => Analysis3D.ViewerApp.Run(new Fm1Game(), args);
}
