using System.Drawing;
using System.Numerics;
using Analysis3D;
using Juiced2;

namespace J2View;

/// <summary>
/// One Juiced 2 car, assembled as the game does: models\X_STOCK.boh gives the node tree, cardefs\CarDef_X.txt says which
/// node belongs to which slot and which pieces may replace it; wheels come from the catalogue in cars\shared.jfs.
/// Axes: the game is left-handed (WHEEL_FL at -X, +Z front), so X is negated and the winding reversed. Units: cm -> m.
/// </summary>
sealed class J2Car : ICar
{
    const float Cm = 0.01f;
    const string TyreMaterial = "toyo_tyre";

    static readonly (string slot, string label)[] Slots =
    {
        ("FBUMP", "Front bumper"), ("RBUMP", "Rear bumper"), ("SKIRT", "Side skirts"), ("BONNET", "Bonnet"), ("ROOF", "Roof"), ("BOOT", "Boot"),
        ("SPOILER", "Spoiler"), ("HEADLIGHTS", "Headlights"), ("REARLIGHTS", "Rear lights"), ("WMIRROR", "Mirrors"), ("EXHAUST", "Exhaust"),
    };
    static readonly string[] Sides = { "", "_L", "_R", "_FL", "_FR", "_RL", "_RR" };

    readonly GameData game; readonly CarDef def; readonly CarFiles files;
    readonly (TyreSize? front, TyreSize? rear) tyres; readonly TyreProfile? profile;
    readonly J2Node stock; readonly J2Node? tune; readonly string prefix;
    readonly List<CarOption> options = new(); readonly List<Action<int>> setters = new();
    readonly Dictionary<string, CarPiece?> chosen = new(StringComparer.OrdinalIgnoreCase);
    bool lit; WideKit? wide; CatalogueItem? wheel; Vector3 paint, rimColour = Vector3.One; readonly List<string> notes = new();
    readonly Dictionary<string, SceneMaterial> materials = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, SceneTexture?> textures = new(StringComparer.OrdinalIgnoreCase);
    Scene? scene; List<TextureEntry>? list;

    public string Name => def.Id;
    public IReadOnlyList<LodInfo> Lods { get; } = new[] { new LodInfo(0, "LOD 0 (full model)") };
    public IReadOnlyList<CarOption> Options => options;

    public J2Car(GameData game, CarDef def)
    {
        this.game = game; this.def = def;
        files = new CarFiles(game, def.Id);
        stock = files.Hierarchy(def.Id + "_STOCK") ?? throw new InvalidDataException($"{def.Id}: models\\{def.Id}_STOCK.boh is missing");
        tune = files.Hierarchy(def.Id + "_TUNE");
        prefix = def.Id + "_";
        tyres = game.Tyres(def.Id); profile = files.Profile;
        if (tyres.front == null || profile == null) notes.Add("no tyre size in physics\\" + def.Id + ".txt: rims as modelled, no tyres");

        var palette = def.Colours.Count > 0 ? def.Colours : game.Palette;
        if (palette.Count > 0)
            Add("Paint", palette.Select((c, i) => new OptionValue($"{i + 1}. {c.kind.ToLowerInvariant()} ({B(c.rgb.X)}, {B(c.rgb.Y)}, {B(c.rgb.Z)})", Color.FromArgb(B(c.rgb.X), B(c.rgb.Y), B(c.rgb.Z)))),
                Math.Min(11, palette.Count - 1), i => { paint = palette[i].rgb; materials.Clear(); });
        else paint = new(0.5f);
        var kits = def.WideKits.Where(k => k.Pieces.Any(p => Exists(p.Piece))).ToList();
        if (kits.Count > 0) Add("Wide body kit", kits.Select(k => new OptionValue(J2Game.Pretty(k.Name))).Prepend(new("none")), 0, i => wide = i == 0 ? null : kits[i - 1]);
        foreach (var (slot, label) in Slots)
        {
            var pieces = def.Custom.Where(p => Slot(p.Slot) == slot && Exists(p.Piece)).ToList();
            if (pieces.Count == 0) continue;
            string s = slot;
            Add(label, pieces.Select(p => new OptionValue($"{J2Game.Pretty(p.Maker)} {Short(p.Piece)}".Trim())).Prepend(new("stock")), 0, i => chosen[s] = i == 0 ? null : pieces[i - 1]);
        }
        Add("Wheels", game.Wheels.Select(w => new OptionValue($"{J2Game.Pretty(w.Maker)} {w.Model}")).Prepend(new("stock")), 0, i => wheel = i == 0 ? null : game.Wheels[i - 1]);
        if (game.WheelColours.Count > 0)
            Add("Wheel colour", game.WheelColours.Select((c, i) => new OptionValue($"{i + 1}. ({B(c.X)}, {B(c.Y)}, {B(c.Z)})", Color.FromArgb(B(c.X), B(c.Y), B(c.Z)))).Prepend(new("as made")), 0,
                i => { rimColour = i == 0 ? Vector3.One : game.WheelColours[i - 1]; materials.Clear(); });
        Add("Lamps", new OptionValue[] { new("off"), new("lit") }, 0, i => lit = i == 1);
        foreach (var p in def.Custom) if (!Exists(p.Piece)) notes.Add($"{p.Slot} {p.Piece}: listed by the game, no mesh in its archives");
    }

