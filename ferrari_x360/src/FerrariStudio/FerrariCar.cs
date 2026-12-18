using System.Drawing.Imaging;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace FerrariStudio;

internal sealed record CarPart(string Name, string Lod, MebMesh Mesh, Matrix4x4 Transform);
internal sealed record TextureInfo(string Name, int Width, int Height, string Png);

/// <summary>
/// One vehicle .bff opened read only: parts (MEB) placed by the VHF node matrices, materials (BMT) with their diffuse
/// texture (XTX, decoded to PNG in the cache). The game is left-handed (D3D); the viewer and the exports are
/// right-handed, so Z is mirrored once and triangle winding reversed.
/// </summary>
internal sealed class FerrariCar
{
    public string Name { get; }
    public string Archive { get; }
    public List<CarPart> Parts { get; } = [];
    public Dictionary<string, BmtMaterial> Materials { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<TextureInfo> Textures { get; } = [];
    public List<string> Warnings { get; } = [];
    public IReadOnlyList<string> Lods => Parts.Select(p => p.Lod).Distinct().OrderBy(l => l).ToList();
    private readonly Dictionary<string, CarTexture?> loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> texturePng = new(StringComparer.OrdinalIgnoreCase);

    public FerrariCar(string bffPath, Action<string>? progress = null)
    {
        Archive = Path.GetFullPath(bffPath);
        Name = Path.GetFileNameWithoutExtension(bffPath);
        var bff = new BffArchive(bffPath);
        progress?.Invoke($"{bff.Entries.Count} voci, decompressione…");
        var data = new Dictionary<BffEntry, byte[]>();
        foreach (var e in bff.Entries.Where(e => e.Extension is "bmt" or "bml" or "vhf" or "xml" or "meb" or "xtx"))
            data[e] = bff.Extract(e);
        BffNames.Resolve(bff, data.Where(kv => kv.Key.Extension is "bmt" or "bml" or "vhf" or "xml").ToDictionary(kv => kv.Key, kv => kv.Value));

        // node matrices (VHF = XML: MATRIX id/Offset/Orientation, NODE Name/MatrixNumber)
        var transforms = new Dictionary<string, Matrix4x4>(StringComparer.OrdinalIgnoreCase);
        foreach (var (e, bytes) in data.Where(kv => kv.Key.Extension == "vhf"))
        {
            try
            {
                var doc = XDocument.Parse(System.Text.Encoding.UTF8.GetString(bytes).TrimEnd('\0'));
                var matrices = doc.Descendants("MATRIX").ToDictionary(m => (string?)m.Attribute("id") ?? "", m => m);
                foreach (var node in doc.Descendants("NODE"))
                {
                    if (!matrices.TryGetValue((string?)node.Attribute("MatrixNumber") ?? "", out var m)) continue;
                    float[] off = Floats((string?)m.Attribute("Offset")), q = Floats((string?)m.Attribute("Orientation"));
                    if (off.Length < 3 || q.Length < 4) continue;
                    var rot = Matrix4x4.CreateFromQuaternion(new Quaternion(q[0], q[1], q[2], q[3]));
                    rot.Translation = new Vector3(off[0], off[1], off[2]);
                    transforms[(string?)node.Attribute("Name") ?? ""] = rot;
                }
            }
            catch (Exception ex) { Warnings.Add($"{e.Name}: {ex.Message}"); }
        }

        foreach (var (e, bytes) in data.Where(kv => kv.Key.Extension == "bmt"))
        {
            try { var m = new BmtMaterial(bytes); Materials[m.Name] = m; }
            catch (Exception ex) { Warnings.Add($"{e.Name}: {ex.Message}"); }
        }

        // textures: decode once into the cache (keyed by archive size + date)
        var info = new FileInfo(Archive);
        string cache = Path.Combine(AppContext.BaseDirectory, "cache", $"{Name}_{info.Length:X}_{info.LastWriteTimeUtc.Ticks:X}");
        Directory.CreateDirectory(cache);
        progress?.Invoke("Decodifica texture…");
        foreach (var (e, bytes) in data.Where(kv => kv.Key.Extension == "xtx"))
        {
            string shortName = Path.GetFileNameWithoutExtension(e.Name);
            string png = Path.Combine(cache, shortName + ".png");
            try
            {
                int w, h;
                if (!File.Exists(png)) (w, h) = DecodeXtx(bytes, png);
                else { using var img = Image.FromFile(png); (w, h) = (img.Width, img.Height); }
                Textures.Add(new TextureInfo(e.Name, w, h, png));
                texturePng[e.Name] = png;
            }
            catch (Exception ex) { Warnings.Add($"{e.Name}: {ex.Message}"); }
        }

        progress?.Invoke("Lettura mesh…");
        // "_dmg" files are the damage variants of the same parts (same internal name), not shown in the preview
        foreach (var (e, bytes) in data.Where(kv => kv.Key.Extension == "meb" && !kv.Key.Name.Contains("_dmg", StringComparison.OrdinalIgnoreCase)).OrderBy(kv => kv.Key.Name))
        {
            try
            {
                var mesh = new MebMesh(bytes);
                string lod = mesh.Name.Contains("_LOD", StringComparison.OrdinalIgnoreCase)
                    ? mesh.Name[(mesh.Name.LastIndexOf("_LOD", StringComparison.OrdinalIgnoreCase) + 4)..] : "-";
                Parts.Add(new CarPart(mesh.Name, lod, mesh, transforms.TryGetValue(mesh.Name, out var t) ? t : Matrix4x4.Identity));
            }
            catch (Exception ex) { Warnings.Add($"{e.Name}: {ex.Message}"); }
        }
        // *_Livery.bff hold only textures/materials: they open as a texture set without a model
        if (Parts.Count == 0 && Textures.Count == 0)
            throw new InvalidDataException(Warnings.Count > 0
                ? "Nessuna mesh o texture leggibile in questo BFF.\n" + string.Join("\n", Warnings.Take(8))
                : $"Questo BFF non contiene modelli né texture (solo dati: {string.Join(", ", bff.Entries.Select(e => e.Extension).Distinct())}).");
    }

    private static float[] Floats(string? s) => (s ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();

    private static (int, int) DecodeXtx(byte[] bytes, string png)
    {
        int width, height;
        byte[] bgra;
        // fetch constant word 1 (header dword 8): low 6 bits = format; 0x02 = k_8 (one byte, grey)
        uint word1 = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(32));
        if ((word1 & 63) == 2) (width, height, bgra) = DecodeL8(bytes);
        else
        {
            var texture = new XdsTexture(bytes);
            (width, height, bgra) = (texture.Width, texture.Height, texture.DecodeLevel(0));
        }
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var bits = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try { for (int y = 0; y < height; y++) Marshal.Copy(bgra, y * width * 4, bits.Scan0 + y * bits.Stride, width * 4); }
        finally { bitmap.UnlockBits(bits); }
        bitmap.Save(png, ImageFormat.Png);
        return (width, height);
    }

    /// <summary>8-bit Xenos texture, base level: tiled 1-byte texels (pitch aligned to 32), shown as grey.</summary>
    private static (int, int, byte[]) DecodeL8(byte[] bytes)
    {
        uint word2 = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(36));
        int width = (int)(word2 & 8191) + 1, height = (int)((word2 >> 13) & 8191) + 1;
        int pitch = (width + 31) & ~31;
        var bgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int src = 52 + XenosTiling.Tiled2D(x, y, pitch, 0);
                byte v = src < bytes.Length ? bytes[src] : (byte)0;
                int d = (y * width + x) * 4;
                bgra[d] = bgra[d + 1] = bgra[d + 2] = v; bgra[d + 3] = 255;
            }
        return (width, height, bgra);
    }

    private CarTexture? Texture(string? sourcePath)
    {
        if (sourcePath == null) return null;
        string key = sourcePath.Replace('/', '\\');
        key = key[..^4] + ".xtx";
        if (loaded.TryGetValue(key, out var t)) return t;
        string? png = texturePng.FirstOrDefault(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;
        return loaded[key] = png != null && File.Exists(png) ? new CarTexture(png) : null;
    }

    /// <summary>The parts of one LOD ("A", "B", "C" or "*" for all), one CarMesh per primitive.</summary>
    public CarGeometry Build(string lod)
    {
        var meshes = new List<CarMesh>();
        foreach (var part in Parts.Where(p => lod == "*" || p.Lod.Equals(lod, StringComparison.OrdinalIgnoreCase) || p.Lod == "-"))
        {
            var m = part.Mesh;
            var normalMatrix = part.Transform; normalMatrix.Translation = Vector3.Zero;
            var positions = m.Positions.Select(p => Mirror(Vector3.Transform(p, part.Transform))).ToArray();
            Vector3[]? normals = m.Normals?.Select(n => Mirror(Vector3.Normalize(Vector3.TransformNormal(n, normalMatrix)))).ToArray();
            foreach (var prim in m.Primitives)
            {
                // compact the vertices this primitive uses
                var map = new Dictionary<int, int>();
                var idx = new int[prim.Indices.Length];
                for (int i = 0; i < idx.Length; i += 3)
                    for (int k = 0; k < 3; k++)
                    {
                        int src = prim.Indices[i + 2 - k];   // reversed winding after the mirror
                        if (!map.TryGetValue(src, out int dst)) map[src] = dst = map.Count;
                        idx[i + k] = dst;
                    }
                var order = map.OrderBy(kv => kv.Value).Select(kv => kv.Key).ToArray();
                var pos = order.Select(i => positions[i]).ToArray();
                var nrm = normals != null ? order.Select(i => normals[i]).ToArray() : ComputeNormals(pos, idx);
                var uv = m.Uv != null ? order.Select(i => m.Uv[i]).ToArray() : null;
                string matName = Path.GetFileNameWithoutExtension(prim.Material.Replace('\\', '/'));
                // not drawn as surfaces in game: light flare billboards (camera-facing sprites) and zprime.fx
                // (depth-only early-Z occluder of the cockpit)
                if (Materials.TryGetValue(matName, out var bm) && bm.Shader is string sh &&
                    (sh.Contains("billboard", StringComparison.OrdinalIgnoreCase) || sh.Contains("zprime", StringComparison.OrdinalIgnoreCase))) continue;
                meshes.Add(new CarMesh($"{part.Name} :: {matName}", meshes.Count, pos, uv, idx, nrm, Surface(matName)));
            }
        }
        return new CarGeometry(meshes, lod switch { "A" => 0, "B" => 1, "C" => 2, _ => 0 });
    }

    private static Vector3 Mirror(Vector3 v) => new(v.X, v.Y, -v.Z);

    private CarMaterial Surface(string materialName)
    {
        Materials.TryGetValue(materialName, out var bmt);
        string? diffuse = null;
        bmt?.Textures.TryGetValue("diffuseTexture", out diffuse);
        var tex = Texture(diffuse);
        string shader = (bmt?.Shader ?? "").ToLowerInvariant(), low = materialName.ToLowerInvariant();
        // Preview look from the shader/material family; colours come from the textures, not invented.
        // shader families of this game: bodywork.fx (paint), glass.fx, wheels.fx, tyres.fx, vehicles_basic.fx
        bool glass = shader.Contains("glass");
        bool paint = shader.Contains("bodywork");
        bool metal = shader.Contains("wheels") || shader.Contains("chrome");
        var color = tex != null ? Vector4.One : new Vector4(0.6f, 0.6f, 0.62f, 1);
        if (glass) color.W = tex != null && tex.HasAlpha ? 1 : 0.4f;
        float metallic = paint ? 0.5f : metal ? 0.9f : 0.05f, roughness = paint ? 0.25f : metal ? 0.15f : glass ? 0.05f : 0.55f;
        bool cutout = !glass && tex != null && tex.HasAlpha;
        var mat = new CarMaterial(materialName, color, metallic, roughness, tex, cutout);
        return glass && tex != null && tex.HasAlpha ? mat with { Color = new Vector4(1, 1, 1, 0.999f) } : mat;
    }

    private static Vector3[] ComputeNormals(Vector3[] p, int[] idx)
    {
        var n = new Vector3[p.Length];
        for (int i = 0; i + 2 < idx.Length; i += 3)
        {
            var f = Vector3.Cross(p[idx[i + 1]] - p[idx[i]], p[idx[i + 2]] - p[idx[i]]);
            n[idx[i]] += f; n[idx[i + 1]] += f; n[idx[i + 2]] += f;
        }
        for (int i = 0; i < n.Length; i++) n[i] = n[i].LengthSquared() > 1e-12f ? Vector3.Normalize(n[i]) : Vector3.UnitY;
        return n;
    }
}
