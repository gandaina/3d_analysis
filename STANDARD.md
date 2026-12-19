# 3d_analysis - one family of car model viewers

Every game tool in this folder is the same program with a different decoder behind it: same D3D11 renderer and
shaders, same window, same buttons and shortcuts, same exports, same headless commands. The shared part is
`common\`; a game adds only a thin adapter (see `PORTING.md`).

Game data and old exports stay where they are (read-only). Nothing in this folder writes outside it except the
exports the user asks for and the settings file.

## Folder map

```
3d_analysis\
  README.md             presentation, build, list of the games
  STANDARD.md           this standard
  PORTING.md            how to put a game on the common base (for the next agents)
  3d_analysis.sln       common + the ported games
  common\               class library Analysis3D.Common (net9.0-windows, x64, WinForms, Vortice D3D11/D3DCompiler 3.8.3)
    Scene.cs              neutral scene model (Scene > SceneNode > ScenePart > SceneMesh, SceneMaterial, SceneTexture, Visibility)
    IGame.cs              IGame / ICar / CarEntry / CarOption / LodInfo / TextureEntry / IGameTextures
    CarSession.cs         an opened car as the shell keeps it (scene cache, LOD, options, search)
    Rendering\            Renderer (the one D3D11 engine), OrbitCamera, SceneGpu (scene -> GPU)
    Ui\                   ViewerForm (the window), ViewportControl, Theme (dark), Settings (ini)
    Export\               SceneExport (OBJ / FBX / glb / textures), PartsExport (parts as separate files), ReadBack, ExportAll, Writers\ (FbxBuilder, FbxFile, GltfBuilder, Tga)
    Headless\             ViewerApp (entry point, --ui-check, --export-all) and Shot (--shot)
  enthusia\             PORTED (reference port)
    enth\                 the Enthusia decoder (copied from ENTHUSIA\tools\enth, unchanged)
    enthview\             Program.cs + EnthusiaGame.cs + EnthusiaCar.cs = the viewer
    NOTES.md              Enthusia format notes (copy)
  juiced2\  tdu2\  pgr\  gt\  blur\  ferrari_x360\  ferrari_ps3\  fm1\
                        the other games, same shape: decoder, viewer, notes
  shared\               XMemLzx.cs, Xbox 360 LZX in C# (tdu2, blur, ferrari_x360)
  _check\               scratch output of the checks (shots, ui-check, exports, objcompare harness)
