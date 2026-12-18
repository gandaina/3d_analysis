// objview: reads an OBJ written by ExportObj back (v/vt/vn/f, usemtl, mtllib map_Kd PNG) and renders it the way a
// right-handed modeller shows it: counter-clockwise = front, back faces painted magenta, lambert shading on vn.
using System.Globalization;
using System.IO.Compression;
using System.Numerics;

static class ObjView
{
    static readonly bool NoAlpha = Environment.GetEnvironmentVariable("ENTH_NOALPHA") == "1";
    record Face(int[] V, int[] T, int[] N, Preview.TexImg? Tex);

    public static void Render(string objPath, string png, int size = 512)
    {
        var inv = CultureInfo.InvariantCulture;
        var dir = Path.GetDirectoryName(Path.GetFullPath(objPath))!;
        var V = new List<Vector3>(); var T = new List<Vector2>(); var N = new List<Vector3>(); var F = new List<Face>();
        var mats = new Dictionary<string, Preview.TexImg?>(); Preview.TexImg? cur = null;
        foreach (var line in File.ReadLines(objPath))
        {
            var s = line.Split(' ', StringSplitOptions.RemoveEmptyEntries); if (s.Length == 0) continue;
            float f(int i) => float.Parse(s[i], inv);
            switch (s[0])
            {
                case "mtllib": LoadMtl(Path.Combine(dir, s[1]), dir, mats); break;
                case "usemtl": cur = mats.GetValueOrDefault(s[1]); break;
                case "v": V.Add(new Vector3(f(1), f(2), f(3))); break;
                case "vt": T.Add(new Vector2(f(1), f(2))); break;
                case "vn": N.Add(new Vector3(f(1), f(2), f(3))); break;
                case "f":
                    var parts = s.Skip(1).Select(p => p.Split('/')).ToArray();
                    F.Add(new Face(parts.Select(p => int.Parse(p[0]) - 1).ToArray(),
                        parts.Select(p => p.Length > 1 && p[1] != "" ? int.Parse(p[1]) - 1 : -1).ToArray(),
                        parts.Select(p => p.Length > 2 ? int.Parse(p[2]) - 1 : -1).ToArray(), cur));
                    break;
            }
        }
        var lo = V.Aggregate(Vector3.Min); var hi = V.Aggregate(Vector3.Max);
        var ctr = (lo + hi) / 2; float rad = (hi - lo).Length() / 2;
        // right-handed views (car front = +Z, car's left = +X): front-left 3/4, rear-right 3/4, top, cockpit from above-behind, rear close-up
        var eyes = new[] { new Vector3(1.0f, 0.6f, 1.2f), new Vector3(-1.0f, 0.6f, -1.2f), new Vector3(0.001f, 1, 0), new Vector3(0, 0.9f, -0.5f), new Vector3(0, 0.15f, -1), new Vector3(0, 0.15f, 1), new Vector3(1, 0.1f, 0) };
        int W = size * eyes.Length, H = size; var img = new byte[W * H * 3]; Array.Fill(img, (byte)40);
        var light = Vector3.Normalize(new Vector3(0.3f, 1f, 0.6f));
        int back = 0, front = 0;
        for (int v = 0; v < eyes.Length; v++)
        {
            var eye = ctr + Vector3.Normalize(eyes[v]) * rad * 3;
            var view = Matrix4x4.CreateLookAt(eye, ctr, v == 2 ? Vector3.UnitZ : Vector3.UnitY);
            float zoom = v == 3 ? 2.0f : v == 4 || v == 5 ? 2.6f * (Environment.GetEnvironmentVariable("ENTH_ZOOM") is string zs ? float.Parse(zs, System.Globalization.CultureInfo.InvariantCulture) : 1f) : v == 6 ? 1.4f : 1f; // 5 = front close-up, 6 = side
            var z = new float[size * size]; Array.Fill(z, float.MaxValue);
            foreach (var fc in F)
            {
                var pv = fc.V.Select(i => Vector3.Transform(V[i], view)).ToArray();
                // camera looks down -Z: front face when its normal points to the eye (origin)
                bool isBack = Vector3.Dot(Vector3.Cross(pv[1] - pv[0], pv[2] - pv[0]), -pv[0]) < 0;
                if (v == 0) { if (isBack) back++; else front++; }
                var S = pv.Select(p => new Vector3((p.X / rad * 0.48f * zoom + 0.5f) * size, (0.5f - p.Y / rad * 0.48f * zoom) * size, -p.Z)).ToArray();
                float area = (S[1].X - S[0].X) * (S[2].Y - S[0].Y) - (S[1].Y - S[0].Y) * (S[2].X - S[0].X); if (MathF.Abs(area) < 1e-9f) continue;
                int x0 = Math.Max(0, (int)S.Min(p => p.X)), x1 = Math.Min(size - 1, (int)S.Max(p => p.X));
                int y0 = Math.Max(0, (int)S.Min(p => p.Y)), y1 = Math.Min(size - 1, (int)S.Max(p => p.Y));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = x + 0.5f, py = y + 0.5f;
                        float w0 = ((S[1].X - px) * (S[2].Y - py) - (S[1].Y - py) * (S[2].X - px)) / area, w1 = ((S[2].X - px) * (S[0].Y - py) - (S[2].Y - py) * (S[0].X - px)) / area, w2 = 1 - w0 - w1;
                        if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                        float d = w0 * S[0].Z + w1 * S[1].Z + w2 * S[2].Z;
                        if (d >= z[y * size + x]) continue;
                        float r = 200, g = 200, b = 200;
                        if (fc.Tex != null && fc.T[0] >= 0)
                        {
                            var uv = T[fc.T[0]] * w0 + T[fc.T[1]] * w1 + T[fc.T[2]] * w2;
                            int tx = ((int)MathF.Floor(uv.X * fc.Tex.W) % fc.Tex.W + fc.Tex.W) % fc.Tex.W;
                            int ty = ((int)MathF.Floor((1 - uv.Y) * fc.Tex.H) % fc.Tex.H + fc.Tex.H) % fc.Tex.H;
                            int si = (ty * fc.Tex.W + tx) * 4;
                            if (fc.Tex.Rgba[si + 3] < 128 && !NoAlpha) continue;
                            r = fc.Tex.Rgba[si]; g = fc.Tex.Rgba[si + 1]; b = fc.Tex.Rgba[si + 2];
                        }
                        float sh;
                        if (fc.N[0] >= 0) { var n = N[fc.N[0]] * w0 + N[fc.N[1]] * w1 + N[fc.N[2]] * w2; sh = 0.35f + 0.65f * MathF.Max(0, Vector3.Dot(Vector3.Normalize(n), light)); }
                        else { var n = Vector3.Normalize(Vector3.Cross(V[fc.V[1]] - V[fc.V[0]], V[fc.V[2]] - V[fc.V[0]])); sh = 0.35f + 0.65f * MathF.Max(0, Vector3.Dot(n, light)); }
                        if (isBack) { r = 255; g = 0; b = 255; sh = 1; }
                        z[y * size + x] = d;
                        int o = (y * W + v * size + x) * 3;
                        img[o] = (byte)Math.Min(255, r * sh); img[o + 1] = (byte)Math.Min(255, g * sh); img[o + 2] = (byte)Math.Min(255, b * sh);
                    }
            }
        }
        Preview.WritePng(png, img, W, H);
        for (int v = 0; v < eyes.Length; v++) // one file per view too (<png>_vN.png), easier to look at
        {
            var one = new byte[size * size * 3];
            for (int y = 0; y < size; y++) Buffer.BlockCopy(img, (y * W + v * size) * 3, one, y * size * 3, size * 3);
            Preview.WritePng(Path.ChangeExtension(png, null) + $"_v{v}.png", one, size, size);
        }
        int outN = 0, inN = 0, outF = 0, inF = 0;
        foreach (var fc in F)
        {
            var c = (V[fc.V[0]] + V[fc.V[1]] + V[fc.V[2]]) / 3 - ctr;
            var fnrm = Vector3.Cross(V[fc.V[1]] - V[fc.V[0]], V[fc.V[2]] - V[fc.V[0]]);
            if (Vector3.Dot(fnrm, c) > 0) outF++; else inF++;
            if (fc.N[0] >= 0) { if (Vector3.Dot(N[fc.N[0]] + N[fc.N[1]] + N[fc.N[2]], c) > 0) outN++; else inN++; }
        }
        Console.WriteLine($"away from the centre: face winding {outF} out / {inF} in, vertex normals {outN} out / {inN} in");
        Console.WriteLine($"{F.Count} faces; first view: {front} facing the camera, {back} facing away (magenta where visible)");
    }

    static void LoadMtl(string path, string dir, Dictionary<string, Preview.TexImg?> mats)
    {
        if (!File.Exists(path)) return;
        string? name = null;
        foreach (var line in File.ReadLines(path))
        {
            var s = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries); if (s.Length < 2) continue;
            if (s[0] == "newmtl") { name = s[1]; mats[name] = null; }
            else if (s[0] == "map_Kd" && name != null && File.Exists(Path.Combine(dir, s[1]))) mats[name] = ReadRgba(Path.Combine(dir, s[1]));
        }
    }

    /// Own RGBA PNG (colour type 6, filter 0) -> TexImg.
    static Preview.TexImg ReadRgba(string path)
    {
        var b = File.ReadAllBytes(path); int p = 8, w = 0, h = 0, ct = 6; var idat = new MemoryStream();
        while (p < b.Length)
        {
            int len = (b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3];
            string t = System.Text.Encoding.ASCII.GetString(b, p + 4, 4);
            if (t == "IHDR") { w = (b[p + 8] << 24) | (b[p + 9] << 16) | (b[p + 10] << 8) | b[p + 11]; h = (b[p + 12] << 24) | (b[p + 13] << 16) | (b[p + 14] << 8) | b[p + 15]; ct = b[p + 17]; }
            if (t == "IDAT") idat.Write(b, p + 8, len);
            p += 12 + len;
        }
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress); var raw = new MemoryStream(); z.CopyTo(raw);
        var r = raw.ToArray(); int ch = ct == 6 ? 4 : 3; var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int si = y * (w * ch + 1) + 1 + x * ch, di = (y * w + x) * 4;
                px[di] = r[si]; px[di + 1] = r[si + 1]; px[di + 2] = r[si + 2]; px[di + 3] = ch == 4 ? r[si + 3] : (byte)255;
            }
        return new Preview.TexImg(px, w, h);
    }
}
