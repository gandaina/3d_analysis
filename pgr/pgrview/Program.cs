namespace PgrView;

// pgrview [data folder]                                   the window
// pgrview --shot <data folder> <car search> <out.png> ... off-screen render + report (README.md of 3d_analysis)
// pgrview --ui-check <data folder> <report.txt> [car]      the real window off screen, saved with DrawToBitmap
// pgrview --export-all <data folder> <out dir> [fmt] [car] every car, read back
static class Program
{
    [STAThread]
    static int Main(string[] args) => Analysis3D.ViewerApp.Run(new PgrGame(), args);
}