```

Build: `dotnet build 3d_analysis.sln` (x64). Output of a viewer: `<game>\<viewer>\bin\x64\Debug\net9.0-windows\`.

## The window (identical in every viewer)

Dark theme (the BLUR / Ferrari Studio colours), English text. Top to bottom: menu bar, toolbar, then the left
panel and the tabs, status bar at the bottom.

### File menu
| Item | Shortcut |
|---|---|
| Open game folder... | Ctrl+Shift+O |
| Open file... (only when the game opens single files; drag-drop of a file/folder works then too) | Ctrl+O |
| Export OBJ... | Ctrl+E |
| Export FBX... | Ctrl+F |
| Export glTF .glb... | Ctrl+B |
| Export the current LOD only (check item, default off = all LODs) | |
| Export parts as separate files > OBJ / FBX / glTF | |
| Export the selected part > OBJ / FBX / glTF (also: right click in the part tree) | |
| Export the car's textures... | |
| Save the previewed texture... | Ctrl+S |
| Export every car... (worker thread, progress in the status bar; the same command again = Stop) | |
| Exit | |

### View menu
| Item | Shortcut |
|---|---|
| Wireframe (drawn over the shaded model) | Ctrl+W |
| Textures (off = clay grey) | Ctrl+T |
| Texture alpha (off = everything opaque with the texture's colour) | Ctrl+Shift+A |
| Reflections (studio sky) | Ctrl+R |
| Smooth shading (off = flat, face normals) | |
| Vertex occlusion (only shown when the scene has vertex colours) | |
| Antialiasing > Off / 2x / 4x / 8x MSAA (default 4x; the GPU's best up to the choice) | |
| Frame all | F |
| Frame selected (the part / mesh selected in the tree) | S |

### Toolbar (always visible, same actions, states in sync with the menu)
`Open folder | OBJ  FBX  glb  Parts  All cars | Wire  Tex  Alpha  Refl  Smooth  AA | Frame`

### Left panel, top to bottom
1. group / set combo ("All groups" + the game's groups; hidden when the game has one group)
2. search box (matches the car name and the game's search text; Enter opens the first car)
3. car list (double click or Enter opens)
4. pickers: LOD first, then the car's option lists (paint, rim, interior...; colour swatches when the game gives them)
5. part tree with check boxes: parts, their meshes (material, triangles, alpha mode, texture). Unticked = not drawn
   and not exported. Ticks survive LOD and car changes where the part keys match (mesh ticks reset on a car change).

### Tabs
- **3D view** - left drag orbit, right/middle drag pan, wheel zoom, double click frame all.
- **Textures (N)** - the car's textures: Name, Size, Format, Info, State, Used by + preview; Ctrl+S saves the previewed one.
- **Game textures (N)** - only when the game provides a game-wide texture source; word filter + preview.

### Status bar
car and LOD | triangles shown of total (and the selected key) | last action / export result with its read-back
verdict | shortcut hint.

### Mouse and camera
One OrbitCamera everywhere: yaw 35, pitch 16 at start (front and the car's left side, by the +Z-front convention),
field of view 35, frame all on opening a car.

## Exports (identical in every viewer)

The user picks a folder; the car gets `<folder>\<car>\` with:

| Sub-folder | Content |
|---|---|
| `obj\` | `<car>_lod<N>.obj` + `.mtl` per LOD, PNG textures next to them |
| `fbx\` | `<car>.fbx` (binary 7.4, metres, Y up), TGA textures next to it |
| `gltf\` | `<car>.glb`, textures inside |
| `parts\obj, fbx, gltf\` | one file per shown part of the LOD on screen, about its own origin; `parts.txt` gives its place in the car (position, quaternion) |
| `textures\` | every decodable texture of the car as `<name>.png` (File > Export the car's textures) |

All LODs by default; "Export the current LOD only" writes just the LOD shown. Unticked parts/meshes are left out.
`<car>` = the adapter's `ICar.Name` with invalid file characters replaced by `_`.

**OBJ (rules tested with ZModeler 2.2.6, the user's modeller)**
- one file per LOD; `o` and `g` = part name; `usemtl` = `<part>_<material>` (unique: ZModeler names objects after
  the material);
- `f i/i/i`: ONE shared index per (position, uv, normal), welded within a part on the written text
  (`v` 5 decimals, `vt` 5, `vn` 4);
- `vt u (1 - v)` (v up); PNG (RGBA) next to the OBJ;
- MTL per material: a comment with the game material note, `# alpha: opaque|cutout X|blend|additive`, `Ka 0 0 0`,
  `Ks 0 0 0`, `Kd` (the material colour; 1 1 1 under a texture), `map_Kd <texture>.png`.

**FBX** - shared FbxBuilder/FbxFile: hierarchy `car > lod<N> > (nodes) > part > mesh`, mesh and material name
`<part>_<material>`, normals and UV per corner, TGA (32-bit, alpha kept) next to the FBX.

**glb** - shared GltfBuilder, same hierarchy, textures embedded as PNG; `alphaMode` per material: OPAQUE (RGB PNG),
MASK with `alphaCutoff` (RGBA PNG), BLEND (RGBA PNG; additive materials are exported as BLEND, glTF has no additive);
`metallicFactor` / `roughnessFactor` from the material hints; `doubleSided` true.

**Read-back after every export** (result in the status bar, in `--shot` reports and in export_all):
OBJ re-parsed (triangles = the scene's shown triangles, every face index inside v/vt/vn, mtllib present, every
usemtl defined, every map_Kd file present); FBX re-read with FbxFile (every polygon a triangle, indices in range,
triangles = scene, every texture file present); glb checked with GltfBuilder.Check (chunks, accessors, index range,
unit normals, min/max, node tree, PNG signatures, alphaMode values) and its triangle count against the scene.

**Export every car** - every car of the list as filtered (all cars when the filter leaves none), OBJ + FBX + glb,
default options (all LODs, first picker values, default visibility), each read back; `<out>\<car>\obj|fbx|gltf`,
`<out>\export_all.tsv` (one row per car) and `<out>\export_all.txt` (summary + problems). Cancellable between cars
and formats; a failing car is reported and the run goes on. Duplicate car names get ` (<group>)` appended.

## Headless commands (identical in every viewer)

They never show a dialog, never capture the screen, never save the settings. Exit code 0 = OK, 1 = problems,
2 = bad arguments. `<data folder>` goes through the game's folder resolution like File > Open game folder.

```
<viewer> --shot <data folder> <car search> <out.png> [--lod N] [--pick name=value]... [--size WxH] [--yaw D] [--pitch D]
         [--dist F] [--wire] [--flat] [--no-tex] [--no-alpha] [--no-env] [--no-occlusion] [--aa N] [--hide part,part]
         [--export <dir> [--format obj|fbx|glb|all]]
```
Renders off screen with the real renderer and writes `<out>.txt`: device, LOD, pickers, counts, every part and mesh
with its material (alpha mode, texture, colour, hints, game note). `--pick paint=3` takes a value index or a label
text; `--hide` takes part names or keys; `--export` writes `<dir>\<car>\obj|fbx|gltf|textures` exactly as the window
and adds the read-back lines. Car search: exact name first, then the first name / search text containing it.

