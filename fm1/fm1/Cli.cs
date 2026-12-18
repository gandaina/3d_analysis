// fm1: the old one-file csc tools of Fm1_CAB in one net9 CLI. Each tool keeps its own command line after its name:
//
//   fm1 cab     list|extract|verify|hashhunt ...   archives (fm1cab.cs header)
//   fm1 obj     <car_x.cab | car.carbin> <out dir> car -> OBJ per LOD + livery PNG + UV check (fm1obj.cs header)
//   fm1 xpr     <file.xpr> <out.png> | <archive> <entry> <out.png> | info ... | check <cabs folder>
//   fm1 census  carbin|xpr <cabs folder> [-v]      grammar / layout check on every file of the game
//   fm1 xbeptr  <default.xbe> ...                  string pointer tables of the xbe (xbeptr.cs header)
using System;
using System.Linq;

static class Fm1Cli
{
    static int Main(string[] a)
    {
        string[] rest = a.Skip(1).ToArray();
        switch (a.Length > 0 ? a[0].ToLowerInvariant() : "")
        {
            case "cab": return Fm1CabTool.Main(rest);
            case "obj": return Fm1Obj.Main(rest);
            case "xpr": return Fm1Xpr.Main(rest);
            case "census": return Fm1Census.Main(rest);
            case "xbeptr": return XbePtr.Main(rest);
        }
        Console.WriteLine("fm1 cab|obj|xpr|census|xbeptr ...   (see Cli.cs and each tool's source header)");
        return 1;
    }
}
