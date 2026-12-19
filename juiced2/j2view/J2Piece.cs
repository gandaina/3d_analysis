using System.Numerics;
using Analysis3D;
using Juiced2;

namespace J2View;

/// <summary>One model of cars\shared.jfs opened on its own, like a car with one or two parts: a rim (with or without a tyre), a pair of
/// seats, a steering wheel, a brake.</summary>
sealed class J2Piece : ICar
{
    static readonly string[] Sizes = { "195/55R15", "205/55R16", "225/45R17", "225/40R18", "255/35R19", "275/35R20" };

    readonly SharedPiece piece; readonly CarFiles files; readonly J2Look look; readonly TyreProfile? profile;
    readonly List<CarOption> options = new(); readonly List<Action<int>> setters = new();
    TyreSize? size; Scene? scene;

    public string Name => piece.Name;
    public IReadOnlyList<LodInfo> Lods { get; } = new[] { new LodInfo(0, "LOD 0 (full model)") };
    public IReadOnlyList<CarOption> Options => options;

    public J2Piece(GameData game, SharedPiece piece)
    {
        this.piece = piece; files = new CarFiles(game); look = new J2Look(files); profile = files.Profile;
        if (piece.Kind != "Wheels") return;
        options.Add(new CarOption { Name = "Tyre", Values = Sizes.Select(s => new OptionValue(s)).Prepend(new("none, rim as modelled")).ToList() });
        setters.Add(i => size = i == 0 ? null : TyreSize.Parse(Sizes[i - 1]));
        options.Add(new CarOption { Name = "Wheel colour", Values = J2Game.RimColours(game) });
        setters.Add(i => look.RimColour = i == 0 ? Vector3.One : game.WheelColours[i - 1]);
    }

    public void SetOption(int option, int value)
    {
        options[option].Index = value = Math.Clamp(value, 0, options[option].Values.Count - 1);
        setters[option](value); scene = null;
    }

    public Scene BuildScene(int lod)
    {
        if (scene != null) return scene;
        var s = new Scene { Lod = 0 };
        foreach (var (name, hash) in piece.Meshes)
        {
            if (files.Mesh(hash) is not { } m) continue;
            if (piece.Kind == "Wheels") look.Wheel(s.Root, "WHEEL", name, m, size, profile, Matrix4x4.Identity);
            else look.Part(s.Root, name, piece.Meshes.Length > 1 ? "PIECE" + name[^3..] : "PIECE", m, Matrix4x4.Identity);
        }
        return scene = s;
    }

    public IReadOnlyList<TextureEntry> Textures => look.Textures(BuildScene(0));
    public IReadOnlyList<string> Report(int lod) => files.Missing.Select(m => "not found: " + m).ToList();
    public void Dispose() => files.Dispose();
}
