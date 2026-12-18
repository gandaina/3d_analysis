// Minimal R5900 (PS2 EE) disassembler: MIPS I-III + COP1 single + common EE ops. Enough to read game logic.
using System.Text;

static class Mips
{
    static readonly string[] R = {
        "zero","at","v0","v1","a0","a1","a2","a3","t0","t1","t2","t3","t4","t5","t6","t7",
        "s0","s1","s2","s3","s4","s5","s6","s7","t8","t9","k0","k1","gp","sp","fp","ra" };

    public static string Dis(uint w, uint pc, Func<uint, string?>? name = null)
    {
        uint op = w >> 26, rs = (w >> 21) & 31, rt = (w >> 16) & 31, rd = (w >> 11) & 31, sa = (w >> 6) & 31, fn = w & 63;
        short imm = (short)(w & 0xFFFF); ushort uimm = (ushort)(w & 0xFFFF);
        uint br = (uint)(pc + 4 + (imm << 2));
        string L(uint a) { var n = name?.Invoke(a); return n != null ? $"0x{a:X8} <{n}>" : $"0x{a:X8}"; }
        string M(string m) => $"{m,-8}";
        if (w == 0) return "nop";
        switch (op)
        {
            case 0:
                switch (fn)
                {
                    case 0: return $"{M("sll")}{R[rd]}, {R[rt]}, {sa}";
                    case 2: return $"{M("srl")}{R[rd]}, {R[rt]}, {sa}";
                    case 3: return $"{M("sra")}{R[rd]}, {R[rt]}, {sa}";
                    case 4: return $"{M("sllv")}{R[rd]}, {R[rt]}, {R[rs]}";
                    case 6: return $"{M("srlv")}{R[rd]}, {R[rt]}, {R[rs]}";
                    case 7: return $"{M("srav")}{R[rd]}, {R[rt]}, {R[rs]}";
                    case 8: return $"{M("jr")}{R[rs]}";
                    case 9: return $"{M("jalr")}{R[rd]}, {R[rs]}";
                    case 10: return $"{M("movz")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 11: return $"{M("movn")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 12: return "syscall";
                    case 13: return "break";
                    case 15: return "sync";
                    case 16: return $"{M("mfhi")}{R[rd]}";
                    case 18: return $"{M("mflo")}{R[rd]}";
                    case 20: return $"{M("dsllv")}{R[rd]}, {R[rt]}, {R[rs]}";
                    case 24: return $"{M("mult")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 25: return $"{M("multu")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 26: return $"{M("div")}{R[rs]}, {R[rt]}";
                    case 27: return $"{M("divu")}{R[rs]}, {R[rt]}";
                    case 32: return $"{M("add")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 33: return rt == 0 ? $"{M("move")}{R[rd]}, {R[rs]}" : $"{M("addu")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 34: return $"{M("sub")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 35: return $"{M("subu")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 36: return $"{M("and")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 37: return rt == 0 ? $"{M("move")}{R[rd]}, {R[rs]}" : $"{M("or")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 38: return $"{M("xor")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 39: return $"{M("nor")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 42: return $"{M("slt")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 43: return $"{M("sltu")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 45: return rt == 0 ? $"{M("move")}{R[rd]}, {R[rs]}" : $"{M("daddu")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 47: return $"{M("dsubu")}{R[rd]}, {R[rs]}, {R[rt]}";
                    case 56: return $"{M("dsll")}{R[rd]}, {R[rt]}, {sa}";
                    case 58: return $"{M("dsrl")}{R[rd]}, {R[rt]}, {sa}";
                    case 59: return $"{M("dsra")}{R[rd]}, {R[rt]}, {sa}";
                    case 60: return $"{M("dsll32")}{R[rd]}, {R[rt]}, {sa}";
                    case 62: return $"{M("dsrl32")}{R[rd]}, {R[rt]}, {sa}";
                    case 63: return $"{M("dsra32")}{R[rd]}, {R[rt]}, {sa}";
                }
                break;
            case 1:
                string[] ri = { "bltz", "bgez", "bltzl", "bgezl" };
                if (rt < 4) return $"{M(ri[rt])}{R[rs]}, {L(br)}";
                if (rt == 16) return $"{M("bltzal")}{R[rs]}, {L(br)}";
                if (rt == 17) return $"{M("bgezal")}{R[rs]}, {L(br)}";
                break;
            case 2: return $"{M("j")}{L((pc & 0xF0000000) | ((w & 0x3FFFFFF) << 2))}";
            case 3: return $"{M("jal")}{L((pc & 0xF0000000) | ((w & 0x3FFFFFF) << 2))}";
            case 4: return rt == 0 && rs == 0 ? $"{M("b")}{L(br)}" : rt == 0 ? $"{M("beqz")}{R[rs]}, {L(br)}" : $"{M("beq")}{R[rs]}, {R[rt]}, {L(br)}";
            case 5: return rt == 0 ? $"{M("bnez")}{R[rs]}, {L(br)}" : $"{M("bne")}{R[rs]}, {R[rt]}, {L(br)}";
            case 6: return $"{M("blez")}{R[rs]}, {L(br)}";
            case 7: return $"{M("bgtz")}{R[rs]}, {L(br)}";
            case 8: return $"{M("addi")}{R[rt]}, {R[rs]}, {imm}";
            case 9: return rs == 0 ? $"{M("li")}{R[rt]}, {imm}" : $"{M("addiu")}{R[rt]}, {R[rs]}, {imm}";
            case 10: return $"{M("slti")}{R[rt]}, {R[rs]}, {imm}";
            case 11: return $"{M("sltiu")}{R[rt]}, {R[rs]}, {imm}";
            case 12: return $"{M("andi")}{R[rt]}, {R[rs]}, 0x{uimm:X}";
            case 13: return rs == 0 ? $"{M("li")}{R[rt]}, 0x{uimm:X}" : $"{M("ori")}{R[rt]}, {R[rs]}, 0x{uimm:X}";
            case 14: return $"{M("xori")}{R[rt]}, {R[rs]}, 0x{uimm:X}";
            case 15: return $"{M("lui")}{R[rt]}, 0x{uimm:X}";
            case 16: // COP0
                return $"cop0    0x{w:X8}";
            case 17: return Cop1(w, pc, L);
            case 18: return $"cop2    0x{w:X8}";
            case 20: return $"{M("beql")}{R[rs]}, {R[rt]}, {L(br)}";
            case 21: return $"{M("bnel")}{R[rs]}, {R[rt]}, {L(br)}";
            case 22: return $"{M("blezl")}{R[rs]}, {L(br)}";
            case 23: return $"{M("bgtzl")}{R[rs]}, {L(br)}";
            case 24: return $"{M("daddi")}{R[rt]}, {R[rs]}, {imm}";
            case 25: return $"{M("daddiu")}{R[rt]}, {R[rs]}, {imm}";
            case 26: return $"{M("ldl")}{R[rt]}, {imm}({R[rs]})";
            case 27: return $"{M("ldr")}{R[rt]}, {imm}({R[rs]})";
            case 28: return $"mmi     0x{w:X8}";
            case 30: return $"{M("lq")}{R[rt]}, {imm}({R[rs]})";
            case 31: return $"{M("sq")}{R[rt]}, {imm}({R[rs]})";
            case 32: return $"{M("lb")}{R[rt]}, {imm}({R[rs]})";
            case 33: return $"{M("lh")}{R[rt]}, {imm}({R[rs]})";
            case 34: return $"{M("lwl")}{R[rt]}, {imm}({R[rs]})";
            case 35: return $"{M("lw")}{R[rt]}, {imm}({R[rs]})";
            case 36: return $"{M("lbu")}{R[rt]}, {imm}({R[rs]})";
            case 37: return $"{M("lhu")}{R[rt]}, {imm}({R[rs]})";
            case 38: return $"{M("lwr")}{R[rt]}, {imm}({R[rs]})";
            case 39: return $"{M("lwu")}{R[rt]}, {imm}({R[rs]})";
            case 40: return $"{M("sb")}{R[rt]}, {imm}({R[rs]})";
            case 41: return $"{M("sh")}{R[rt]}, {imm}({R[rs]})";
            case 42: return $"{M("swl")}{R[rt]}, {imm}({R[rs]})";
            case 43: return $"{M("sw")}{R[rt]}, {imm}({R[rs]})";
            case 44: return $"{M("sdl")}{R[rt]}, {imm}({R[rs]})";
            case 45: return $"{M("sdr")}{R[rt]}, {imm}({R[rs]})";
            case 46: return $"{M("swr")}{R[rt]}, {imm}({R[rs]})";
            case 47: return "cache";
            case 49: return $"{M("lwc1")}$f{rt}, {imm}({R[rs]})";
            case 51: return "pref";
            case 54: return $"{M("lqc2")}vf{rt}, {imm}({R[rs]})";
            case 55: return $"{M("ld")}{R[rt]}, {imm}({R[rs]})";
            case 57: return $"{M("swc1")}$f{rt}, {imm}({R[rs]})";
            case 62: return $"{M("sqc2")}vf{rt}, {imm}({R[rs]})";
            case 63: return $"{M("sd")}{R[rt]}, {imm}({R[rs]})";
        }
        return $".word   0x{w:X8}";
    }

    static string Cop1(uint w, uint pc, Func<uint, string> L)
    {
        uint fmt = (w >> 21) & 31, ft = (w >> 16) & 31, fs = (w >> 11) & 31, fd = (w >> 6) & 31, fn = w & 63;
        string[] R2 = R;
        short imm = (short)(w & 0xFFFF);
        uint br = (uint)(pc + 4 + (imm << 2));
        switch (fmt)
        {
            case 0: return $"mfc1    {R2[ft]}, $f{fs}";
            case 2: return $"cfc1    {R2[ft]}, $fcr{fs}";
            case 4: return $"mtc1    {R2[ft]}, $f{fs}";
            case 6: return $"ctc1    {R2[ft]}, $fcr{fs}";
            case 8:
                string[] b = { "bc1f", "bc1t", "bc1fl", "bc1tl" };
                return $"{b[ft & 3],-8}{L(br)}";
            case 16:
                switch (fn)
                {
                    case 0: return $"add.s   $f{fd}, $f{fs}, $f{ft}";
                    case 1: return $"sub.s   $f{fd}, $f{fs}, $f{ft}";
                    case 2: return $"mul.s   $f{fd}, $f{fs}, $f{ft}";
                    case 3: return $"div.s   $f{fd}, $f{fs}, $f{ft}";
                    case 4: return $"sqrt.s  $f{fd}, $f{ft}";
                    case 5: return $"abs.s   $f{fd}, $f{fs}";
                    case 6: return $"mov.s   $f{fd}, $f{fs}";
                    case 7: return $"neg.s   $f{fd}, $f{fs}";
                    case 22: return $"rsqrt.s $f{fd}, $f{fs}, $f{ft}";
                    case 24: return $"adda.s  $f{fs}, $f{ft}";
                    case 25: return $"suba.s  $f{fs}, $f{ft}";
                    case 26: return $"mula.s  $f{fs}, $f{ft}";
                    case 28: return $"madd.s  $f{fd}, $f{fs}, $f{ft}";
                    case 29: return $"msub.s  $f{fd}, $f{fs}, $f{ft}";
                    case 30: return $"madda.s $f{fs}, $f{ft}";
                    case 31: return $"msuba.s $f{fs}, $f{ft}";
                    case 36: return $"cvt.w.s $f{fd}, $f{fs}";
                    case 40: return $"max.s   $f{fd}, $f{fs}, $f{ft}";
                    case 41: return $"min.s   $f{fd}, $f{fs}, $f{ft}";
                    case 48: return $"c.f.s   $f{fs}, $f{ft}";
                    case 50: return $"c.eq.s  $f{fs}, $f{ft}";
                    case 52: return $"c.lt.s  $f{fs}, $f{ft}";
                    case 54: return $"c.le.s  $f{fs}, $f{ft}";
                }
                break;
            case 20: if (fn == 32) return $"cvt.s.w $f{fd}, $f{fs}"; break;
        }
        return $"cop1    0x{w:X8}";
    }
}
