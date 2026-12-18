using System.Numerics;

namespace Tdu2;

/// <summary>What is drawn / exported and with which colour: one place for the viewer and the exporters.</summary>
internal static class LookRules
{
    /// <summary>
    /// Not drawn: helper boxes and billboard sprites, tyre ambient-occlusion discs (DETAIL ...AMBOC, multiplied over the rim
    /// in the game), tyre T_F_* caps (flat disc over the outer face = speed blur).
    /// </summary>
    public static bool Skip(PlacedMesh m, int pi)
    {
        var p = m.Geom.Prims[pi];
        if (p.IsHelper || p.Tris.Count == 0) return true;
        var mat = m.MaterialOf(pi);
        if (mat?.Diffuse is { } d && d.TexName.Contains("AMBOC")) return true;
        if (m.Source == "tire" && (mat?.Label ?? "").StartsWith("T_F_", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Light projections (materials "Caustics*"): additive runtime effects, hidden at the start in the viewer.</summary>
    public static bool IsCaustic(PlacedMesh m) =>
        m.Geom.Prims.Count > 0 && Enumerable.Range(0, m.Geom.Prims.Count).All(i => (m.MaterialOf(i)?.Label ?? "").StartsWith("Caustics", StringComparison.OrdinalIgnoreCase));

    /// <summary>TDU1 ground shadows and light glows (multiplied / added sheets, shadow volumes): hidden at the start.</summary>
    public static bool IsEffectV1(PlacedMesh m) => m.Geom.Prims.Any(p => p.V1) &&
        (m.Name.StartsWith("D_SHADOW") || m.Name.StartsWith("D_SPLANE") || m.Name.StartsWith("DS-") || m.Path.Contains("/D_SHADOW/") ||
         Enumerable.Range(0, m.Geom.Prims.Count).All(i => m.MaterialOf(i) is { } t && (t.BlendSrc == 9 || t.BlendDst == 2 && t.Diffuse?.Slot == "COLOR" || t.Label.StartsWith("CASTSHA"))));

    public static bool IsGlass(Material? mat)
    {
        string l = (mat?.Label ?? "").ToLowerInvariant();
        return l.Contains("glass") || l.StartsWith("wnd") || l.Contains("vitre");
    }

    public static bool IsPaint(Material? mat) => mat != null && mat.Params.ContainsKey("RAMPCLR3");   // TDU1 has no ramps: its PAINT* materials show their own colour

    /// <summary>Diffuse texture; tyres have a packed map in DETAIL (not a colour), so none.</summary>
    public static TexRef? Diffuse(PlacedMesh m, Material? mat) => m.Source == "tire" ? null : m.Look.Diffuse(mat);

    /// <summary>The paint shader blends 3 ramp colours by view angle; shown colour = mean of RAMPCLR1 and RAMPCLR2 (approximation).</summary>
    public static Vector3 PaintColor(Material m)
    {
        var a = m.Param("RAMPCLR1") ?? Vector4.One; var b = m.Param("RAMPCLR2") ?? a;
        return (new Vector3(a.X, a.Y, a.Z) + new Vector3(b.X, b.Y, b.Z)) / 2;
    }

    /// <summary>Base colour of a prim: paint variant for the paint shader, a dark rubber floor for tyres, else RAMPCLR1 / colour 0.</summary>
    public static Vector3 Color(PlacedMesh m, Material? mat, Material? paint)
    {
        if (mat == null) return Vector3.One;
        if (IsPaint(mat)) return PaintColor(paint ?? mat);
        if (m.Source == "tire") return mat.V1 ? new Vector3(0.09f) : Vector3.Max(mat.BaseColor, new Vector3(0.09f));   // TDU1: the dark of the rubber is in a packed map
        return mat.BaseColor;
    }

    public static string Label(PlacedMesh m, int pi) => m.MaterialOf(pi) is { } mat ? (mat.Label.Length > 0 ? mat.Label : mat.Name) : $"mat{m.Geom.Prims[pi].Material}";
}
