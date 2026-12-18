namespace Xbox360;

/// <summary>
/// LZX as the Xbox 360 "XMem" codec writes it, in plain C#: no native library needed. The stream is a row of frames
/// { u16 BE packed size } for 32,768 bytes, or { 0xFF, u16 BE unpacked size, u16 BE packed size } for a shorter one; inside, the
/// usual LZX of cabinet files (16-bit little-endian words read from the top bit, window and code lengths kept from frame to frame).
/// </summary>
internal sealed class XMemLzx
{
    const int FrameSize = 0x8000, MinMatch = 2, LengthSymbols = 249;

    /// <summary>Decodes a framed stream; InvalidDataException on anything that does not fit, never reads or writes outside.</summary>
    /// <param name="window">History size in bytes (a power of two, 32 KB to 2 MB): decides how many offset codes exist.</param>
    public static byte[] Decompress(byte[] source, int size, int window = 1 << 17)
    {
        if (size < 0) throw new InvalidDataException("LZX: negative size");
        var d = new XMemLzx(source, new byte[size], window);
        int p = 0;
        while (d.outPos < size)
        {
            if (p + 2 > source.Length) throw new InvalidDataException("LZX: the frames end early");
            int unpacked = FrameSize, packed;
            if (source[p] == 0xFF)
            {
                if (p + 5 > source.Length) throw new InvalidDataException("LZX: cut frame header");
                unpacked = source[p + 1] << 8 | source[p + 2]; packed = source[p + 3] << 8 | source[p + 4]; p += 5;
            }
            else { packed = source[p] << 8 | source[p + 1]; p += 2; }
            if (packed == 0 || unpacked == 0 || unpacked > FrameSize || p + packed > source.Length) throw new InvalidDataException("LZX: bad frame header");
            d.Frame(p, p + packed, Math.Min(unpacked, size - d.outPos));
            p += packed;
        }
        d.UndoCallTranslation();
        return d.output;
    }

    readonly byte[] input, output;
    readonly int window, mainSymbols;
    int outPos, inPos, inEnd, over;
    ulong bits; int bitCount;                 // next bit = top bit
    readonly byte[] mainLen, lengthLen = new byte[LengthSymbols];
    readonly Huffman main, length = new(LengthSymbols), aligned = new(8), pre = new(20);
    int blockType, blockLeft;
    int r0 = 1, r1 = 1, r2 = 1;
    bool started; int callFileSize;

    static readonly int[] Extra = new int[51], Base = new int[51];
    static XMemLzx()
    {
        for (int i = 0, b = 0; i < 51; i++) { Extra[i] = i < 4 ? 0 : Math.Min(17, i / 2 - 1); Base[i] = b; b += 1 << Extra[i]; }
    }

    XMemLzx(byte[] input, byte[] output, int window)
    {
        this.input = input; this.output = output; this.window = window;
        int slots = Array.FindIndex(Base, b => b >= window);
        if (slots < 0) slots = 50;
        mainSymbols = 256 + slots * 8;
        mainLen = new byte[mainSymbols]; main = new Huffman(mainSymbols);
    }

    // ---------------------------------------------------------------- bits

    void Fill()
    {
        while (bitCount <= 48)
        {
            uint w = 0;
            if (inPos + 1 < inEnd) w = (uint)(input[inPos] | input[inPos + 1] << 8);
            else if (inPos < inEnd) w = input[inPos];
            else if (++over > 8) throw new InvalidDataException("LZX: read past the frame");
            inPos += 2;
            bits |= (ulong)w << (48 - bitCount); bitCount += 16;
        }
    }

    int Bits(int n)
    {
        if (n == 0) return 0;
        if (bitCount < n) Fill();
        int v = (int)(bits >> (64 - n)); bits <<= n; bitCount -= n;
        return v;
    }

    int Symbol(Huffman h)
    {
        if (bitCount < 16) Fill();
        int s = h.Decode((uint)(bits >> 48), out int n);
        bits <<= n; bitCount -= n;
        return s;
    }

    /// <summary>Back to bytes: drops 1 to 16 bits up to the next word and gives back the words read ahead.</summary>
    void ToBytes()
    {
        if (bitCount == 0) Fill();
        int drop = (bitCount - 1) % 16 + 1;
        inPos -= (bitCount - drop) / 16 * 2; bits = 0; bitCount = 0;
    }

    // ---------------------------------------------------------------- frames and blocks

    void Frame(int from, int to, int size)
    {
        inPos = from; inEnd = to; over = 0; bits = 0; bitCount = 0;
        int end = outPos + size;
        if (!started)
        {
            started = true;
            if (Bits(1) != 0) { callFileSize = Bits(16) << 16; callFileSize |= Bits(16); }
        }
        while (outPos < end)
        {
            if (blockLeft == 0) Header();
            int stop = Math.Min(end, outPos + blockLeft), start = outPos;
            if (blockType == 3)
            {
                int n = stop - outPos;
                if (inPos + n > inEnd) throw new InvalidDataException("LZX: stored block past the frame");
                Buffer.BlockCopy(input, inPos, output, outPos, n); inPos += n; outPos = stop;
            }
            else Codes(stop, end);
            blockLeft -= outPos - start;
            if (blockLeft < 0) throw new InvalidDataException("LZX: match past the block");
        }
    }

