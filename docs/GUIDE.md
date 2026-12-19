# User guide

([Versione italiana](GUIDA.md)) How to open a car, change it and export it. The window is the same for every game; the full list of
menus and commands is in [STANDARD.md](../STANDARD.md).

![The window](img/tdu2view.jpg)

## 1. Start

1. Download the [latest release](https://github.com/gandaina/3d_analysis/releases/latest) and unzip it. You need Windows 10/11 x64 and the
   [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0).
2. Start the `.exe` in the folder of your game.
3. **File > Open game folder** and pick the folder in this table. The viewer remembers it, and only reads from it.

| Game | Program | Folder to pick |
|---|---|---|
| Juiced 2 (PC) | `j2view` | the installed game, with `Juiced2_HIN.exe`, `scripts.jfs` and `cars\` |
| Test Drive Unlimited | `tdu2view` | the extracted folder with `EuroZ\Bnk`, or the `<id>.data` folder of the Games on Demand package |
| Test Drive Unlimited 2 | `tdu2view` | the folder with `bigfile0..2.map` and `.big` |
| PGR 3 / 4 | `pgrview` | the extracted game, or a folder of `.pak_hrd` files |
| Gran Turismo 5 / 6 | `gtview` | the extracted `GT5_VOL` or `GT6_VOL`, or the folder that holds both |
| Blur | `blurview` | the extracted game that holds `cache\root.pak` |
| Test Drive: Ferrari Racing Legends | `ferrariview` | `PakFiles\Vehicles` of the extracted game |
| Ferrari: The Race Experience | `ferrarips3view` | `PS3_GAME\USRDIR\FER\PS3\BURN` (`CDFILES.DAT`, `ARCHIVE0.AR`) |
| Forza Motorsport | `fm1view` | `media\cabs` of the extracted game |
| Enthusia | `enthview` | the extracted volume that holds `cars_A` and `cars_B` |

"Extracted" means that the files must already be out of the disc image or of the game's volume: the viewers do not do that step.

## 2. Open and look

- **Find a car**: type in the search box, double click the name. The box above the list picks a group.
- **Move**: left drag turns, right drag moves, the wheel zooms. `F` frames everything, `S` the selected part.
- **Change it**: the lists on the left (paint, rims, kits...) are the game's own options, so they differ from game to game.
- **Hide a part**: untick it in the tree. What is not ticked is not exported either.
- **Toolbar**: `Wire` wireframe, `Tex` textures, `Alpha` transparency, `Refl` reflections, `Smooth` shading, `AA` smooth edges.

## 3. Export

| You want | Do this | You get, in `<folder>\<car>\` |
|---|---|---|
| the whole car | `OBJ`, `FBX` or `glb` in the toolbar | `obj\`, `fbx\` or `gltf\` |
| one part | right click it in the tree > **Export this part** | `parts\obj`, `parts\fbx` or `parts\gltf` |
| every part in its own file | **Parts > Every part** | the same, one file each, and `parts.txt` |
| the textures | **File > Export the car's textures** | `textures\*.png` |
| every car | **All cars** (press it again to stop) | one folder per car and `export_all.txt` |

**Which format**: glb holds everything in one file (Blender, engines, web); FBX has its textures next to it; OBJ is the simplest and
follows the rules of ZModeler 2. Units are metres, Y up.

**Separate parts** sit on their own origin when the game gives them one: a wheel on its hub, a steering wheel straight on its column, a
door on its hinge. Otherwise the origin is the middle of the base. `parts.txt` says where each goes in the car (position, quaternion).

After each export the viewer reads the files back and compares them with the model. The status bar says `OK` or what is wrong.

## 4. Your game

Options, groups, parts and known limits differ from game to game: **[every program, one by one](GAMES.md)**. Read yours before asking why a
car has no wheels (Forza and Gran Turismo keep them apart) or where the seats are (Juiced 2 has them in the *Shared* groups).

## 5. Without the window

```
j2view --shot "D:\Juiced 2 - Hot Import Nights" MINI mini.png --pick "Seats=5" --pick "Steering wheel=3"
j2view --export-all "D:\Juiced 2 - Hot Import Nights" D:\out glb MINI
j2view --export-all "D:\Juiced 2 - Hot Import Nights" D:\out parts "steering"
```

The last word filters by name. `--shot` also writes a `.txt` with every part, material and texture.

## If something is wrong

| What you see | Reason |
|---|---|
| a message that starts with "No ..." when opening | it is not the folder of the table, or the game is not extracted |
| the program does not start | the .NET 9 **Desktop** Runtime (x64) is missing |
| a part looks missing | see whether it is ticked: broken lamps, x-ray parts and the like are off at the start |
| textures look flat compared with the game | the 3D view is a neutral studio look, not the game's shaders |

Anything else: open an [issue](https://github.com/gandaina/3d_analysis/issues) with the game, the car, the options chosen and a picture.