    static int B(float f) => (int)MathF.Round(Math.Clamp(f, 0, 1) * 255);
    static string Slot(string s) => s.ToUpperInvariant() switch { "SSKIRT" => "SKIRT", var x => x };
    string Short(string n) => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? n[prefix.Length..] : n;
    bool Exists(string piece) => Sides.Any(s => files.HasMesh(piece + s));

    void Add(string name, IEnumerable<OptionValue> values, int index, Action<int> set)
    {
        options.Add(new CarOption { Name = name, Values = values.ToList(), Index = index }); setters.Add(set); set(index);
    }

    public void SetOption(int option, int value)
    {
        value = Math.Clamp(value, 0, options[option].Values.Count - 1);
        options[option].Index = value; setters[option](value); scene = null; list = null;
    }

    /// <summary>The piece in a slot now: own choice, else the wide kit's, else the stock one. A bumper brings its exhaust.</summary>
    string? Piece(string slot)
    {
        if (chosen.GetValueOrDefault(slot) is { } c) return c.Piece;
        if (slot == "EXHAUST")
        {
            var bumper = chosen.GetValueOrDefault("RBUMP") ?? wide?.Pieces.FirstOrDefault(p => Slot(p.Slot) == "RBUMP");
            if (bumper?.Exhaust is { Length: > 0 } e && Exists(e)) return e;
        }
        if (wide?.Pieces.FirstOrDefault(p => Slot(p.Slot) == slot) is { } w && Exists(w.Piece)) return w.Piece;
        return def.Standard.GetValueOrDefault(slot);
    }

    /// <summary>The mesh a node shows: stock node "350Z_SSKIRT_L" + piece "350Z_SSKIRT_VS1" -> "350Z_SSKIRT_VS1_L".</summary>
    string? MeshOf(J2Node n)
    {
        foreach (var (slot, std) in def.Standard)
        {
            if (slot.EndsWith("WHEELS", StringComparison.OrdinalIgnoreCase) || !n.Name.StartsWith(std, StringComparison.OrdinalIgnoreCase)) continue;
            string side = n.Name[std.Length..].ToUpperInvariant();
            if (!Sides.Contains(side) || Piece(Slot(slot)) is not { } p || p.Equals(std, StringComparison.OrdinalIgnoreCase)) continue;
            return files.HasMesh(p + side) ? p + side : files.HasMesh(p) ? p : n.Mesh;
        }
        return n.Mesh;
    }

