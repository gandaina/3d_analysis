using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace BlurViewer;

/// <summary>Reads the Xenos header and tiled data blocks used by BLUR's Xbox 360 textures.</summary>
internal static class BlurTextureDecoder
{
    private static readonly byte[] XdsMagic = [0, 0, 0, 3, 0, 0, 0, 1];

    public static IReadOnlyList<string> ExportTextureFile(string path, string destination)
    {
        byte[] file = File.ReadAllBytes(path);
        int payload = TaggedContainer.FindPayloadOffset(path, "Data");
        string name = Path.GetFileNameWithoutExtension(path);
        return [ExportAt(file, payload, name, destination)];
    }

    /// <summary>Texture header offsets not to decode (they crashed the native LZX decoder in a child process).</summary>
    internal static HashSet<int> Skip { get; } = [];
    /// <summary>When set, the offset being decoded is written here first, so a crash names its texture.</summary>
    internal static string? ProgressFile { get; set; }

    /// <summary>
    /// ExportModelTextures in a child process (--model-textures-safe). xcompress64.dll can crash with an access
    /// violation on a chunk that looks valid; .NET cannot catch that, so a crash only costs that one texture:
    /// its offset goes to _skip.txt and the child runs again.
    /// </summary>
    public static IReadOnlyList<string> ExportModelTexturesSafe(string path, string destination)
    {
        Directory.CreateDirectory(destination);
        string skip = Path.Combine(destination, "_skip.txt"), progress = Path.Combine(destination, "_current.txt"), done = Path.Combine(destination, "_list.txt");
        for (int attempt = 0; attempt < 16; attempt++)
        {
            File.Delete(progress); File.Delete(done);
            var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, ["--model-textures-safe", path, destination])
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            using var p = System.Diagnostics.Process.Start(psi)!;
            p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEnd(); p.WaitForExit();
            if (p.ExitCode == 0 && File.Exists(done)) return File.ReadAllLines(done).Where(File.Exists).ToList();
            if (!File.Exists(progress)) break;
            File.AppendAllLines(skip, [File.ReadAllText(progress).Trim()]);
        }
        throw new InvalidDataException("Decodifica texture non riuscita (processo figlio).");
    }

    /// <summary>Child side of ExportModelTexturesSafe.</summary>
    internal static int RunSafeChild(string path, string destination)
    {
        string skip = Path.Combine(destination, "_skip.txt");
        if (File.Exists(skip)) foreach (string l in File.ReadAllLines(skip)) if (int.TryParse(l, out int o)) Skip.Add(o);
        ProgressFile = Path.Combine(destination, "_current.txt");
        var files = ExportModelTextures(path, destination);
        File.WriteAllLines(Path.Combine(destination, "_list.txt"), files);
        return 0;
    }

    public static IReadOnlyList<string> ExportModelTextures(string path, string destination)
    {
        byte[] file = File.ReadAllBytes(path);
        Directory.CreateDirectory(destination);
        var results = new List<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var series = new List<(string Series, string Path)>();
        int search = 0;
        int index = 0;
        string? textureSeries = null;
        int seriesLevel = 0;
        while (search < file.Length)
        {
            int relative = file.AsSpan(search).IndexOf(XdsMagic);
            if (relative < 0) break;
            int headerOffset = search + relative;
            search = headerOffset + XdsMagic.Length;
            if (headerOffset < 4 || headerOffset + 64 > file.Length) continue;
            uint textureBytes = ReadBigEndianUInt32(file, headerOffset + 52);
            if (textureBytes == 0 || textureBytes > int.MaxValue || headerOffset + 64L + textureBytes > file.Length) continue;

            string? embeddedName = FindTextureName(file, headerOffset);
            // A texture group without its own name record (e.g. the engine's missing-texture grid that stands in for
            // audir8_nrm) would otherwise pick up a nearby unrelated string such as "Element".
            if (embeddedName is "Element" or "Index") embeddedName = $"unnamed_{headerOffset:X}";
            if (!string.IsNullOrWhiteSpace(embeddedName))
            {
                textureSeries = SafeFileName(embeddedName);
                seriesLevel = 0;
            }
            string name = embeddedName ?? (textureSeries != null
                ? $"{textureSeries}_level_{seriesLevel + 1:D2}"
                : $"texture_{index:D3}");
            string baseName = SafeFileName(name);
            if (string.IsNullOrWhiteSpace(baseName)) baseName = $"texture_{index:D3}";
            string fileName = baseName + ".png";
            int suffix = 1;
            while (!names.Add(fileName)) fileName = $"{baseName}_{suffix++:D2}.png";

            string output = Path.Combine(destination, fileName);
            if (Skip.Contains(headerOffset)) { names.Remove(fileName); continue; }
            if (ProgressFile != null) File.WriteAllText(ProgressFile, headerOffset.ToString());
            try
            {
                byte[] xds = BuildXds(file, headerOffset, checked((int)textureBytes));
                DecodeXdsToPng(xds, output);
            }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException or ArgumentException or OverflowException)
            {
                // XMem-compressed geometry can coincidentally contain the eight-byte
                // XDS signature. Validate candidate headers through the decoder and
                // retain only real embedded textures.
                names.Remove(fileName);
                if (embeddedName != null || textureSeries != null)
                    Console.Error.WriteLine($"Texture 0x{headerOffset:X} ({fileName}) ignorata: {error.Message}");
                continue;
            }
            results.Add(output);
            series.Add((textureSeries ?? baseName, output));
            if (embeddedName == null && textureSeries != null) seriesLevel++;
            index++;
        }
        if (results.Count == 0) throw new InvalidDataException("Nel modello non ho trovato texture Xenos incorporate riconoscibili.");
        // A named texture record is followed by its mip chain, smallest (16x16) to full size. Keep one image per
        // texture under its real name: the largest level. (The old "_level_NN" names were invented by this tool.)
        var final = new List<string>();
        foreach (var group in series.GroupBy(s => s.Series, StringComparer.OrdinalIgnoreCase))
        {
            string best = group.MaxBy(s => { using var img = Image.FromFile(s.Path); return img.Width * img.Height; }).Path;
            string target = Path.Combine(destination, SafeFileName(group.Key) + ".png");
            foreach (var (_, p) in group) if (!p.Equals(best, StringComparison.OrdinalIgnoreCase)) File.Delete(p);
            if (!best.Equals(target, StringComparison.OrdinalIgnoreCase)) File.Move(best, target, true);
            final.Add(target);
        }
        return final;
    }

    private static string ExportAt(byte[] file, int headerOffset, string name, string destination)
    {
        if (headerOffset < 0 || headerOffset + 64 > file.Length || !file.AsSpan(headerOffset, 8).SequenceEqual(XdsMagic))
            throw new InvalidDataException("La sezione Data non contiene un header texture Xenos riconosciuto.");
        uint dataSize = ReadBigEndianUInt32(file, headerOffset + 52);
        if (dataSize == 0 || dataSize > int.MaxValue || headerOffset + 64L + dataSize > file.Length)
            throw new InvalidDataException("Dimensione del pixel buffer texture fuori dai limiti del file.");
        string output = Path.Combine(destination, SafeFileName(name) + ".png");
        DecodeXdsToPng(BuildXds(file, headerOffset, checked((int)dataSize)), output);
        return output;
    }

    private static byte[] BuildXds(byte[] file, int headerOffset, int dataSize)
    {
        var xds = new byte[checked(52 + dataSize)];
        Buffer.BlockCopy(file, headerOffset, xds, 0, 52);
        bool directPixels = headerOffset < 4 ||
            ReadBigEndianUInt32(file, headerOffset - 4) == 52 + 12 + dataSize;
        if (directPixels)
        {
            Buffer.BlockCopy(file, headerOffset + 64, xds, 52, dataSize);
            return xds;
        }

        // Textures referenced by vehicle materials use the same Xenos header, but
        // serialize their pixel allocation as an XMem/LZX frame sequence. The packed
        // length is unaligned at +0x59; a few zero bytes align the first Xbox frame.
        if (headerOffset + 93 > file.Length)
            throw new InvalidDataException("Header texture materiale troncato.");
        uint chunkCountValue = ReadBigEndianUInt32(file, headerOffset + 81);
        uint chunkSizeValue = ReadBigEndianUInt32(file, headerOffset + 85);
        if (chunkCountValue is 0 or > 4096 || chunkSizeValue is 0 or > int.MaxValue)
            throw new InvalidDataException("Tabella chunk della texture materiale non valida.");

        int cursor = headerOffset + 89;
        var compressedChunks = new List<(byte[] Packed, int ExpectedSize)>();
        for (int chunkIndex = 0; chunkIndex < chunkCountValue; chunkIndex++)
        {
            int expectedChunkSize = (int)chunkSizeValue;
            if (chunkIndex > 0)
            {
                if (cursor > file.Length - 4)
                    throw new InvalidDataException("Dimensione chunk texture troncata.");
                uint expectedChunkSizeValue = ReadBigEndianUInt32(file, cursor);
                if (expectedChunkSizeValue is 0 or > int.MaxValue || expectedChunkSizeValue > chunkSizeValue)
                    throw new InvalidDataException($"Dimensione decompressa del chunk texture {chunkIndex} non valida: 0x{expectedChunkSizeValue:X} @0x{cursor:X}.");
                expectedChunkSize = (int)expectedChunkSizeValue;
                cursor += 4;
            }
            if (cursor > file.Length - 4)
                throw new InvalidDataException("Tabella chunk texture troncata.");
            uint packedSizeValue = ReadBigEndianUInt32(file, cursor);
            if (packedSizeValue == 0 || packedSizeValue > int.MaxValue)
                throw new InvalidDataException("Dimensione chunk texture compressa non valida.");
            int packedSize = (int)packedSizeValue;
            int lastStart = Math.Min(cursor + 40, file.Length - packedSize);
            byte[]? packedChunk = null;
            int packedStart = -1;
            for (int start = cursor + 4; start <= lastStart; start++)
            {
                // Alignment zeros precede the frame sequence but are not included in
                // packedSize. Starting inside that padding would shift the next chunk.
                if (file[start] == 0 && file[start + 1] == 0) continue;
                byte[] packed = file.AsSpan(start, packedSize).ToArray();
                if (!CabinetLzx.IsFrameSequence(packed, expectedChunkSize)) continue;
                packedChunk = packed;
                packedStart = start;
                break;
            }
            if (packedChunk == null)
                throw new InvalidDataException($"Chunk LZX {chunkIndex} della texture materiale non riconosciuto.");
            compressedChunks.Add((packedChunk, expectedChunkSize));
            cursor = packedStart + packedSize;
        }
        // A false candidate (XDS magic inside other data) must never reach the native decoder: on garbage it can
        // crash the process. Real textures: chunks fit in the pixel allocation, packed ≤ unpacked + frame headers.
        if (compressedChunks.Sum(c => (long)c.ExpectedSize) > dataSize || compressedChunks.Any(c => c.Packed.Length > c.ExpectedSize + 4096))
            throw new InvalidDataException("Chunk texture incoerenti con l'allocazione Xenos.");
        if (Environment.GetEnvironmentVariable("BLUR_TEX_DIAG") == "1")
            Console.Error.WriteLine($"TEX @0x{headerOffset:X} alloc {dataSize} chunks {compressedChunks.Count} sum {compressedChunks.Sum(c => c.ExpectedSize)} packed {string.Join(",", compressedChunks.Select(c => $"{c.Packed.Length}/{c.ExpectedSize}"))}");
        byte[][] decodedChunks = CabinetLzx.DecompressChunks(compressedChunks);
        int outputOffset = 52;
        foreach (byte[] decoded in decodedChunks)
        {
            if (outputOffset + decoded.Length > xds.Length)
                throw new InvalidDataException("I chunk texture decompressi superano l'allocazione Xenos.");
            Buffer.BlockCopy(decoded, 0, xds, outputOffset, decoded.Length);
            outputOffset += decoded.Length;
        }
        return xds;
    }

    private static void DecodeXdsToPng(byte[] xdsBytes, string outputPath)
    {
        var texture = new XdsTexture(xdsBytes);
        if (texture.Width < 1 || texture.Height < 1 || texture.Width > 8192 || texture.Height > 8192)
            throw new InvalidDataException($"Dimensioni texture non plausibili: {texture.Width}x{texture.Height}.");

        byte[] bgra = texture.DecodeLevel(0);
        using var bitmap = new Bitmap(texture.Width, texture.Height, PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, texture.Width, texture.Height);
        var bitmapData = bitmap.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < texture.Height; y++)
                Marshal.Copy(bgra, y * texture.Width * 4, IntPtr.Add(bitmapData.Scan0, y * bitmapData.Stride), texture.Width * 4);
        }
        finally { bitmap.UnlockBits(bitmapData); }
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        bitmap.Save(outputPath, ImageFormat.Png);
    }

    private static string? FindTextureName(byte[] file, int headerOffset)
    {
        int lowerBound = Math.Max(0, headerOffset - 512);
        for (int offset = headerOffset - 1; offset >= lowerBound; offset--)
        {
            if (offset + 4 > headerOffset) continue;
            uint length = ReadBigEndianUInt32(file, offset);
            if (length is 0 or > 128 || offset + 8 + length > headerOffset) continue;
            int end = offset + 4 + (int)length;
            if (file[end] != (byte)'A' || file[end + 1] != (byte)'R') continue;
            ReadOnlySpan<byte> value = file.AsSpan(offset + 4, (int)length);
            bool printable = true;
            foreach (byte b in value) if (b < 32 || b > 126) { printable = false; break; }
            if (!printable) continue;
            string candidate = Encoding.ASCII.GetString(value);
            if (candidate.Contains('.') && candidate.EndsWith(".fx", StringComparison.OrdinalIgnoreCase)) continue;
            return candidate;
        }
        return null;
    }

    private static uint ReadBigEndianUInt32(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset, 4));

    private static string SafeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim().TrimEnd('.');
    }
}
