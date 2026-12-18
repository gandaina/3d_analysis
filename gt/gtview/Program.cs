namespace GtView;

// gtview [data folder]                                   the window
// gtview --shot <data folder> <car search> <out.png> ... off-screen render + report (README.md of 3d_analysis)
// gtview --ui-check <data folder> <report.txt> [car]      the real window off screen, saved with DrawToBitmap
// gtview --export-all <data folder> <out dir> [fmt] [car] every car, read back
// The data folder is GT5_VOL, GT6_VOL or the folder holding both; the car search also matches the model code
// (GT5 00010001, GT6 01230001) and the database label.
static class Program
{
    [STAThread]
    static int Main(string[] args) => Analysis3D.ViewerApp.Run(new GtGame(), args);
}
