namespace Tdu2;
// Quick orthographic point plots (top, side, front) for format study.
static class Render
{
    // Flat-shaded z-buffer render: side, front, top and a 3/4 view. Coordinates: x lateral, y up, z forward.
    public static void Shaded(string path, List<(float x, float y, float z)> v, List<(int a, int b, int c, int m)> tris, int size = 480)
    {
        if (v.Count == 0) return;
        var views = new (string n, Func<(float x, float y, float z), (float u, float w, float d)> p)[]
        {
            ("side", q => (q.z, q.y, q.x)),
            ("front", q => (-q.x, q.y, -q.z)),
            ("top", q => (q.z, q.x, q.y)),
            ("3/4", q => { float cy = 0.766f, sy = 0.643f; float x1 = q.x * cy + q.z * sy, z1 = -q.x * sy + q.z * cy; float cx = 0.906f, sx = 0.423f; return (x1, q.y * cx - z1 * sx, q.y * sx + z1 * cx); })
        };
        int W = size * 2, H = size * 2;
        var px = new byte[W * H * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = 30; px[i + 1] = 32; px[i + 2] = 38; px[i + 3] = 255; }
        for (int vi = 0; vi < views.Length; vi++)
        {
            var proj = v.Select(views[vi].p).ToArray();
            float u0 = proj.Min(p => p.u), u1 = proj.Max(p => p.u), w0 = proj.Min(p => p.w), w1 = proj.Max(p => p.w);
            float span = Math.Max(u1 - u0, w1 - w0) * 1.05f;
            float cu = (u0 + u1) / 2, cw = (w0 + w1) / 2;
            int ox = (vi % 2) * size, oy = (vi / 2) * size;
            var zb = new float[size * size]; Array.Fill(zb, float.MinValue);
            foreach (var t in tris)
            {
                var A = proj[t.a]; var B = proj[t.b]; var C = proj[t.c];
                // normal in view space for shading
                float ax = B.u - A.u, ay = B.w - A.w, az = B.d - A.d, bx = C.u - A.u, by = C.w - A.w, bz = C.d - A.d;
                float nx = ay * bz - az * by, ny = az * bx - ax * bz, nz = ax * by - ay * bx;
                float nl = MathF.Sqrt(nx * nx + ny * ny + nz * nz); if (nl == 0) continue;
                float shade = MathF.Abs(nz / nl) * 0.75f + MathF.Max(0, ny / nl) * 0.25f;
                uint hc = (uint)(t.m * 2654435761u);
                byte r = (byte)((140 + (hc >> 8 & 115)) * shade), g = (byte)((140 + (hc >> 16 & 115)) * shade), bl = (byte)((140 + (hc >> 24 & 115)) * shade);
                float S(float val, float c) => (val - c) / span * (size - 1) + size / 2f;
                float x0 = S(A.u, cu), y0 = size - S(A.w, cw), x1 = S(B.u, cu), y1 = size - S(B.w, cw), x2 = S(C.u, cu), y2 = size - S(C.w, cw);
                int minx = Math.Max(0, (int)MathF.Floor(Math.Min(x0, Math.Min(x1, x2)))), maxx = Math.Min(size - 1, (int)MathF.Ceiling(Math.Max(x0, Math.Max(x1, x2))));
                int miny = Math.Max(0, (int)MathF.Floor(Math.Min(y0, Math.Min(y1, y2)))), maxy = Math.Min(size - 1, (int)MathF.Ceiling(Math.Max(y0, Math.Max(y1, y2))));
                float area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
                if (MathF.Abs(area) < 1e-6f) continue;
                for (int yy = miny; yy <= maxy; yy++)
                    for (int xx = minx; xx <= maxx; xx++)
                    {
                        float pxf = xx + 0.5f, pyf = yy + 0.5f;
                        float w0b = ((x1 - pxf) * (y2 - pyf) - (x2 - pxf) * (y1 - pyf)) / area;
                        float w1b = ((x2 - pxf) * (y0 - pyf) - (x0 - pxf) * (y2 - pyf)) / area;
                        float w2b = 1 - w0b - w1b;
                        if (w0b < 0 || w1b < 0 || w2b < 0) continue;
                        float d = w0b * A.d + w1b * B.d + w2b * C.d;
                        if (d <= zb[yy * size + xx]) continue;
                        zb[yy * size + xx] = d;
                        int p = ((oy + yy) * W + ox + xx) * 4;
                        px[p] = r; px[p + 1] = g; px[p + 2] = bl;
                    }
            }
        }
        Tex.WritePng(path, px, W, H, false);
    }

    public static void Points(string path, List<(float x, float y, float z, int m)> pts, int size = 400)
    {
        if (pts.Count == 0) return;
        float x0 = pts.Min(p => p.x), x1 = pts.Max(p => p.x), y0 = pts.Min(p => p.y), y1 = pts.Max(p => p.y), z0 = pts.Min(p => p.z), z1 = pts.Max(p => p.z);
        float span = Math.Max(x1 - x0, Math.Max(y1 - y0, z1 - z0));
        if (span <= 0) span = 1;
        int W = size * 3 + 20, H = size;
        var px = new byte[W * H * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = 24; px[i + 1] = 24; px[i + 2] = 28; px[i + 3] = 255; }
        void Plot(int view, float u, float v, int m)
        {
            int ix = view * (size + 10) + (int)((u) / span * (size - 1));
            int iy = size - 1 - (int)((v) / span * (size - 1));
            if (ix < 0 || ix >= W || iy < 0 || iy >= H) return;
            int p = (iy * W + ix) * 4;
            uint c = (uint)(m * 2654435761u);
            px[p] = (byte)(120 + (c >> 8 & 127)); px[p + 1] = (byte)(120 + (c >> 16 & 127)); px[p + 2] = (byte)(120 + (c >> 24 & 127));
        }
        foreach (var p in pts)
        {
            Plot(0, p.x - x0, p.z - z0, p.m);  // top: x vs z
            Plot(1, p.z - z0, p.y - y0, p.m);  // side: z vs y
            Plot(2, p.x - x0, p.y - y0, p.m);  // front: x vs y
        }
        Tex.WritePng(path, px, W, H, false);
        Console.WriteLine($"bbox x {x0}..{x1} y {y0}..{y1} z {z0}..{z1}");
    }
}
