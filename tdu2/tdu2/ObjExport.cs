using System.Globalization;
using System.Numerics;
using System.Text;

namespace Tdu2;

/// <summary>
/// OBJ for ZModeler 2 (it names objects after usemtl): one material per object + game material, named
/// "&lt;instance&gt;__&lt;material label&gt;", diffuse texture as PNG next to the .mtl. Positions in world space (metres),
/// normals DEC3N, v flipped (OBJ convention). One file per LOD: &lt;name&gt;_lod&lt;N&gt;.obj.
/// </summary>
internal static class ObjExport
{
    static readonly CultureInfo C = CultureInfo.InvariantCulture;

    public static string Clean(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
        return sb.ToString().Trim('_') is { Length: > 0 } r ? r : "x";
    }

    public static string Write(CarModel cm, CarModel? interior, string dir, string name, IEnumerable<int> lods, Material? paint = null, Func<PlacedMesh, int, bool>? include = null)
    {
        Directory.CreateDirectory(dir);
        var written = new Dictionary<string, string>();   // texture path -> png file name
        var report = new List<string>();
        foreach (int lod in lods)
        {
            var meshes = cm.Meshes.Where(m => m.Lod == lod).ToList();
            if (lod == 0 && interior != null) meshes.AddRange(interior.Meshes.Where(m => m.Lod == 0));
            if (meshes.Count == 0) continue;
            string objName = $"{name}_lod{lod}";
            var obj = new StringBuilder($"# TDU2 Xbox 360 export, {name} LOD {lod}\nmtllib {objName}.mtl\n");
            var mtl = new StringBuilder();
            var mtlDone = new HashSet<string>();
            int vBase = 1, tris = 0;
            foreach (var pm in meshes)
                for (int pi = 0; pi < pm.Geom.Prims.Count; pi++)
                {
                    var p = pm.Geom.Prims[pi];
                    if (LookRules.Skip(pm, pi) || (include != null && !include(pm, pi))) continue;
                    var mat = pm.MaterialOf(pi);
                    string label = LookRules.Label(pm, pi);
                    string mname = Clean(pm.Name) + "__" + Clean(label);
                    if (mtlDone.Add(mname))
                    {
                        mtl.Append($"newmtl {mname}\n");
                        var col = LookRules.Color(pm, mat, paint);
                        mtl.Append(string.Format(C, "Kd {0:F4} {1:F4} {2:F4}\n", col.X, col.Y, col.Z));
                        if (LookRules.Diffuse(pm, mat) is { } tex)
                        {
                            if (!written.TryGetValue(tex.Path, out var png))
                            {
                                png = Clean(tex.Name) + ".png";
                                try
                                {
                                    var t = Tex2db.Parse(tex.Load());
                                    if (t.DecodeRgba() is { } px) Tex.WritePng(Path.Combine(dir, png), px, t.Width, t.Height); else png = "";
                                }
                                catch { png = ""; }
                                written[tex.Path] = png;
                            }
                            if (png != "") mtl.Append($"map_Kd {png}\n");
                        }
                        mtl.Append('\n');
                    }
                    int nv = p.Pos.Length / 3;
                    var nm = Matrix4x4.Transpose(Matrix4x4.Invert(pm.World, out var inv) ? inv : Matrix4x4.Identity);
                    for (int i = 0; i < nv; i++)
                    {
                        var v = CarModel.Transform(p.Pos[i * 3], p.Pos[i * 3 + 1], p.Pos[i * 3 + 2], pm.World);
                        obj.Append(string.Format(C, "v {0:F5} {1:F5} {2:F5}\n", v.X, v.Y, v.Z));
                    }
                    for (int i = 0; i < nv; i++)
                    {
                        var n = Vector3.TransformNormal(p.NormalAt(i), nm);
                        if (n.LengthSquared() > 1e-12f) n = Vector3.Normalize(n);
                        obj.Append(string.Format(C, "vn {0:F4} {1:F4} {2:F4}\n", n.X, n.Y, n.Z));
                    }
                    bool uv = p.Uv.Length > 0;
                    if (uv) for (int i = 0; i < nv; i++) obj.Append(string.Format(C, "vt {0:F5} {1:F5}\n", p.Uv[0][i * 2], 1 - p.Uv[0][i * 2 + 1]));
                    obj.Append($"o {Clean(pm.Name)}\ng {Clean(pm.Path)}\nusemtl {mname}\n");
                    foreach (var t in p.Tris)
                    {
                        int a = vBase + t.A, b = vBase + t.B, c = vBase + t.C;
                        obj.Append(uv ? $"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}\n" : $"f {a}//{a} {b}//{b} {c}//{c}\n");
                    }
                    vBase += nv; tris += p.Tris.Count;
                }
            File.WriteAllText(Path.Combine(dir, objName + ".obj"), obj.ToString());
            File.WriteAllText(Path.Combine(dir, objName + ".mtl"), mtl.ToString());
            report.Add($"{objName}.obj {tris} tris, {mtlDone.Count} materials");
        }
        return string.Join("; ", report) + $"; {written.Values.Count(v => v != "")} textures";
    }
}
