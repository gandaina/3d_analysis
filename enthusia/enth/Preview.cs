// Tiny software rasterizer -> PNG (no external libs). Flat shading, z-buffer, several views side by side.
using System.IO.Compression;
using System.Numerics;

static class Preview
{
    public static void Render(List<(Vector3 a, Vector3 b, Vector3 c, int group)> tris, string png, int size = 512)
    {
        var views = new (string name, Matrix4x4 rot)[]
        {
            ("3/4", Matrix4x4.CreateRotationY(MathF.PI * 0.75f) * Matrix4x4.CreateRotationX(0.45f)),
            ("side", Matrix4x4.CreateRotationY(MathF.PI / 2)),
            ("top", Matrix4x4.CreateRotationX(MathF.PI / 2)),
            ("front", Matrix4x4.CreateRotationY(MathF.PI)),
        };
        int W = size * views.Length, H = size;
        var img = new byte[W * H * 3];
        for (int i = 0; i < img.Length; i++) img[i] = 40;
        var lo = new Vector3(float.MaxValue); var hi = new Vector3(float.MinValue);
        foreach (var t in tris) { lo = Vector3.Min(lo, Vector3.Min(t.a, Vector3.Min(t.b, t.c))); hi = Vector3.Max(hi, Vector3.Max(t.a, Vector3.Max(t.b, t.c))); }
        var ctr = (lo + hi) / 2; float rad = (hi - lo).Length() / 2; if (rad <= 0) rad = 1;
        var light = Vector3.Normalize(new Vector3(0.4f, 0.8f, 0.5f));
        for (int v = 0; v < views.Length; v++)
        {
            var z = new float[size * size]; Array.Fill(z, float.MaxValue);
            foreach (var t in tris)
            {
                Vector3 P(Vector3 q) { var r = Vector3.Transform(q - ctr, views[v].rot); return new Vector3((r.X / rad * 0.48f + 0.5f) * size, (0.5f - r.Y / rad * 0.48f) * size, -r.Z); }
                var A = P(t.a); var B = P(t.b); var C = P(t.c);
                var nrm = Vector3.Cross(Vector3.Transform(t.b - t.a, views[v].rot), Vector3.Transform(t.c - t.a, views[v].rot));
                if (nrm.LengthSquared() == 0) continue;
                nrm = Vector3.Normalize(nrm);
                float sh = 0.25f + 0.75f * MathF.Abs(Vector3.Dot(nrm, light));
                var col = Palette(t.group);
                int x0 = (int)MathF.Max(0, MathF.Min(A.X, MathF.Min(B.X, C.X))), x1 = (int)MathF.Min(size - 1, MathF.Max(A.X, MathF.Max(B.X, C.X)));
                int y0 = (int)MathF.Max(0, MathF.Min(A.Y, MathF.Min(B.Y, C.Y))), y1 = (int)MathF.Min(size - 1, MathF.Max(A.Y, MathF.Max(B.Y, C.Y)));
                float area = (B.X - A.X) * (C.Y - A.Y) - (B.Y - A.Y) * (C.X - A.X);
                if (MathF.Abs(area) < 1e-9f) continue;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = x + 0.5f, py = y + 0.5f;
                        float w0 = ((B.X - px) * (C.Y - py) - (B.Y - py) * (C.X - px)) / area;
                        float w1 = ((C.X - px) * (A.Y - py) - (C.Y - py) * (A.X - px)) / area;
                        float w2 = 1 - w0 - w1;
                        if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                        float d = w0 * A.Z + w1 * B.Z + w2 * C.Z;
                        if (d >= z[y * size + x]) continue;
                        z[y * size + x] = d;
                        int o = (y * W + v * size + x) * 3;
                        img[o] = (byte)(col.X * sh); img[o + 1] = (byte)(col.Y * sh); img[o + 2] = (byte)(col.Z * sh);
                    }
            }
        }
        WritePng(png, img, W, H);
    }

    public record TexImg(byte[] Rgba, int W, int H);
    public record TTri(Vector3 A, Vector3 B, Vector3 C, Vector2 Ta, Vector2 Tb, Vector2 Tc, TexImg? Tex);

    /// Textured preview: 3/4, side, top, front. Alpha < 50% is discarded (cut-out); untextured = light grey.
    public static void RenderTextured(List<TTri> tris, string png, int size = 512)
    {
        var views = new[] {
            Matrix4x4.CreateRotationY(MathF.PI * 0.75f) * Matrix4x4.CreateRotationX(0.45f), Matrix4x4.CreateRotationY(MathF.PI / 2),
            Matrix4x4.CreateRotationX(MathF.PI / 2), Matrix4x4.CreateRotationY(MathF.PI) };
        int W = size * views.Length, H = size;
        var img = new byte[W * H * 3]; Array.Fill(img, (byte)40);
        var lo = new Vector3(float.MaxValue); var hi = new Vector3(float.MinValue);
        foreach (var t in tris) { lo = Vector3.Min(lo, Vector3.Min(t.A, Vector3.Min(t.B, t.C))); hi = Vector3.Max(hi, Vector3.Max(t.A, Vector3.Max(t.B, t.C))); }
        var ctr = (lo + hi) / 2; float rad = (hi - lo).Length() / 2; if (rad <= 0) rad = 1;
        var light = Vector3.Normalize(new Vector3(0.4f, 0.8f, 0.5f));
        for (int v = 0; v < views.Length; v++)
        {
            var z = new float[size * size]; Array.Fill(z, float.MaxValue);
            foreach (var t in tris)
            {
                Vector3 P(Vector3 q) { var r = Vector3.Transform(q - ctr, views[v]); return new Vector3((r.X / rad * 0.48f + 0.5f) * size, (0.5f - r.Y / rad * 0.48f) * size, -r.Z); }
                var A = P(t.A); var B = P(t.B); var C = P(t.C);
                var nrm = Vector3.Cross(Vector3.Transform(t.B - t.A, views[v]), Vector3.Transform(t.C - t.A, views[v]));
                if (nrm.LengthSquared() == 0) continue;
                float sh = 0.45f + 0.55f * MathF.Abs(Vector3.Dot(Vector3.Normalize(nrm), light));
                float area = (B.X - A.X) * (C.Y - A.Y) - (B.Y - A.Y) * (C.X - A.X); if (MathF.Abs(area) < 1e-9f) continue;
                int x0 = Math.Max(0, (int)MathF.Min(A.X, MathF.Min(B.X, C.X))), x1 = Math.Min(size - 1, (int)MathF.Max(A.X, MathF.Max(B.X, C.X)));
                int y0 = Math.Max(0, (int)MathF.Min(A.Y, MathF.Min(B.Y, C.Y))), y1 = Math.Min(size - 1, (int)MathF.Max(A.Y, MathF.Max(B.Y, C.Y)));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = x + 0.5f, py = y + 0.5f;
                        float w0 = ((B.X - px) * (C.Y - py) - (B.Y - py) * (C.X - px)) / area, w1 = ((C.X - px) * (A.Y - py) - (C.Y - py) * (A.X - px)) / area, w2 = 1 - w0 - w1;
                        if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                        float d = w0 * A.Z + w1 * B.Z + w2 * C.Z;
                        if (d >= z[y * size + x]) continue;
                        float r = 200, g = 200, bl = 200;
                        if (t.Tex != null)
                        {
                            var uv = t.Ta * w0 + t.Tb * w1 + t.Tc * w2;
                            int tx = ((int)MathF.Floor(uv.X * t.Tex.W) % t.Tex.W + t.Tex.W) % t.Tex.W, ty = ((int)MathF.Floor(uv.Y * t.Tex.H) % t.Tex.H + t.Tex.H) % t.Tex.H;
                            int s = (ty * t.Tex.W + tx) * 4;
                            if (t.Tex.Rgba[s + 3] < 128) continue;
                            r = t.Tex.Rgba[s]; g = t.Tex.Rgba[s + 1]; bl = t.Tex.Rgba[s + 2];
                        }
                        z[y * size + x] = d;
                        int o = (y * W + v * size + x) * 3;
                        img[o] = (byte)(r * sh); img[o + 1] = (byte)(g * sh); img[o + 2] = (byte)(bl * sh);
                    }
            }
        }
        WritePng(png, img, W, H);
    }

    /// Top-down orthographic map (X right, Z up on screen), colour = height ramp, shade = normal.Y.
    public static void RenderTop(List<(Vector3 a, Vector3 b, Vector3 c, int group)> tris, string png, int size = 1024)
    {
        var lo = new Vector3(float.MaxValue); var hi = new Vector3(float.MinValue);
        foreach (var t in tris) { lo = Vector3.Min(lo, Vector3.Min(t.a, Vector3.Min(t.b, t.c))); hi = Vector3.Max(hi, Vector3.Max(t.a, Vector3.Max(t.b, t.c))); }
        float span = MathF.Max(hi.X - lo.X, hi.Z - lo.Z) * 1.02f; if (span <= 0) span = 1;
        float cx = (lo.X + hi.X) / 2, cz = (lo.Z + hi.Z) / 2, hy = MathF.Max(hi.Y - lo.Y, 1);
        var img = new byte[size * size * 3]; Array.Fill(img, (byte)30);
        var z = new float[size * size]; Array.Fill(z, float.MinValue);
        foreach (var t in tris)
        {
            Vector3 P(Vector3 q) => new(((q.X - cx) / span + 0.5f) * size, (0.5f - (q.Z - cz) / span) * size, q.Y);
            var A = P(t.a); var B = P(t.b); var C = P(t.c);
            var n = Vector3.Cross(t.b - t.a, t.c - t.a); if (n.LengthSquared() == 0) continue; n = Vector3.Normalize(n);
            float sh = 0.35f + 0.65f * MathF.Abs(n.Y);
            float area = (B.X - A.X) * (C.Y - A.Y) - (B.Y - A.Y) * (C.X - A.X); if (MathF.Abs(area) < 1e-9f) continue;
            int x0 = Math.Max(0, (int)MathF.Min(A.X, MathF.Min(B.X, C.X))), x1 = Math.Min(size - 1, (int)MathF.Max(A.X, MathF.Max(B.X, C.X)));
            int y0 = Math.Max(0, (int)MathF.Min(A.Y, MathF.Min(B.Y, C.Y))), y1 = Math.Min(size - 1, (int)MathF.Max(A.Y, MathF.Max(B.Y, C.Y)));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float w0 = ((B.X - px) * (C.Y - py) - (B.Y - py) * (C.X - px)) / area, w1 = ((C.X - px) * (A.Y - py) - (C.Y - py) * (A.X - px)) / area, w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    float h = w0 * A.Z + w1 * B.Z + w2 * C.Z;
                    if (h <= z[y * size + x]) continue;
                    z[y * size + x] = h;
                    float k = Math.Clamp((h - lo.Y) / hy, 0, 1);
                    var col = Vector3.Lerp(new Vector3(40, 90, 160), new Vector3(120, 200, 90), MathF.Min(k * 2, 1));
                    if (k > 0.5f) col = Vector3.Lerp(new Vector3(120, 200, 90), new Vector3(250, 240, 220), (k - 0.5f) * 2);
                    int o = (y * size + x) * 3; img[o] = (byte)(col.X * sh); img[o + 1] = (byte)(col.Y * sh); img[o + 2] = (byte)(col.Z * sh);
                }
        }
        WritePng(png, img, size, size);
    }

    static Vector3 Palette(int g)
    {
        var p = new[] { new Vector3(220, 220, 220), new Vector3(230, 120, 90), new Vector3(110, 180, 240), new Vector3(140, 220, 120),
            new Vector3(240, 210, 90), new Vector3(200, 130, 230), new Vector3(110, 220, 210), new Vector3(240, 160, 190) };
        return p[((g % p.Length) + p.Length) % p.Length];
    }

    public static void WritePng(string path, byte[] rgb, int w, int h) => WritePng(path, rgb, w, h, 3);

    public static void WritePng(string path, byte[] rgb, int w, int h, int ch)
    {
        using var ms = new MemoryStream();
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        void Chunk(string type, byte[] data)
        {
            var len = BitConverter.GetBytes(data.Length); Array.Reverse(len); ms.Write(len);
            var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray(); ms.Write(td);
            var crc = BitConverter.GetBytes(Crc(td)); Array.Reverse(crc); ms.Write(crc);
        }
        var ihdr = new byte[13];
        var bw = BitConverter.GetBytes(w); Array.Reverse(bw); bw.CopyTo(ihdr, 0);
        var bh = BitConverter.GetBytes(h); Array.Reverse(bh); bh.CopyTo(ihdr, 4);
        ihdr[8] = 8; ihdr[9] = (byte)(ch == 4 ? 6 : 2);
        Chunk("IHDR", ihdr);
        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
                for (int y = 0; y < h; y++) { z.WriteByte(0); z.Write(rgb, y * w * ch, w * ch); }
            Chunk("IDAT", raw.ToArray());
        }
        Chunk("IEND", Array.Empty<byte>());
        File.WriteAllBytes(path, ms.ToArray());
    }

    /// Reads PNGs written by WritePng (RGB8, filter 0 only).
    public static (byte[] rgb, int w, int h) ReadOwnPng(string path)
    {
        var b = File.ReadAllBytes(path); int p = 8, w = 0, h = 0; var idat = new MemoryStream();
        while (p < b.Length)
        {
            int len = (b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3];
            string t = System.Text.Encoding.ASCII.GetString(b, p + 4, 4);
            if (t == "IHDR") { w = (b[p + 8] << 24) | (b[p + 9] << 16) | (b[p + 10] << 8) | b[p + 11]; h = (b[p + 12] << 24) | (b[p + 13] << 16) | (b[p + 14] << 8) | b[p + 15]; }
            if (t == "IDAT") idat.Write(b, p + 8, len);
            p += 12 + len;
        }
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress); var raw = new MemoryStream(); z.CopyTo(raw);
        var r = raw.ToArray(); var rgb = new byte[w * h * 3];
        int ch = r.Length >= h * (w * 4 + 1) ? 4 : 3; // own RGBA (colour type 6) or RGB
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                Buffer.BlockCopy(r, y * (w * ch + 1) + 1 + x * ch, rgb, (y * w + x) * 3, 3);
        return (rgb, w, h);
    }

    /// Grid of PNGs (nearest downscale to cell), with a white frame between cells.
    public static void Montage(List<string> pngs, string outPng, int cols, int cell)
    {
        int rows = (pngs.Count + cols - 1) / cols, W = cols * cell, H = rows * cell;
        var img = new byte[W * H * 3]; Array.Fill(img, (byte)255);
        for (int i = 0; i < pngs.Count; i++)
        {
            var (rgb, w, h) = ReadOwnPng(pngs[i]);
            int ox = (i % cols) * cell, oy = (i / cols) * cell;
            for (int y = 2; y < cell - 2; y++)
                for (int x = 2; x < cell - 2; x++)
                {
                    int sx = x * w / cell, sy = y * h / cell;
                    Buffer.BlockCopy(rgb, (sy * w + sx) * 3, img, ((oy + y) * W + ox + x) * 3, 3);
                }
        }
        WritePng(outPng, img, W, H);
    }

    static uint[]? _t;
    static uint Crc(byte[] d)
    {
        _t ??= Enumerable.Range(0, 256).Select(n => { uint c = (uint)n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();
        uint r = 0xFFFFFFFF; foreach (var x in d) r = _t[(r ^ x) & 0xFF] ^ (r >> 8); return r ^ 0xFFFFFFFF;
    }
}
