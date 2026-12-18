// Part type ids (u16 after the node id of each draw run). The game files hold no names: these names come from
// position, size, materials and textures, compared on Ferrari 288 GTO and Callaway Sledgehammer (C4).
// Ids without a name are exported as pXX.
static class PartNames
{
    enum Side { None, LR, Wheel }

    static readonly Dictionary<int, (string Name, Side Side)> Names = new();

    static void Add(int from, int to, string name, Side side) { for (int i = from; i <= to; i++) Names[i] = (name, side); }

    static PartNames()
    {
        Add(0x01, 0x04, "tyre", Side.Wheel);
        Add(0x05, 0x08, "rim", Side.Wheel);
        Add(0x09, 0x0C, "rim_blur", Side.Wheel);       // flat disc on the outer face, spinning-rim texture
        Add(0x0D, 0x10, "rim_barrel", Side.Wheel);     // 60-triangle cylinder, rim width and diameter
        Add(0x11, 0x14, "brake_disc2", Side.Wheel);    // second disc (18 cars), one material per wheel
        Add(0x15, 0x18, "brake_disc", Side.Wheel);
        Add(0x19, 0x1C, "caliper", Side.Wheel);
        Add(0x1D, 0x27, "lamp_lit", Side.LR);          // type 10 material: texture A = lit lamp
        Add(0x2F, 0x2F, "exhaust", Side.LR);
        Add(0x32, 0x32, "exhaust", Side.LR);
        Add(0x39, 0x3A, "headlight", Side.LR);         // black housing + white glass material
        Add(0x3B, 0x3C, "headlight_glass", Side.LR);
        Add(0x41, 0x42, "numberplate", Side.LR);
        Add(0x53, 0x53, "steering_wheel", Side.None);
        Add(0x58, 0x58, "rear_lid", Side.None);
        Add(0x59, 0x59, "front_lid", Side.None);
        Add(0x5A, 0x5A, "bumper_front", Side.None);
        Add(0x5B, 0x5B, "bumper_rear", Side.None);
        Add(0x65, 0x65, "gauges", Side.None);
        Add(0x67, 0x67, "gauges2", Side.None);
        Add(0x6F, 0x70, "needle", Side.None);
        Add(0x85, 0x89, "needle", Side.None);
        Add(0x95, 0x95, "windscreen", Side.None);
        Add(0x96, 0x96, "rear_window", Side.None);
        Add(0x9D, 0x9E, "mirror", Side.LR);
        Add(0x9F, 0xA0, "side_window", Side.LR);
        Add(0xA1, 0xA1, "rearview_mirror", Side.None);
        Add(0xA3, 0xA4, "wiper", Side.None);
        Add(0xC9, 0xE0, "lamp", Side.LR);              // type 9 material: texture C = intact lamp
    }

    // Parts 0x28-0x2B (PGR3) are big light overlays (lamp atlas, type 6, additive in game) lying on the body: kept out of the main OBJ,
    // a modeller shows them opaque over the paint. They go to <car>_LODn_lights.obj.
    public static bool IsOverlay(int part, IEnumerable<uint> matTypes) => part >= 0x28 && part <= 0x2B && matTypes.All(t => t == 6 || t == 2);

    // Part name without side / front-rear: used as the prefix of material names.
    public static string Base(int part, (float x, float y, float z) s)
        => part == 0 ? (s.z > 3f ? "body" : "interior") : Names.TryGetValue(part, out var n) ? n.Name : $"p{part:X2}";

    // Shader class of a material, from its type field. Inferred from what uses each type over 123 cars
    // (type 1 = white base colour on body, mirrors and lids; 4 = windows; 9/10 = lamp off/on; 11/13 = brake discs ...).
    public static string Class(uint type) => type switch
    {
        1 => "paint", 2 => "base", 3 => "flat", 4 => "glass", 6 => "decal", 7 => "decal2", 8 => "metal",
        9 => "lamp", 10 => "lamp_lit", 11 => "disc", 12 => "trim", 13 => "disc2", 0 => "none", _ => $"t{type}"
    };

    // Car axes (game data): +x = car's left, y up, -z = front. Box centre in game coordinates.
    public static string Name(int part, (float x, float y, float z) c, (float x, float y, float z) s)
    {
        if (part == 0) return s.z > 3f ? "body" : "interior";
        if (!Names.TryGetValue(part, out var n)) return $"p{part:X2}";
        string lr = c.x > 0.05f ? "L" : c.x < -0.05f ? "R" : "C";
        string fr = c.z < 0 ? "F" : "R";
        return n.Side switch
        {
            Side.Wheel => $"{n.Name}_{fr}{lr}",
            Side.LR => $"{n.Name}_{(n.Name.StartsWith("lamp") ? (fr == "F" ? "front_" : "rear_") : "")}{lr}",
            _ => n.Name
        };
    }
}

