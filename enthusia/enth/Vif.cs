// PS2 VIF stream reader for Enthusia PC models (CA06 cars / BG06 tracks).
using System.Text;

static class Vif
{
    public record Cmd(int Pos, byte Op, byte Num, ushort Imm, int DataPos, int DataLen);

    public static int UnpackBytes(byte op, int num)
    {
        int vn = (op >> 2) & 3, vl = op & 3;
        int bits = (32 >> vl) * (vn + 1) * (num == 0 ? 256 : num);
        if (vl == 3) bits = 16 * (num == 0 ? 256 : num); // V4-5
        return ((bits / 8) + 3) & ~3;
    }

    /// Material header at qword boundary: 8 info bytes then 8 bytes FF, then 16 zero bytes.
    /// Header qword: u16 id, u8 kind, u8 n, n x u16, rest 0xFF. A fully-0xFF qword is padding (also skipped).
    public static bool IsMatHeader(byte[] b, int p)
    {
        if (p + 16 > b.Length || (p & 15) != 0) return false;
        if (BitConverter.ToUInt64(b, p) == ulong.MaxValue && BitConverter.ToUInt64(b, p + 8) == ulong.MaxValue) return true;
        int n = b[p + 3];
        if (n < 1 || n > 5) return false;
        // rest: 0xFF bytes (at least 2), optionally followed by zero bytes (tracks)
        int k = 4 + 2 * n, ff = 0;
        while (k < 16 && b[p + k] == 0xFF) { k++; ff++; }
        while (k < 16 && b[p + k] == 0) k++;
        return k == 16 && ff >= 2;
    }

    /// Decode commands from p until end or an unknown command.
    public static List<Cmd> Walk(byte[] b, int p, int end, out int stop)
    {
        var r = new List<Cmd>();
        while (p + 4 <= end)
        {
            if (IsMatHeader(b, p))
            {
                if (BitConverter.ToUInt16(b, p) != 0xFFFF) r.Add(new Cmd(p, 0xFE, 0, 0, p, 16));
                p += 16; continue;
            }
            uint w = BitConverter.ToUInt32(b, p);
            byte op = (byte)(w >> 24), num = (byte)(w >> 16); ushort imm = (ushort)w;
            int len;
            if (op >= 0x60) len = UnpackBytes(op, num);
            else switch (op & 0x7F)
                {
                    case 0x00: case 0x01: case 0x02: case 0x03: case 0x04: case 0x05: case 0x06: case 0x07:
                    case 0x10: case 0x11: case 0x13: case 0x14: case 0x15: case 0x17: len = 0; break;
                    case 0x20: len = 4; break;
                    case 0x30: case 0x31: len = 16; break;
                    case 0x4A: len = (num == 0 ? 256 : num) * 8; break;
                    case 0x50: case 0x51: len = (imm == 0 ? 65536 : imm) * 16; break;
                    default: stop = p; return r;
                }
            r.Add(new Cmd(p, op, num, imm, p + 4, len));
            p += 4 + len;
        }
        stop = p; return r;
    }

    public static string Name(byte op) => op switch
    {
        0xFE => "MATERIAL", 0x00 => "NOP", 0x01 => "STCYCL", 0x02 => "OFFSET", 0x03 => "BASE", 0x04 => "ITOP", 0x05 => "STMOD",
        0x10 => "FLUSHE", 0x11 => "FLUSH", 0x13 => "FLUSHA", 0x14 => "MSCAL", 0x17 => "MSCNT", 0x20 => "STMASK",
        0x30 => "STROW", 0x31 => "STCOL", 0x50 => "DIRECT", 0x51 => "DIRECTHL",
        >= 0x60 => "UNPACK " + new[] { "S", "V2", "V3", "V4" }[(op >> 2) & 3] + "-" + new[] { "32", "16", "8", "5" }[op & 3] + ((op & 0x10) != 0 ? "m" : ""),
        _ => $"op{op:X2}"
    };

    public static string Dump(byte[] b, int p, int maxCmds)
    {
        var sb = new StringBuilder();
        var cmds = Walk(b, p, b.Length, out int stop);
        foreach (var c in cmds.Take(maxCmds))
        {
            sb.Append($"{c.Pos:X6} {Name(c.Op),-14} num {c.Num,3} imm {c.Imm:X4}");
            if (c.Op == 0xFE) sb.Append("  " + Convert.ToHexString(b, c.Pos, 8));
            else if (c.Op >= 0x60)
            {
                int vl = c.Op & 3, vn = ((c.Op >> 2) & 3) + 1;
                sb.Append("  ");
                for (int k = 0; k < Math.Min(3, (int)c.Num); k++)
                {
                    sb.Append("(");
                    for (int j = 0; j < vn; j++)
                    {
                        int o = c.DataPos + (k * vn + j) * (4 >> vl);
                        sb.Append(vl == 0 ? $"{BitConverter.ToSingle(b, o):G4}" : vl == 1 ? $"{BitConverter.ToUInt16(b, o):X4}" : $"{b[o]:X2}");
                        if (j < vn - 1) sb.Append(',');
                    }
                    sb.Append(") ");
                }
            }
            sb.AppendLine();
        }
        sb.AppendLine($"stop at {stop:X6} after {cmds.Count} cmds");
        return sb.ToString();
    }
}
