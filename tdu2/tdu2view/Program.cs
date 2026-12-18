namespace Tdu2View;

// tdu2view [game folder]                                    the window
// tdu2view --shot <game folder> <car search> <out.png> ...  off-screen render + report (README.md of 3d_analysis)
// tdu2view --ui-check <game folder> <report.txt> [car]      the real window off screen, saved with DrawToBitmap
// tdu2view --export-all <game folder> <out dir> [fmt] [car] every car, read back
// game folder = the TDU2 Xbox 360 folder with bigfile0..2.map/.big (E:\DEV\TDU_DEV\TDU2_DEV)
static class Program
{
    [STAThread]
    static int Main(string[] args) => Analysis3D.ViewerApp.Run(new Tdu2Game(), args);
}
