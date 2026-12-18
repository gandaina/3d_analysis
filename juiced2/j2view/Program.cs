namespace J2View;

// j2view [game folder] | --shot | --ui-check | --export-all (README.md of 3d_analysis)
static class Program
{
    [STAThread]
    static int Main(string[] args) => Analysis3D.ViewerApp.Run(new J2Game(), args);
}
