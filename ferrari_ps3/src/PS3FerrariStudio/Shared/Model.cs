using System.Drawing.Imaging;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace Ps3FerrariStudio;

internal sealed record CarMaterial(string Name, Vector4 Color, float Metallic, float Roughness, CarTexture? Texture = null, bool Cutout = false);

internal sealed record CarMesh(string Name, int Material, Vector3[] Positions, Vector2[]? UV, int[] Indices, Vector3[] Normals, CarMaterial Surface);

internal sealed record CarGeometry(List<CarMesh> Meshes, int Lod)
{
    public int TriangleCount => Meshes.Sum(m => m.Indices.Length / 3);

    // ExportObj (the old OBJ writer) moved to _old/Shared/CarGeometryObj.cs: the viewer exports through the common base.
}

/// <summary>A decoded texture saved as PNG (the exporters copy the file), with its RGBA level 0 for the GPU.</summary>
internal sealed class CarTexture
{
    public string Path { get; }
    public int Width { get; }
    public int Height { get; }
    public byte[] Rgba { get; }
    public bool HasAlpha { get; }

    public CarTexture(string path)
    {
        Path = path;
        using var original = new Bitmap(path);
        using var bitmap = new Bitmap(original.Width, original.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap)) g.DrawImageUnscaled(original, 0, 0);
        Width = bitmap.Width; Height = bitmap.Height;
        var bits = bitmap.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var packed = new int[Width * Height];
        try { for (int y = 0; y < Height; y++) Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), packed, y * Width, Width); }
        finally { bitmap.UnlockBits(bits); }
        Rgba = new byte[packed.Length * 4];
        bool alpha = false;
        for (int i = 0; i < packed.Length; i++)
        {
            int c = packed[i];
            Rgba[i * 4] = (byte)(c >> 16); Rgba[i * 4 + 1] = (byte)(c >> 8); Rgba[i * 4 + 2] = (byte)c; Rgba[i * 4 + 3] = (byte)((uint)c >> 24);
            if (((uint)c >> 24) < 250) alpha = true;
        }
        HasAlpha = alpha;
    }
}
