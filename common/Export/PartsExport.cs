using System.Globalization;
using System.Numerics;
using System.Text;

namespace Analysis3D.Export;

/// <summary>What goes into one file of its own: a part, a group marked as one piece (a wheel = rim + tyre), or what was selected.</summary>
public sealed record Piece(string Name, Matrix4x4? Frame, IReadOnlyList<(ScenePart part, IReadOnlyList<SceneMesh> meshes)> Content);

/// <summary>
/// "Parts as separate files": &lt;car&gt;\parts\obj|fbx|gltf\&lt;piece&gt;.*, each piece about its own origin (wheel hub, steering column,
/// hinge) and unturned; parts.txt says where each one sits in the car. Written and read back by the same exporters as the whole car.
/// </summary>
public static class PartsExport
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Every shown piece of a scene.</summary>
    public static List<Piece> All(Scene scene, Visibility vis)
    {
        var r = new List<Piece>();
        void Walk(SceneNode n)
        {
            if (n.Piece) { Add(n.Name, n.Frame, n.AllParts()); return; }
            foreach (var p in n.Parts) Add(p.Name, p.Frame, [p]);
            foreach (var c in n.Children) Walk(c);
        }
        void Add(string name, Matrix4x4? frame, IEnumerable<ScenePart> parts)
        {
            var c = Content(parts, vis.IsShown);
            if (c.Count > 0) r.Add(new(name, frame, c));
        }
        Walk(scene.Root);
        return r;
    }

    /// <summary>One piece from a selection: what is shown of it; when nothing is, all that is not hidden by default; else all.</summary>
    public static Piece? Of(string name, Matrix4x4? frame, IEnumerable<ScenePart> parts, Visibility vis, SceneMesh? only = null)
    {
        var list = parts.ToList();
        if (only != null) return new(name, frame, [(list[0], [only])]);
        var c = Content(list, vis.IsShown);
        if (c.Count == 0) c = Content(list, (_, m) => !m.HiddenByDefault);
        if (c.Count == 0) c = Content(list, (_, _) => true);
        return c.Count == 0 ? null : new(name, frame, c);
    }

    static List<(ScenePart, IReadOnlyList<SceneMesh>)> Content(IEnumerable<ScenePart> parts, Func<ScenePart, SceneMesh, bool> take) =>
        parts.Select(p => (p, (IReadOnlyList<SceneMesh>)p.Meshes.Where(m => m.TriangleCount > 0 && take(p, m)).ToList())).Where(x => x.Item2.Count > 0).ToList();

    /// <summary>Write the pieces in one format into &lt;dir&gt;\obj|fbx|gltf.</summary>
    public static ExportResult Run(ExportJob job, int lod, string dir, string format, IReadOnlyList<Piece> pieces, bool list = true)
    {
        dir = Path.Combine(dir, format == "glb" ? "gltf" : format);
        Directory.CreateDirectory(dir);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var problems = new List<string>();
        var places = new StringBuilder($"# {job.Car.Name} LOD {lod}: where each piece sits in the car (metres, Y up, right-handed)\n# file\tx\ty\tz\tquaternion x\ty\tz\tw\n");
        int tris = 0, want = 0;
        foreach (var piece in pieces)
        {
            string name = SceneExport.FileSafe(piece.Name);
            for (int k = 2; !used.Add(name); k++) name = SceneExport.FileSafe(piece.Name) + "_" + k;
            var place = Place(piece); Matrix4x4.Invert(place, out var back);
            var scene = new Scene { Lod = lod };
            foreach (var (part, meshes) in piece.Content)
            {
                var q = new ScenePart { Name = part.Name };
                foreach (var m in meshes)
                    q.Meshes.Add(new SceneMesh
                    {
                        Name = m.Name, Uvs = m.Uvs, Colors = m.Colors, Indices = m.Indices, Material = m.Material,
                        Positions = Array.ConvertAll(m.Positions, p => Vector3.Transform(p, back)), Normals = Array.ConvertAll(m.Normals, n => Vector3.TransformNormal(n, back)),
                    });
                scene.Root.Parts.Add(q);
            }
            var one = new ExportJob { Car = new Named(name), Scene = _ => scene, Lods = [lod], Visibility = new Visibility(), Tool = job.Tool };
            var r = format switch { "obj" => SceneExport.Obj(one, dir), "fbx" => SceneExport.Fbx(one, dir), _ => SceneExport.Glb(one, dir) };
            if (!r.Ok) problems.Add($"{name}: {r.Check}");
            tris += r.Triangles; want += piece.Content.Sum(c => c.meshes.Sum(m => m.TriangleCount));
            var t = place.Translation; var rot = Quaternion.CreateFromRotationMatrix(place);
            places.Append(string.Create(Inv, $"{name}\t{t.X:F4}\t{t.Y:F4}\t{t.Z:F4}\t{rot.X:F5}\t{rot.Y:F5}\t{rot.Z:F5}\t{rot.W:F5}\n"));
        }
        if (tris != want) problems.Add($"{tris} triangles written, the pieces have {want}");
        if (list) File.WriteAllText(Path.Combine(dir, "parts.txt"), places.ToString());
        return new ExportResult($"parts {format}", dir, pieces.Count, tris, want, problems.Count == 0 && pieces.Count > 0,
            pieces.Count == 0 ? "nothing to export" : problems.Count == 0 ? $"{pieces.Count} pieces, {tris} triangles" : string.Join("; ", problems));
    }

    /// <summary>The piece's own frame without its scale; when that origin is more than 10 cm off the piece (a seat modelled in
    /// the car's space), the middle of its base instead.</summary>
    static Matrix4x4 Place(Piece piece)
    {
        var f = piece.Frame ?? Matrix4x4.Identity;
        Vector3 x = new(f.M11, f.M12, f.M13), y = new(f.M21, f.M22, f.M23), z = new(f.M31, f.M32, f.M33);
        var m = Matrix4x4.Identity;
        if (x.LengthSquared() > 1e-9f && y.LengthSquared() > 1e-9f && z.LengthSquared() > 1e-9f)
        {
            x = Vector3.Normalize(x); y = Vector3.Normalize(y); z = Vector3.Normalize(z);
            if (MathF.Abs(Vector3.Dot(x, y)) < 1e-3f && MathF.Abs(Vector3.Dot(y, z)) < 1e-3f && Vector3.Dot(Vector3.Cross(x, y), z) > 0.99f)
                m = new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        }
        m.Translation = f.Translation;
        Matrix4x4.Invert(m, out var back);
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var mesh in piece.Content.SelectMany(c => c.meshes))
            foreach (int i in mesh.Indices) { var p = Vector3.Transform(mesh.Positions[i], back); lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
        if (Vector3.Distance(Vector3.Clamp(Vector3.Zero, lo, hi), Vector3.Zero) > 0.1f)
            m.Translation = Vector3.Transform(new((lo.X + hi.X) / 2, lo.Y, (lo.Z + hi.Z) / 2), m);
        return m;
    }

    /// <summary>Gives the exporters the piece's name in place of the car's.</summary>
    sealed class Named(string name) : ICar
    {
        public string Name => name;
        public IReadOnlyList<LodInfo> Lods => [];
        public IReadOnlyList<CarOption> Options => [];
        public void SetOption(int option, int value) { }
        public Scene BuildScene(int lod) => throw new NotSupportedException();
        public IReadOnlyList<TextureEntry> Textures => [];
        public void Dispose() { }
    }
}