    public Scene BuildScene(int lod)
    {
        if (scene != null) return scene;
        var s = new Scene { Lod = 0 }; var keys = new HashSet<string>();
        var body = new SceneNode { Name = "body" }; var interior = new SceneNode { Name = "interior" }; var wheels = new SceneNode { Name = "wheels" };
        s.Root.Children.Add(body); s.Root.Children.Add(interior); s.Root.Children.Add(wheels);

        // the node's axes in the scene (X mirrored, metres)
        static Matrix4x4 Frame(Matrix4x4 w)
        {
            var m = Matrix4x4.CreateScale(-1, 1, 1); var f = m * w * m;
            f.Translation *= Cm; return f;
        }
        void Part(SceneNode to, string name, string key, J2Mesh mesh, Matrix4x4 world, bool hidden)
        {
            string k = key; for (int i = 2; !keys.Add(k); i++) k = key + "_" + i;
            var part = new ScenePart { Name = k == key ? name : name + k[key.Length..], Key = k, HiddenByDefault = hidden, Frame = Frame(world) };
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var sub in mesh.Subs)
            {
                if (sub.Indices.Length == 0) continue;
                string n = sub.Material; for (int i = 2; !used.Add(n); i++) n = sub.Material + "_" + i;
                part.Meshes.Add(Convert(sub, n, world));
            }
            if (part.Meshes.Count > 0) to.Parts.Add(part);
        }
        void Walk(J2Node n, Matrix4x4 parent, bool inside)
        {
            var world = n.Local * parent;
            string key = Short(n.Name).ToUpperInvariant();
            inside |= key == "INTERIOR";
            if (key is "WHEEL_FL" or "WHEEL_FR" or "WHEEL_RL" or "WHEEL_RR") Wheel(key, world);
            else if (key == "INTERIOR" && n.Mesh != null && files.Mesh(n.Mesh) is { } cabin && RearSeat(cabin, world) is { } split)
            {
                Part(interior, n.Mesh, key, split.rest, world, false);
                Part(interior, prefix + "SEAT_REAR", "SEAT_REAR", split.seat, world, false);
            }
            else if (MeshOf(n) is { } m && files.Mesh(m) is { } mesh)
                // _DEAD = broken lamps, LIGHTSON / BRKLIGHT = glow sheets the game shows only when lit
                Part(inside ? interior : body, m, key, mesh, world, key.Contains("_DEAD") || !lit && (key.Contains("LIGHTSON") || key.Contains("BRKLIGHT")));
            foreach (var c in n.Children) Walk(c, world, inside);
        }
        void Wheel(string key, Matrix4x4 world)
        {
            string? name = wheel?.Mesh ?? def.Standard.GetValueOrDefault(key[6] == 'F' ? "FWHEELS" : "RWHEELS");
            if (name == null || files.Mesh(name) is not { } rim) return;
            var size = key[6] == 'F' ? tyres.front : tyres.rear;
            if (size is { } z && profile != null)
            {
                // all rims are modelled at one size: the game scales them to the car's, and the wheel stands on the ground
                var k = profile.RimScale(z); rim = Scaled(rim, new(k.X, k.Y, k.Y)); world.M42 = z.OuterRadius;
            }
            // rims are modelled for the car's left side (-X outwards): turned half round on the right
            var place = key[7] == 'R' ? Matrix4x4.CreateRotationY(MathF.PI) * world : world;
            var one = new SceneNode { Name = key, Piece = true, Frame = Frame(place) }; wheels.Children.Add(one);
            Part(one, key + "_" + name, key, rim, place, false);
            if (size is { } s && profile != null && !rim.Subs.Any(x => x.Material.Contains("tyre", StringComparison.OrdinalIgnoreCase)))
                Part(one, $"{key}_TYRE_{s.ToString().Replace('/', '-')}", key + "_TYRE", new J2Mesh { Subs = new[] { profile.Build(s, TyreMaterial) } }, place, false);
        }
        Walk(stock, Matrix4x4.Identity, false);
        if (tune != null)
        {
            var tuning = new SceneNode { Name = "tuning_xray" };   // the workshop's x-ray parts: engine, turbo, struts...
            void Tune(J2Node n, Matrix4x4 parent)
            {
                var world = n.Local * parent;
                if (n.Mesh != null && files.Mesh(n.Mesh) is { } mesh) Part(tuning, n.Mesh, "TUNE_" + Short(n.Name).ToUpperInvariant(), mesh, world, true);
                foreach (var c in n.Children) Tune(c, world);
            }
            Tune(tune, Matrix4x4.Identity);
            if (tuning.Parts.Count > 0) s.Root.Children.Add(tuning);
        }
        s.Root.Children.RemoveAll(c => !c.AllParts().Any());
        return scene = s;
    }

    /// <summary>The rear bench, part of the cabin mesh in the game: the pieces in the seat material that lie behind the front seat. Null
    /// when the car has none (two-seaters keep only trims in that material).</summary>
    (J2Mesh rest, J2Mesh seat)? RearSeat(J2Mesh cabin, Matrix4x4 world)
    {
        (float lo, float hi)? front = null;
        void Find(J2Node n, Matrix4x4 parent)
        {
            var w = n.Local * parent;
            if (Short(n.Name).Equals("SEAT_FL", StringComparison.OrdinalIgnoreCase) && n.Mesh != null && files.Mesh(n.Mesh) is { } m)
            { var z = m.Subs.SelectMany(s => s.Positions).Select(p => Vector3.Transform(p, w).Z).ToList(); if (z.Count > 0) front = (z.Min(), z.Max()); }
            foreach (var c in n.Children) Find(c, w);
        }
        Find(stock, Matrix4x4.Identity);
        if (front is not { } f) return null;
        float middle = (f.lo + f.hi) / 2; int tris = 0; Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        var rest = new List<J2SubMesh>(); var seat = new List<J2SubMesh>();
        foreach (var s in cabin.Subs)
        {
            if (!s.Material.Contains("SEAT", StringComparison.OrdinalIgnoreCase)) { rest.Add(s); continue; }
            var back = new List<int>(); var keep = new List<int>();
            foreach (var piece in Connected(s))
            {
                var p = piece.Select(i => Vector3.Transform(s.Positions[i], world)).ToList();
                if (p.Max(q => q.Z) >= middle) { keep.AddRange(piece); continue; }
                back.AddRange(piece); tris += piece.Count / 3;
                foreach (var q in p) { lo = Vector3.Min(lo, q); hi = Vector3.Max(hi, q); }
            }
            if (keep.Count > 0) rest.Add(Cut(s, keep));
            if (back.Count > 0) seat.Add(Cut(s, back));
        }
        return tris >= 200 && hi.X - lo.X >= 80 && hi.Y - lo.Y >= 40 ? (new J2Mesh { Subs = rest.ToArray() }, new J2Mesh { Subs = seat.ToArray() }) : null;
    }

    /// <summary>The index lists of the pieces of a mesh that do not touch each other.</summary>
    static IEnumerable<List<int>> Connected(J2SubMesh s)
    {
        var id = new Dictionary<(int, int, int), int>(); var up = new List<int>();
        int Root(int i) { while (up[i] != i) i = up[i] = up[up[i]]; return i; }
        var at = Array.ConvertAll(s.Positions, p =>
        {
            var k = ((int)MathF.Round(p.X * 20), (int)MathF.Round(p.Y * 20), (int)MathF.Round(p.Z * 20));
            if (!id.TryGetValue(k, out int n)) { id[k] = n = up.Count; up.Add(n); }
            return n;
        });
        for (int i = 0; i + 2 < s.Indices.Length; i += 3) { up[Root(at[s.Indices[i]])] = Root(at[s.Indices[i + 1]]); up[Root(at[s.Indices[i + 1]])] = Root(at[s.Indices[i + 2]]); }
        return s.Indices.Chunk(3).GroupBy(t => Root(at[t[0]])).Select(g => g.SelectMany(t => t).ToList()).ToList();
    }

    static J2SubMesh Cut(J2SubMesh s, List<int> indices)
    {
        var map = new Dictionary<int, int>(); var from = new List<int>();
        var idx = indices.Select(i => { if (!map.TryGetValue(i, out int n)) { map[i] = n = from.Count; from.Add(i); } return n; }).ToArray();
        T[] Take<T>(T[] a) => from.Select(i => a[i]).ToArray();
        return new J2SubMesh { Material = s.Material, Positions = Take(s.Positions), Normals = Take(s.Normals), Uv0 = Take(s.Uv0), Uv1 = s.Uv1 == null ? null : Take(s.Uv1), Indices = idx };
    }

    static J2Mesh Scaled(J2Mesh m, Vector3 k) => new()
    {
        Subs = m.Subs.Select(x => new J2SubMesh { Material = x.Material, Positions = Array.ConvertAll(x.Positions, p => p * k), Normals = Array.ConvertAll(x.Normals, n => n / k), Uv0 = x.Uv0, Uv1 = x.Uv1, Indices = x.Indices }).ToArray(),
    };

    /// <summary>Tread and lettering exist only as a normal map (TOYO2_SKIN_NM_NEW): turned into a rubber sheet, grooves dark on the tread
    /// and edges light on the side walls, so every export has them too.</summary>
    SceneTexture? TyreSheet(string? bump)
    {
        if (bump == null) return null;
        if (textures.TryGetValue(bump + "|rubber", out var done)) return done;
        SceneTexture? t = null;
        if (files.Texture(bump) is { } src)
        {
            var n = src.Decode(); var px = new byte[n.Length];
            for (int i = 0; i < n.Length; i += 4)
            {
                float x = n[i] / 127.5f - 1, y = n[i + 1] / 127.5f - 1, slope = MathF.Min(MathF.Sqrt(x * x + y * y), 1), u = (i / 4 % src.Width + 0.5f) / src.Width;
                float c = u is > 0.17f and < 0.81f ? 50 * (1 - 0.75f * slope) : 44 + 70 * slope;
                px[i] = px[i + 1] = px[i + 2] = (byte)c; px[i + 3] = 255;
            }
            t = new SceneTexture { Name = "toyo_tyre_rubber", Width = src.Width, Height = src.Height, Rgba = px };
        }
        return textures[bump + "|rubber"] = t;
    }

    SceneMesh Convert(J2SubMesh m, string name, Matrix4x4 world)
    {
        static Vector3 Mirror(Vector3 v) => new(-v.X, v.Y, v.Z);
        var idx = new int[m.Indices.Length];
        for (int i = 0; i < idx.Length; i += 3) { idx[i] = m.Indices[i]; idx[i + 1] = m.Indices[i + 2]; idx[i + 2] = m.Indices[i + 1]; }
        return new SceneMesh
        {
            Name = name, Indices = idx, Uvs = m.Uv0, Material = Material(m.Material),
            Positions = Array.ConvertAll(m.Positions, p => Mirror(Vector3.Transform(p, world)) * Cm),
            Normals = Array.ConvertAll(m.Normals, n => { var v = Mirror(Vector3.TransformNormal(n, world)); float l = v.Length(); return l > 1e-6f ? v / l : Vector3.UnitY; }),
            // BACKFACED_POLY repeats the panel from the inside (same vertices, turned winding); NO_* = what shows when the piece is knocked off
            HiddenByDefault = m.Material.ToUpperInvariant() is "BACKFACED_POLY" or "NO_BUMPERS" or "NO_SSKIRTS" or "NO_LIGHTS",
        };
    }

    SceneTexture? Texture(string name, string? opacity)
    {
        string key = opacity == null ? name : name + "|" + opacity;
        if (textures.TryGetValue(key, out var t)) return t;
        if (files.Texture(name) is { } src)
        {
            var px = src.Decode(); string suffix = "";
            if (opacity == null) { for (int i = 3; i < px.Length; i += 4) px[i] = 255; }
            else
            {
                suffix = "_alpha";
                if (!opacity.Equals(name, StringComparison.OrdinalIgnoreCase) && files.Texture(opacity) is { } o)
                {
                    var a = o.Decode(); suffix = "_" + opacity;
                    for (int y = 0; y < src.Height; y++) for (int x = 0; x < src.Width; x++) px[(y * src.Width + x) * 4 + 3] = a[(y * o.Height / src.Height * o.Width + x * o.Width / src.Width) * 4 + 3];
                }
            }
            t = new SceneTexture { Name = name.ToLowerInvariant() + suffix.ToLowerInvariant(), Width = src.Width, Height = src.Height, Rgba = px };
        }
        return textures[key] = t;
    }

    /// <summary>.pmd -> preview material, by the game's effect name. The colour1/colour2 in the files of the "car" effects are
    /// place-holders (the game sets the paint at run time): those take the paint picked.</summary>
    SceneMaterial Material(string name)
    {
        if (materials.TryGetValue(name, out var done)) return done;
        var p = files.Material(name);
        string fx = p?.Effect.ToLowerInvariant() ?? "", up = name.ToUpperInvariant();
        string? baseTex = p?.Get("baseTexture"), opacity = p?.Get("opacityTexture");
        string note = p == null ? "no .pmd" : $"effect {p.Effect}, base {baseTex ?? "-"}, opacity {opacity ?? "-"}";
        Vector4 V(Vector3 c, float a = 1) => new(c, a);
        SceneMaterial m;
        bool painted = baseTex == null || baseTex.Equals("alpha", StringComparison.OrdinalIgnoreCase) || up.EndsWith("_BODY");   // a real sheet (MINI_MISC) keeps its own colours
        if (painted && fx is ("car" or "carplastic" or "cargpr" or "carlicenced"))
            m = up.Contains("CARBON") ? new() { Name = name, BaseColor = V(new(0.07f)), Roughness = 0.25f, Note = note + " (carbon)" }
              : up == "BACKFACED_POLY" ? new() { Name = name, BaseColor = V(new(0.03f)), Roughness = 0.9f, Note = note }
              : new() { Name = name, BaseColor = V(paint), Roughness = 0.2f, Note = note + " (paint)" };
        else if (fx == "carglass")
            m = new() { Name = name, BaseColor = V(new(0.02f), up.Contains("DRK") ? 0.85f : 0.45f), Alpha = AlphaMode.Blend, Roughness = 0.08f, Note = note };
        else if (fx == "xray")
            m = new() { Name = name, BaseColor = V(new(0.45f, 0.65f, 0.85f)), Roughness = 0.4f, Note = note };
        else if (fx == "tyre")
            {
            var t = TyreSheet(p?.Get("bumpTexture"));
            m = new() { Name = name, Texture = t, BaseColor = V(t == null ? new(0.18f) : Vector3.One), Roughness = 0.8f, Note = note + ", tread from " + (p?.Get("bumpTexture") ?? "-") };
        }
        else
        {
            bool flat = opacity == null || opacity.Equals("no_alpha", StringComparison.OrdinalIgnoreCase), clear = opacity != null && opacity.Equals("alpha", StringComparison.OrdinalIgnoreCase);
            float reflect = Math.Max(p?.Float("maxReflect", 0) ?? 0, 0);
            if (fx == "simple_no_z") // lamp covers: only their reflection shows
                m = new() { Name = name, BaseColor = V(new(0.9f), 0.12f), Alpha = AlphaMode.Blend, Roughness = 0.08f, Note = note };
            else
            {
                var t = baseTex == null ? null : Texture(baseTex, flat || clear ? null : opacity);
                bool glow = fx == "luminous" && !flat, chrome = reflect >= 0.9f;
                var c = t != null ? (chrome && baseTex!.StartsWith("BLACK", StringComparison.OrdinalIgnoreCase) ? new Vector3(0.8f) : Vector3.One) : p?.Color("colour1") ?? new(up == "PLASTIC" ? 0.06f : 0.4f);
                if (fx == "wheel" && up.StartsWith("WHEEL")) c *= rimColour;
                m = new()
                {
                    Name = name, Texture = chrome && c != Vector3.One ? null : t, BaseColor = V(c), Alpha = glow ? AlphaMode.Additive : t is { HasAlpha: true } ? AlphaMode.Cutout : AlphaMode.Opaque,
                    Metallic = chrome ? 1 : 0, Roughness = chrome ? 0.1f : fx == "wheel" ? 0.35f : Math.Clamp(0.8f - reflect, 0.2f, 0.8f), Note = note,
                };
            }
        }
        return materials[name] = m;
    }

    public IReadOnlyList<TextureEntry> Textures => list ??= BuildTextures();

    List<TextureEntry> BuildTextures()
    {
        var use = new SortedDictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in BuildScene(0).AllMeshes().Select(m => m.Material.Name).Distinct())
            if (files.Material(n) is { } p)
                foreach (var slot in new[] { "baseTexture", "opacityTexture", "lumTexture", "specTexture", "bumpTexture", "detailTexture", "detailNormalTexture", "lightTexture" })
                    if (p.Get(slot) is { } t) { if (!use.TryGetValue(t, out var set)) use[t] = set = new(); set.Add($"{n}.{slot.Replace("Texture", "")}"); }
        var r = new List<TextureEntry>();
        foreach (var (n, by) in use)
        {
            var t = files.Texture(n);
            r.Add(new TextureEntry { Name = n, Width = t?.Width ?? 0, Height = t?.Height ?? 0, Format = t?.Format ?? "-", State = t == null ? "not in the game's archives" : "decoded", UsedBy = string.Join(" ", by), Pixels = () => files.Texture(n)?.Decode() });
        }
        return r;
    }

    public IReadOnlyList<string> Report(int lod) => notes.Concat(files.Missing.Select(m => "not found: " + m)).ToList();
    public void Dispose() => files.Dispose();
}