```
<viewer> --ui-check <data folder> <report.txt> [car search]
```
Creates the real window off screen, checks menu/toolbar/panel order/clipping, opens the car, changes LOD and every
picker, unticks/reticks a part (and checks the tick survives a LOD change), selects and frames it, toggles every
toolbar button (menu in sync), runs File > Export OBJ / FBX / glb / textures and Export every car (listed cars) into
`<report dir>\ui_export\`, previews a texture, and saves `<report>.png` (3D view) and `<report>_textures.png` with
DrawToBitmap (the 3D view is rendered off screen into its place: a swap chain does not draw into DrawToBitmap).

```
<viewer> --export-all <data folder> <out dir> [obj|fbx|glb|all|parts] [car filter]
```
As File > Export every car, for the cars matching the filter. Exit 0 only when every car is OK.

## Settings

`%APPDATA%\3d_analysis\<tool>\settings.ini`, `key=value`: `DataFolder`, `ExportFolder`, `Group`, `CurrentLodOnly`,
`View.wire`, `View.tex`, `View.alpha`, `View.refl`, `View.smooth`, `View.occl`, `View.aa`. Saved on closing the window.

## Renderer

One D3D11 engine (`common\Rendering\Renderer.cs`, one HLSL source): Blinn-Phong + Schlick Fresnel against a
procedural studio sky with two soft boxes, metallic/roughness hints, filmic tone curve, premultiplied glass that keeps
its reflection, cut-outs with alpha to coverage under MSAA (clip otherwise), additive lamps, vertex occlusion,
"decal sheet over paint" textures, gradient background, floor with a soft contact shadow, wireframe over the model
with a depth bias, smooth/flat switch, MSAA off/2x/4x/8x, WARP fallback. Draw order: background, opaque + cut-out,
floor, blend (depth read), additive, wireframe. It is a preview look, not any game's shaders.

## Status (2026-12-18)

All nine viewers run on `common\`; `3d_analysis.sln` (19 projects) builds with 0 errors, 0 warnings, and
`--ui-check` gives 0 FAIL on every viewer. Exe path: `<game>\<viewer>\bin\x64\Release\net9.0-windows\`.
Per-game notes (data, mapping, axis proof, what was lost/gained, open points): `<game>\NOTES_PORT.md`.

| Viewer | Game | Decoder | Default data folder | Axes in the adapter (proof in NOTES_PORT) |
|---|---|---|---|---|
| enthusia\enthview | Enthusia (PS2) | enthusia\enth | E:\DEV\ENTHUSIA\out\vol | none (rear plate reads) |
| pgr\pgrview | PGR3 + PGR4 (X360), 203 cars | pgr\tools\pgr4 | E:\DEV\X360Ext | game Z negated (steering wheel side, 288 / Mini) |
| juiced2\j2view | Juiced 2 (PC), 91 cars | juiced2\j2dec | D:\Juiced 2 - Hot Import Nights | X negated (NISSAN badge) |
| tdu2\tdu2view | TDU1 (X360), 99 cars and bikes | tdu2\tdu2 | none: pick EuroZ's folder or the GoD .data folder | none (plate "TDU 505") |
| tdu2\tdu2view | TDU2 (X360), 111 cars | tdu2\tdu2 | E:\DEV\TDU_DEV\TDU2_DEV | none (plate "TDU2", "RS 6") |
| gt\gtview | GT5 + GT6 (PS3) | gt\src\GTFormats | E:\DEV\gt_dev | half turn about Y (RX-7 livery / plates) |
| blur\blurview | BLUR (X360), 81 cars | blur\blurdec | E:\DEV\X360Ext\Blur_Extracted | decoder mirrors X (plate "2GAT123") |
| ferrari_x360\ferrariview | TD Ferrari Racing Legends (X360), 52 cars + 52 cockpits | ferrari_x360\ferraridec | E:\DEV\FERRARI_DEV\Ferrari_Racing_Legends_Extracted\PakFiles\Vehicles | decoder mirrors Z ("FERRARI" lettering) |
| ferrari_ps3\ferrarips3view | Ferrari: The Race Experience (PS3), 34 cars | ferrari_ps3\ferrarips3dec | E:\DEV\FERRARI_DEV\PS3_Ferrari_Extracted\...\BURN | none (badges) |
| fm1\fm1view | Forza Motorsport 1 (Xbox), 234 cars + 269 wheels | fm1\fm1 | F:\Xenia\Games\FM1_Extracted\media\cabs | X negated (livery text) |

The old programs these viewers replace are not in the repository.
