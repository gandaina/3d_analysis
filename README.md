# 3d_analysis

Car model viewers and exporters for racing games: **one program, one window, ten games**. Pick a game folder, pick a
car, look at it in 3D with its textures, paints, rims and body kits, and export it to **OBJ, FBX or glTF (.glb)**.

![Cars from the supported games, rendered by the viewers](docs/cars.jpg)

| Game | Platform | Viewer | What it opens |
|---|---|---|---|
| Juiced 2: Hot Import Nights | PC | `j2view` | 91 cars, every body kit piece, 163 wheels, 15 seats, 12 steering wheels, game paints; the shared pieces also on their own |
| Test Drive Unlimited | Xbox 360 | `tdu2view` | 99 cars and bikes, interiors, rims; reads a Games on Demand package as it is |
| Test Drive Unlimited 2 | Xbox 360 | `tdu2view` | 111 cars, interiors, rims, paints, 25,984 game textures |
| Project Gotham Racing 3 / 4 | Xbox 360 | `pgrview` | 203 cars |
| Gran Turismo 5 / 6 | PS3 | `gtview` | cars of the extracted volumes (the wheels are separate models) |
| Blur | Xbox 360 | `blurview` | 81 cars |
| Test Drive: Ferrari Racing Legends | Xbox 360 | `ferrariview` | 52 cars and their cockpits |
| Ferrari: The Race Experience | PS3 | `ferrarips3view` | 34 cars |
| Forza Motorsport | Xbox | `fm1view` | 234 cars, 269 wheels |
| Enthusia Professional Racing | PS2 | `enthview` | race and showroom models |

**New here? [User guide](docs/GUIDE.md) and [every program, one by one](docs/GAMES.md)** - **Italiano: [guida all'uso](docs/GUIDA.md) e [tutti i programmi](docs/GIOCHI.md)**

**No game files are included.** You need your own copy of the game. The viewers only read it.

## Download

Ready-made viewers: [latest release](https://github.com/gandaina/3d_analysis/releases/latest) (Windows x64, needs the
[.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0)). Unzip, start the `.exe` of your game.

## Build and run

Windows 10/11 x64 and the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```
git clone https://github.com/gandaina/3d_analysis
cd 3d_analysis
dotnet build 3d_analysis.sln -c Release
juiced2\j2view\bin\x64\Release\net9.0-windows\j2view.exe
```

Every viewer is at `<game>\<viewer>\bin\x64\Release\net9.0-windows\<viewer>.exe`. On the first start use
**File > Open game folder** (the dialog says which folder it wants). Paths such as `E:\DEV\...` in the notes are the
author's folders: use yours.

## What every viewer does

- Car list with search, LOD picker, and the game's own options: paint, rims, interior, body kits.
- Part tree: untick a part or a material and it is neither drawn nor exported.
- Textures tab with preview and PNG export.
- Parts as separate files: every part, or just the one selected, centred on its own origin (wheel hub, steering column, hinge).
- Export of one car or of all of them. Every file written is **read back and compared** with the scene (triangles,
  indices, textures), and the result is shown.
- The same without a window, for scripts: `--shot` (picture + report), `--export-all`, `--ui-check`.

```
j2view --shot "D:\Juiced 2 - Hot Import Nights" "Nissan 350Z" 350z.png --pick "Wide body kit=1" --pick "Wheels=40"
j2view --export-all "D:\Juiced 2 - Hot Import Nights" D:\out glb
```

The 3D view is a neutral studio look, not a copy of any game's shaders.

## Inside

| Folder | Content |
|---|---|
| `common\` | the shared program: scene model, Direct3D 11 renderer, window, exporters, headless commands |
| `shared\` | `XMemLzx.cs`: Xbox 360 LZX decompression in plain C# (no Microsoft library needed) |
| `<game>\` | the decoder of the game's formats, a thin adapter, and notes on the formats |

[STANDARD.md](STANDARD.md) describes the window, the exports and the commands in full;
[PORTING.md](PORTING.md) explains how to add a game (two small classes over a decoder).
Format notes: [Juiced 2](juiced2/FORMAT.md), [TDU 1](tdu2/FORMAT_TDU1.md), [TDU 2](tdu2/FORMATO_TDU2.md),
[PGR](pgr/docs), [GT](gt/docs), [Blur](blur/docs), [Ferrari X360](ferrari_x360/NOTES_PORT.md), [Ferrari PS3](ferrari_ps3/NOTES_PORT.md), [FM1](fm1/forza_fm1_cab_reverse_engineering.md), [Enthusia](enthusia/NOTES.md).
Some older notes are in Italian.

## Credits and licence

GPL-3.0-or-later, see [LICENSE](LICENSE). The work builds on research by others: Nenkai (Gran Turismo formats,
[notices](gt/THIRD-PARTY-NOTICES.md)), Luigi Auriemma (QuickBMS scripts), and the ZModeler 2 filters for Juiced 2 and
Test Drive Unlimited, which were studied as a reference; none of their code is here.
Libraries: [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows) (MIT) and the packages listed in the projects.

Game names and trademarks belong to their owners. This is a fan project for research and preservation, not connected
to any publisher.
