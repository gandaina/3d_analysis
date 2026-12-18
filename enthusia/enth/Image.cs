// ELF memory image + names from .gnu.linkonce section names + code analysis (xrefs, annotated disassembly).
using System.Text;

class Image
{
    public byte[] File;
    public List<Elf.Sec> Secs;
    public SortedDictionary<uint, string> Names = new();
    public uint TextLo, TextHi; // all executable ranges merged (.text + linkonce.t)

    public Image(string path)
    {
        File = System.IO.File.ReadAllBytes(path);
        Secs = Elf.Sections(File);
        foreach (var s in Secs)
        {
            if (s.Addr == 0) continue;
            if (s.Name.StartsWith(".gnu.linkonce.")) Names[s.Addr] = s.Name.Substring(16);
        }
        // .eh_frame FDEs = exact function ranges (absptr pc_begin, pc_range)
        var eh = Secs.FirstOrDefault(s => s.Name == ".eh_frame");
        if (eh != null)
            for (uint o = eh.Off; o + 16 <= eh.Off + eh.Size;)
            {
                uint len = BitConverter.ToUInt32(File, (int)o);
                if (len == 0) break;
                uint cie = BitConverter.ToUInt32(File, (int)o + 4);
                if (cie != 0)
                {
                    uint b = BitConverter.ToUInt32(File, (int)o + 8), r = BitConverter.ToUInt32(File, (int)o + 12);
                    if (b >= 0x100000 && r > 0 && r < 0x100000) Funcs[b] = r;
                }
                o += 4 + len;
            }
        TextLo = 0x00100000; TextHi = Secs.Where(s => s.Name.StartsWith(".gnu.linkonce.t.") || s.Name == ".text" || s.Name == ".vutext").Max(s => s.Addr + s.Size);
        // extra names file (our own labels): out/names.txt "ADDR name"
        string extra = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "out", "names.txt");
        if (System.IO.File.Exists(extra))
            foreach (var line in System.IO.File.ReadAllLines(extra))
            {
                var p = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 2 && uint.TryParse(p[0], System.Globalization.NumberStyles.HexNumber, null, out uint a)) Names[a] = p[1];
            }
    }

    public int Off(uint va)
    {
        foreach (var s in Secs)
            if (s.Type == 1 && s.Addr != 0 && va >= s.Addr && va < s.Addr + s.Size) return (int)(s.Off + (va - s.Addr));
        return -1;
    }
    public bool IsBss(uint va) => Secs.Any(s => s.Type == 8 && va >= s.Addr && va < s.Addr + s.Size);
    public uint U32(uint va) { int o = Off(va); return o < 0 ? 0 : BitConverter.ToUInt32(File, o); }
    public string SecName(uint va) => Secs.FirstOrDefault(s => s.Addr != 0 && va >= s.Addr && va < s.Addr + s.Size)?.Name ?? "?";

    public string? Str(uint va)
    {
        int o = Off(va); if (o < 0) return null;
        int e = o; while (e < File.Length && e - o < 120 && File[e] != 0) e++;
        if (e - o < 2 || e >= File.Length || File[e] != 0) return null;
        for (int i = o; i < e; i++) if (File[i] < 32 && File[i] != 10) return null;
        return Encoding.Latin1.GetString(File, o, e - o);
    }

    public string? NameAt(uint a) => Names.TryGetValue(a, out var n) ? n : null;

    /// Enclosing named function, or a "sub_" label found by scanning back for a prologue.
    public SortedDictionary<uint, uint> Funcs = new(); // start -> size (from .eh_frame)
    uint[]? _fk;
    public (uint start, uint size)? FdeOf(uint pc)
    {
        _fk ??= Funcs.Keys.ToArray();
        int i = Array.BinarySearch(_fk, pc); if (i < 0) i = ~i - 1;
        if (i < 0) return null;
        uint s = _fk[i]; return pc < s + Funcs[s] ? (s, Funcs[s]) : null;
    }

    public uint FuncStart(uint pc)
    {
        var f = FdeOf(pc); if (f != null) return f.Value.start;
        for (uint a = pc; a >= TextLo && pc - a < 0x8000; a -= 4)
        {
            if (Names.ContainsKey(a) && a != pc) return a;
            uint w = U32(a);
            if ((w & 0xFFFF0000) == 0x27BD0000 && (short)(w & 0xFFFF) < 0) return a; // addiu sp,sp,-N
        }
        return pc;
    }

    public string Describe(uint va)
    {
        var s = Str(va);
        if (s != null) return $"\"{s}\"";
        int o = Off(va);
        if (o >= 0)
        {
            uint v = BitConverter.ToUInt32(File, o);
            float f = BitConverter.ToSingle(File, o);
            string fs = float.IsFinite(f) && Math.Abs(f) > 1e-6 && Math.Abs(f) < 1e8 ? $" f={f}" : "";
            var n = NameAt(va);
            return $"[{SecName(va)}{(n != null ? " " + n : "")}] =0x{v:X8}{fs}";
        }
        if (IsBss(va)) return "[bss]";
        return "";
    }

    /// Annotated disassembly: tracks lui/addiu constants per register, and $gp-relative.
    public string DisRange(uint start, uint end)
    {
        var sb = new StringBuilder();
        var hi = new uint?[32];
        for (uint pc = start; pc < end; pc += 4)
        {
            if (Names.TryGetValue(pc, out var n)) sb.AppendLine($"\n{n}:");
            uint w = U32(pc);
            string txt = Mips.Dis(w, pc, NameAt);
            string note = "";
            uint op = w >> 26, rs = (w >> 21) & 31, rt = (w >> 16) & 31;
            short imm = (short)(w & 0xFFFF);
            if (op == 15) hi[rt] = (uint)(w << 16);
            else if ((op == 9 || op == 13) && hi[rs] != null)
            {
                uint v = op == 9 ? (uint)(hi[rs]!.Value + imm) : (hi[rs]!.Value | (w & 0xFFFF));
                note = $"0x{v:X8} {Describe(v)}";
                hi[rt] = null;
            }
            else if (op >= 32 && op <= 63 && hi[rs] != null)
            {
                uint v = (uint)(hi[rs]!.Value + imm);
                note = $"0x{v:X8} {Describe(v)}";
                if (op < 40 && op != 49) hi[rt] = null;
            }
            else if (op == 0 && (w & 63) is 33 or 37 or 45) { uint rd = (w >> 11) & 31; hi[rd] = ((w >> 16) & 31) == 0 ? hi[rs] : null; }
            else if (op != 0 || (w & 63) != 0) { /* other writes */ if (op is >= 8 and <= 14) hi[rt] = null; }
            if (op is 2 or 3 || (op == 0 && (w & 63) is 8 or 9)) { /* calls clobber */ }
            sb.AppendLine($"{pc:X8}: {w:X8}  {txt,-48}{(note != "" ? " ; " + note : "")}");
            if (op == 3 || (op == 0 && (w & 63) == 9)) Array.Clear(hi); // after delay slot it'd be safer, ok
        }
        return sb.ToString();
    }

    /// All code places that build `target` (lui+addiu/ori/load/store) or jal to it, plus data words equal to it.
    public List<string> Xrefs(uint target, uint mask = 0xFFFFFFFF)
    {
        var res = new List<string>();
        var hi = new uint?[32];
        foreach (var s in Secs.Where(s => s.Type == 1 && s.Addr != 0 && (s.Name == ".text" || s.Name.StartsWith(".gnu.linkonce.t."))))
        {
            Array.Clear(hi);
            for (uint pc = s.Addr; pc < s.Addr + s.Size; pc += 4)
            {
                uint w = U32(pc), op = w >> 26, rs = (w >> 21) & 31, rt = (w >> 16) & 31;
                short imm = (short)(w & 0xFFFF);
                if (op == 3 && ((pc & 0xF0000000) | ((w & 0x3FFFFFF) << 2)) == target) res.Add($"call {pc:X8} in {FnLabel(pc)}");
                if (op == 15) { hi[rt] = w << 16; continue; }
                if (hi[rs] != null && (op == 9 || op == 13 || (op >= 32 && op <= 63)))
                {
                    uint v = op == 13 ? (hi[rs]!.Value | (w & 0xFFFF)) : (uint)(hi[rs]!.Value + imm);
                    if ((v & mask) == (target & mask)) res.Add($"code {pc:X8} in {FnLabel(pc)}  {Mips.Dis(w, pc)}");
                }
                if (op == 2 || op == 3 || (op == 0 && (w & 63) is 8 or 9)) Array.Clear(hi);
            }
        }
        foreach (var s in Secs.Where(s => s.Type == 1 && s.Addr != 0 && !s.Name.StartsWith(".gnu.linkonce.t.") && s.Name != ".text"))
            for (uint a = s.Addr; a + 4 <= s.Addr + s.Size; a += 4)
                if ((U32(a) & mask) == (target & mask)) res.Add($"data {a:X8} [{s.Name}]");
        return res;
    }

    public string FnLabel(uint pc)
    {
        uint f = FuncStart(pc);
        var n = NameAt(f);
        return n != null ? $"{n}+0x{pc - f:X}" : $"sub_{f:X8}+0x{pc - f:X}";
    }
}
