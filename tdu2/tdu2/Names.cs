using System.Collections.Concurrent;
using System.Text;

namespace Tdu2;

/// <summary>
/// The engine's 8-byte names: byte[i % 8] += character i (seen in the ZModeler2 TDU filters, 0x10005940, and in the data).
/// Up to 8 characters the name is readable; longer ones fold their tail into the first bytes ("BUMP_F_HR": B + R, then "UMP_F_H").
/// The fold cannot be undone alone, so long names come from a list of candidates and are accepted only when their key is the same.
/// </summary>
internal static class Names
{
    /// <summary>Keys that are not plain text and match no candidate (the tdu2 "names" command lists them).</summary>
    public static readonly ConcurrentDictionary<ulong, int> Unresolved = new();

    public static ulong Key(string name)
    {
        Span<byte> b = stackalloc byte[8];
        for (int i = 0; i < name.Length; i++) b[i % 8] += (byte)name[i];
        ulong k = 0;
        foreach (byte x in b) k = k << 8 | x;
        return k;
    }

    static readonly ConcurrentDictionary<ulong, string> Known = Build();

    static ConcurrentDictionary<ulong, string> Build()
    {
        var r = new ConcurrentDictionary<ulong, string>();
        foreach (var n in (Parameters + " " + Nodes).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) r.TryAdd(Key(n), n);
        return r;
    }

    /// <summary>Adds the names of the game's own files (textures and models are called like their file).</summary>
    public static void Learn(IEnumerable<string> fileStems)
    {
        foreach (var s in fileStems)
            if (s.Length > 8) { string u = s.ToUpperInvariant(); Known.TryAdd(Key(u), u); }
    }

    /// <summary>Material parameters and shader names: the words of the ZModeler2 filters whose key occurs in the game.</summary>
    const string Parameters = """
        BLINNCLRA BLINNCLRB COLOROPACITY DASHBOARD DIRTCOLOR DIRTCOLOR0 DIRTCOLOR1 DIRTCOLOR2 DIRTCOLOR3 DIRTDUSTCOLOR DIRTSCRATCH ENVDUSTPARAMS
        FLAKEABNS GLOSSLIGHT HEADLIGHTCAUSTICS HEATCOLOR ILUMCOLOR ILUMPARAM INTENSITY RAMPFLAKE REFLECTION SHADOWBOX SPECBLINN
        """;

    /// <summary>Scene nodes: part word + side + LOD combinations whose key occurs in the game's cars. The key proves the sum,
    /// not the word: the few keys with two sensible readings are D_WHEEL_xx (not N_ / P_) and BACK_xx (not JACK_).</summary>
    const string Nodes = """
        BACK_HR_L BACK_HR_R BACK_LR_L BACK_LR_R BODY_LR_01 BUMP_F_01_HR BUMP_F_HR BUMP_F_LR BUMP_F_MR BUMP_LR_F BUMP_LR_R BUMP_MR_F BUMP_MR_R
        BUMP_R_01_HR BUMP_R_HR BUMP_R_LR BUMP_R_MR COCK_LR_01 COCK_LR_02 COCK_LR_03 COCK_LR_04 COCK_LR_INT DOOR_LR_L DOOR_LR_R DOOR_L_A_1 DOOR_L_A_2
        DOOR_L_B_1 DOOR_L_B_2 DOOR_R_A_1 DOOR_R_A_2 DOOR_R_B_1 DOOR_R_B_2 D_BREAKING D_HEADLIGHT D_INT_HR_L D_INT_HR_R D_REVERSING D_TIRE_FL
        D_TIRE_FR D_TIRE_RL D_TIRE_RR D_WHEEL_FL D_WHEEL_FR D_WHEEL_RL D_WHEEL_RR EXHAUST_L EXHAUST_LR EXHAUST_R FOOT_HR_L FOOT_HR_R FOOT_LR_L
        FOOT_LR_R HAND_HR_L HAND_HR_R HAND_LR_L HAND_LR_R HARDTOP_INT HARDTOP_INT_LR HARDTOP_LR HARDTOP_MR HOOD_R_LR HOOD_R_MR INT_INT_03 LEATHER_EXT
        LEATHER_LR LGT_FL_MR LGT_FR_MR LGT_MR_FL LGT_MR_FL_02 LGT_MR_FR LGT_MR_FR_02 LGT_MR_RL LGT_MR_RL_02 LGT_MR_RR LGT_MR_RR_02 LGT_RL_MR
        LGT_RR_MR MIRROR_EXT MIRROR_HR MIRROR_HR_L MIRROR_HR_R MIRROR_INT MIRROR_MR PLATE_LR_01 REVERSING SEAT_HR_L SEAT_HR_R SEAT_LR_L SEAT_LR_R
        SEAT_L_HR SEAT_L_LR SEAT_R_HR SEAT_R_LR STIRRUP_FL STIRRUP_FR STIRRUP_RL STIRRUP_RR
        """;

    /// <summary>Text of a key (first character in the top byte).</summary>
    public static string Text(ulong key)
    {
        var sb = new StringBuilder(); bool plain = true;
        for (int i = 7; i >= 0; i--)
        {
            byte c = (byte)(key >> (8 * i));
            if (c == 0) break;
            bool ok = c >= 0x20 && c < 0x7F; plain &= ok;
            sb.Append(ok ? (char)c : '?');
        }
        if (plain) return sb.ToString();
        if (Known.TryGetValue(key, out var s)) return s;
        Unresolved.AddOrUpdate(key, 1, (_, n) => n + 1);
        return sb.ToString();
    }
}