    void Header()
    {
        blockType = Bits(3); blockLeft = Bits(8) << 16; blockLeft |= Bits(16);
        if (blockLeft == 0 || blockType is < 1 or > 3) throw new InvalidDataException("LZX: bad block");
        if (blockType == 3)
        {
            ToBytes();
            if (inPos + 12 > inEnd) throw new InvalidDataException("LZX: cut stored block");
            r0 = BitConverter.ToInt32(input, inPos); r1 = BitConverter.ToInt32(input, inPos + 4); r2 = BitConverter.ToInt32(input, inPos + 8); inPos += 12;
            return;   // unlike cabinet files, no pad byte follows a stored block of odd size
        }
        if (blockType == 2)
        {
            Span<byte> a = stackalloc byte[8];
            for (int i = 0; i < 8; i++) a[i] = (byte)Bits(3);
            aligned.Build(a);
        }
        Lengths(mainLen, 0, 256); Lengths(mainLen, 256, mainSymbols); main.Build(mainLen);
        Lengths(lengthLen, 0, LengthSymbols); length.Build(lengthLen);
    }

    void Lengths(byte[] len, int from, int to)
    {
        Span<byte> p = stackalloc byte[20];
        for (int i = 0; i < 20; i++) p[i] = (byte)Bits(4);
        pre.Build(p);
        for (int i = from; i < to;)
        {
            int s = Symbol(pre), run = 1; byte v;
            if (s == 17) { run = Bits(4) + 4; v = 0; }
            else if (s == 18) { run = Bits(5) + 20; v = 0; }
            else
            {
                if (s == 19) { run = Bits(1) + 4; s = Symbol(pre); if (s > 16) throw new InvalidDataException("LZX: bad code lengths"); }
                v = (byte)((len[i] - s + 17) % 17);
            }
            while (run-- > 0 && i < to) len[i++] = v;
        }
    }

    void Codes(int stop, int frameEnd)
    {
        var o = output;
        while (outPos < stop)
        {
            int s = Symbol(main);
            if (s < 256) { o[outPos++] = (byte)s; continue; }
            s -= 256;
            int n = s & 7, slot = s >> 3, offset;
            if (n == 7) n += Symbol(length);
            n += MinMatch;
            if (slot == 0) offset = r0;
            else if (slot == 1) { offset = r1; r1 = r0; r0 = offset; }
            else if (slot == 2) { offset = r2; r2 = r0; r0 = offset; }
            else
            {
                int extra = Extra[slot];
                offset = Base[slot] - 2;
                if (blockType == 2 && extra >= 3) { offset += Bits(extra - 3) << 3; offset += Symbol(aligned); }
                else offset += Bits(extra);
                r2 = r1; r1 = r0; r0 = offset;
            }
            if (offset <= 0 || offset > outPos || offset > window || outPos + n > frameEnd) throw new InvalidDataException("LZX: bad match");
            int from = outPos - offset;
            if (offset >= n) Buffer.BlockCopy(o, from, o, outPos, n); else for (int i = 0; i < n; i++) o[outPos + i] = o[from + i];
            outPos += n;
        }
    }

    /// <summary>x86 call operands made absolute by the packer (only when the stream says so).</summary>
    void UndoCallTranslation()
    {
        if (callFileSize == 0) return;
        for (int frame = 0; frame < output.Length && frame < 0x40000000; frame += FrameSize)
            for (int i = frame, last = Math.Min(frame + FrameSize, output.Length) - 10; i < last; i++)
            {
                if (output[i] != 0xE8) continue;
                int abs = BitConverter.ToInt32(output, i + 1);
                if (abs >= -i && abs < callFileSize) BitConverter.TryWriteBytes(output.AsSpan(i + 1), abs >= 0 ? abs - i : abs + callFileSize);
                i += 4;
            }
    }

    /// <summary>Canonical prefix code, at most 16 bits: a table for the short codes, a search by length for the others.</summary>
    sealed class Huffman(int symbols)
    {
        const int Fast = 10;
        readonly ushort[] fast = new ushort[1 << Fast], sorted = new ushort[symbols];   // fast = symbol << 4 | length, 0 = longer code
        readonly int[] first = new int[18], index = new int[18], count = new int[18];

        public void Build(ReadOnlySpan<byte> lengths)
        {
            Array.Clear(count); Array.Clear(fast);
            foreach (byte l in lengths) count[l]++;
            count[0] = 0;
            int code = 0, at = 0;
            for (int l = 1; l <= 16; l++)
            {
                code <<= 1; first[l] = code; index[l] = at; code += count[l]; at += count[l];
                if (code > 1 << l) throw new InvalidDataException("LZX: code lengths do not fit");
            }
            Span<int> next = stackalloc int[17];
            for (int l = 1; l <= 16; l++) next[l] = 0;
            for (int s = 0; s < lengths.Length; s++)
            {
                int l = lengths[s];
                if (l == 0) continue;
                int k = next[l]++; sorted[index[l] + k] = (ushort)s;
                if (l <= Fast) fast.AsSpan(first[l] + k << Fast - l, 1 << Fast - l).Fill((ushort)(s << 4 | l));
            }
        }

        public int Decode(uint top16, out int bits)
        {
            int f = fast[top16 >> 16 - Fast];
            if (f != 0) { bits = f & 15; return f >> 4; }
            for (bits = 1; bits <= 16; bits++)
            {
                int k = (int)(top16 >> 16 - bits) - first[bits];
                if (k >= 0 && k < count[bits]) return sorted[index[bits] + k];
            }
            throw new InvalidDataException("LZX: unknown code");
        }
    }
}
