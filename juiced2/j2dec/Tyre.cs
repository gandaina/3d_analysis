using System.Globalization;
using System.Numerics;

namespace Juiced2;

/// <summary>TyreCode of physics\X.txt, e.g. 225/45R17: width in mm, side wall in % of the width, rim diameter in inches.</summary>
public readonly record struct TyreSize(float Width, float Aspect, float Rim)
{
    public float RimRadius => Rim * 1.27f;                                  // cm
    public float OuterRadius => RimRadius + Width * Aspect * 0.001f;        // cm
    public override string ToString() => FormattableString.Invariant($"{Width}/{Aspect}R{Rim}");

    public static TyreSize? Parse(string s)
    {
        var p = s.Split('/', 'R', 'r');
        float F(int i) => float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0;
        return p.Length == 3 && F(0) > 0 && F(1) > 0 && F(2) > 0 ? new TyreSize(F(0), F(1), F(2)) : null;
    }
}

/// <summary>The cross-section every tyre of the game is turned from: the Bezier spline TYRE_PROFILE in cars\shared.jfs (x = across, y = radius,
/// cm, from the outer bead at -X to the inner one). The rims are all modelled for this section, whatever their real size.</summary>
public sealed class TyreProfile
{
    public const uint Hash = 0x09B1C70B;
    public required Vector2[] Points { get; init; }
    public float Bead => Points.Min(p => p.Y);
    public float Outer => Points.Max(p => p.Y);
    public float HalfWidth => Points.Max(p => p.X);

    public static TyreProfile Parse(byte[] b, int steps = 3)
    {
        int n = b.Length < 0x68 ? 0 : Bin.I32(b, 0x64);
        if (n < 2 || 0x68 + 36L * n > b.Length) throw new InvalidDataException("not a spline");
        Vector2 P(int i) => new(Bin.F32(b, 0x68 + 12 * i), Bin.F32(b, 0x6C + 12 * i));   // per knot: point, handle in, handle out
        var r = new List<Vector2> { P(0) };
        for (int k = 0; k + 1 < n; k++)
            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps, u = 1 - t;
                r.Add(u * u * u * P(3 * k) + 3 * u * u * t * P(3 * k + 2) + 3 * u * t * t * P(3 * k + 4) + t * t * t * P(3 * k + 3));
            }
        return new TyreProfile { Points = r.ToArray() };
    }

    /// <summary>Scale that takes a rim of the game to a tyre size (x = width, y = radius), as the game does.</summary>
    public Vector2 RimScale(TyreSize s) => new(s.Width / (HalfWidth * 20), s.RimRadius / Bead);

    /// <summary>The tyre: bead and width scaled with the rim, side wall as tall as the size says (the game's shader stretches only that).</summary>
    public J2SubMesh Build(TyreSize s, string material, int around = 72)
    {
        var k = RimScale(s); float wall = (s.OuterRadius - s.RimRadius) / (Outer - Bead);
        var line = Points.Select(p => new Vector2(p.X * k.X, s.RimRadius + (p.Y - Bead) * wall)).ToArray();
        var length = new float[line.Length];                                // u runs along the section as modelled, so the sheet fits every size
        for (int i = 1; i < line.Length; i++) length[i] = length[i - 1] + Vector2.Distance(Points[i], Points[i - 1]);
        int rows = line.Length, stride = around + 1;
        var pos = new Vector3[rows * stride]; var nrm = new Vector3[pos.Length]; var uv = new Vector2[pos.Length]; var idx = new List<int>((rows - 1) * around * 6);
        for (int i = 0; i < rows; i++)
        {
            var d = Vector2.Normalize(line[Math.Min(i + 1, rows - 1)] - line[Math.Max(i - 1, 0)]); var n = new Vector2(-d.Y, d.X);
            for (int j = 0; j <= around; j++)
            {
                var (sin, cos) = MathF.SinCos(j * MathF.Tau / around); int v = i * stride + j;
                pos[v] = new(line[i].X, line[i].Y * cos, line[i].Y * sin); nrm[v] = new(n.X, n.Y * cos, n.Y * sin);
                uv[v] = new(0.98f - 0.96f * length[i] / length[^1], 2f * j / around);   // the sheet goes round twice; u = 0.98 at the outer bead
                if (i > 0 && j > 0) idx.AddRange(new[] { v - stride - 1, v - 1, v, v - stride - 1, v, v - stride });
            }
        }
        return new J2SubMesh { Material = material, Positions = pos, Normals = nrm, Uv0 = uv, Indices = idx.ToArray() };
    }
}
