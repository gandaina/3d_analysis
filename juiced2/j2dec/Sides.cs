using System.Numerics;

namespace Juiced2;

/// <summary>Panels modelled twice in one mesh: the same triangles in two materials, the second wound the other way (paint outside, lining
/// inside). The game draws each from its own side only; a two-sided viewer or an exported file would show the wrong one through.</summary>
public static class Sides
{
    const float Gap = 0.15f;   // cm
    readonly record struct Corner(int X, int Y, int Z);

    static Corner Key(Vector3 p) => new((int)MathF.Round(p.X * 50), (int)MathF.Round(p.Y * 50), (int)MathF.Round(p.Z * 50));
    static bool Less(Corner a, Corner b) => a.X != b.X ? a.X < b.X : a.Y != b.Y ? a.Y < b.Y : a.Z < b.Z;
    /// <summary>The triangle from its smallest corner on: turning it keeps the key, reversing it does not.</summary>
    static (Corner, Corner, Corner) Triangle(Corner a, Corner b, Corner c) => Less(a, b) && Less(a, c) ? (a, b, c) : Less(b, a) && Less(b, c) ? (b, c, a) : (c, a, b);
    static bool Outside(string m) => m.EndsWith("_BODY", StringComparison.OrdinalIgnoreCase) || m.EndsWith("_CARPARTS", StringComparison.OrdinalIgnoreCase) || m.Equals("CAR_CARBON", StringComparison.OrdinalIgnoreCase);

    /// <summary>Moves one of the two copies 1.5 mm towards the side it faces. Returns the triangles found double.</summary>
    public static int Separate(J2Mesh mesh)
    {
        var subs = mesh.Subs; if (subs.Length < 2) return 0;
        var keys = subs.Select(s => Array.ConvertAll(s.Positions, Key)).ToArray();
        var owner = new Dictionary<(Corner, Corner, Corner), int>();
        // outside materials first: the copy that meets a reversed one already there is the one that moves
        int found = 0;
        foreach (int s in Enumerable.Range(0, subs.Length).OrderBy(i => Outside(subs[i].Material) ? 0 : 1))
        {
            var (k, idx, pos) = (keys[s], subs[s].Indices, subs[s].Positions); var push = new Dictionary<Corner, Vector3>();
            for (int i = 0; i + 2 < idx.Length; i += 3)
            {
                Corner a = k[idx[i]], b = k[idx[i + 1]], c = k[idx[i + 2]];
                if (a == b || b == c || a == c) continue;
                if (owner.TryGetValue(Triangle(a, c, b), out int other) && other != s)
                {
                    var n = Vector3.Cross(pos[idx[i + 1]] - pos[idx[i]], pos[idx[i + 2]] - pos[idx[i]]);
                    if (n.LengthSquared() < 1e-12f) continue;
                    n = Vector3.Normalize(n); found++;   // stored winding: the cross product points out of the visible side
                    foreach (var q in new[] { a, b, c }) push[q] = push.GetValueOrDefault(q) + n;
                }
                owner.TryAdd(Triangle(a, b, c), s);
            }
            if (push.Count == 0) continue;
            for (int v = 0; v < pos.Length; v++)
                if (push.TryGetValue(k[v], out var d) && d.LengthSquared() > 1e-6f) pos[v] += Vector3.Normalize(d) * Gap;
        }
        return found;
    }
}
