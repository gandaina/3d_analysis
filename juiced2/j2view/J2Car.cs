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
    bool lit; WideKit? wide; CatalogueItem? wheel, seats, steering; readonly J2Look look; readonly List<string> notes = new();
    Scene? scene; List<TextureEntry>? list;

    public string Name => def.Id;
    public IReadOnlyList<LodInfo> Lods { get; } = new[] { new LodInfo(0, "LOD 0 (full model)") };
    public IReadOnlyList<CarOption> Options => options;

    public J2Car(GameData game, CarDef def)
    {
        this.game = game; this.def = def;
        files = new CarFiles(game, def.Id); look = new J2Look(files);
        stock = files.Hierarchy(def.Id + "_STOCK") ?? throw new InvalidDataException($"{def.Id}: models\\{def.Id}_STOCK.boh is missing");
        tune = files.Hierarchy(def.Id + "_TUNE");
        prefix = def.Id + "_";
        tyres = game.Tyres(def.Id); profile = files.Profile;
        if (tyres.front == null || profile == null) notes.Add("no tyre size in physics\\" + def.Id + ".txt: rims as modelled, no tyres");

        var palette = def.Colours.Count > 0 ? def.Colours : game.Palette;
        if (palette.Count > 0)
            Add("Paint", palette.Select((c, i) => new OptionValue($"{i + 1}. {c.kind.ToLowerInvariant()} ({B(c.rgb.X)}, {B(c.rgb.Y)}, {B(c.rgb.Z)})", Color.FromArgb(B(c.rgb.X), B(c.rgb.Y), B(c.rgb.Z)))),
                Math.Min(11, palette.Count - 1), i => look.Paint = palette[i].rgb);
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
            Add("Wheel colour", J2Game.RimColours(game), 0,
                i => look.RimColour = i == 0 ? Vector3.One : game.WheelColours[i - 1]);
        Add("Seats", game.Seats.Select(w => new OptionValue(J2Game.Label(w))).Prepend(new("stock")), 0, i => seats = i == 0 ? null : game.Seats[i - 1]);
        Add("Steering wheel", game.SteeringWheels.Select(w => new OptionValue(J2Game.Label(w))).Prepend(new("stock")), 0, i => steering = i == 0 ? null : game.SteeringWheels[i - 1]);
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

        void Part(SceneNode to, string name, string key, J2Mesh mesh, Matrix4x4 world, bool hidden)
        {
            string k = key; for (int i = 2; !keys.Add(k); i++) k = key + "_" + i;
            look.Part(to, k == key ? name : name + k[key.Length..], k, mesh, world, hidden);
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
            // bought seats and steering wheels come from cars\shared.jfs
            else if (key is "SEAT_FL" or "SEAT_FR" && seats != null && files.Mesh(seats.Mesh + key[4..]) is { } seat)
                Part(interior, seats.Mesh + key[4..], key, seat, SeatPlace(key == "SEAT_FR"), false);
            else if (key == "STWHEEL" && steering != null && files.Mesh(steering.Mesh) is { } st)
                Part(interior, steering.Mesh, key, st, world, false);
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
            if (size is { } z && profile != null) world.M42 = z.OuterRadius;   // the wheel stands on the ground
            // rims are modelled for the car's left side (-X outwards): turned half round on the right
            look.Wheel(wheels, key, key + "_" + name, rim, size, profile, key[7] == 'R' ? Matrix4x4.CreateRotationY(MathF.PI) * world : world);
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

    /// <summary>Where the game puts a bought seat (0x4760AC): modelled in the space of one car, moved by the DRIVER_SEAT node taken on the
    /// left plus (34, -35, 0) cm; the right one mirrored.</summary>
    Matrix4x4 SeatPlace(bool right)
    {
        var at = new Vector3(-34, 35, 0);
        void Find(J2Node n, Matrix4x4 parent)
        {
            var w = n.Local * parent;
            if (Short(n.Name).Equals("DRIVER_SEAT", StringComparison.OrdinalIgnoreCase)) at = w.Translation;
            foreach (var c in n.Children) Find(c, w);
        }
        Find(stock, Matrix4x4.Identity);
        float x = 34 - MathF.Abs(at.X);
        return Matrix4x4.CreateTranslation(right ? -x : x, at.Y - 35, at.Z);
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

    public IReadOnlyList<TextureEntry> Textures => list ??= look.Textures(BuildScene(0));

    public IReadOnlyList<string> Report(int lod) => notes.Concat(files.Missing.Select(m => "not found: " + m)).ToList();
    public void Dispose() => files.Dispose();
}
