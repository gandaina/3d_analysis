# Porting a game onto the common base

Read `STANDARD.md` first (the standard the result must follow). A port is: copy the game's decoder into its folder
(already done for the stage-2 games), add a thin viewer project with `Program.cs` + an adapter that implements
`IGame` and `ICar`, and delete nothing of the shell's behaviour. The common code then gives the window, the renderer,
every export with read-back, and the three headless commands for free.

Template: `enthusia\enthview` (four files: `enthview.csproj`, `Program.cs`, `EnthusiaGame.cs`, `EnthusiaCar.cs`).

## 1. The interfaces (common\IGame.cs)

### IGame - the game

| Member | Must return |
|---|---|
| `ToolName` | short tool name, e.g. `"tdu2view"`: settings folder `%APPDATA%\3d_analysis\<ToolName>`, glTF generator. Keep the old exe name. |
| `WindowTitle` | e.g. `"TDU2 Viewer (Xbox 360)"`. The shell appends ` - <car>` when a car is open. |
| `DataFolderHint` | text of the folder dialog: which folder to pick. |
| `DefaultDataFolder` | folder used when the settings have none (may not exist), or null. |
| `ResolveDataFolder(picked, out message)` | the folder the game reads from (it may be a parent/sub folder of what the user picked: accept the obvious ones), or null + a message saying what is missing. Called for the window, `--shot`, `--ui-check`, `--export-all`. |
| `ListCars(dataFolder)` | every car, in list order: `CarEntry(Id, Name, Group, SearchText)`. `Id` is opaque to the shell (path, code...) and comes back in `OpenCar`. `Name` is what the list shows. `Group` fills the group combo (hidden when all cars share one group; use "" when the game has no groups). `SearchText` = extra words the search box matches (codes, make, model). |
| `OpenCar(dataFolder, entry)` | a new `ICar`. Throw with a clear message when the car cannot be read (the shell shows it). |
| `OpenFileFilter` (optional) | OpenFileDialog filter for File > Open file and drag-drop; leave the default (null) when the game has no single files. |
| `EntryForFile(path)` (optional) | a `CarEntry` for a file/folder the user opened or dropped, or null. |
| `GameTextures(dataFolder)` (optional) | an `IGameTextures` for the "Game textures" tab (TDU2: every texture of the game index), or null = no tab. |

### ICar - an opened car

| Member | Must return |
|---|---|
| `Name` | file-safe car name: export folder `<out>\<Name>\` and files `<Name>_lod0.obj`, `<Name>.fbx`... Keep it unique within the game (export-all appends the group on duplicates). |
| `Lods` | the LODs that exist, best first, never empty: `LodInfo(Index, Label)`. `Index` is what `BuildScene` takes and what the exports call `lod<Index>`. GT: LOD levels of the open file; PGR: 0/1; Enthusia: slots N*16..N*16+14. |
| `Options` | the pickers besides LOD (`CarOption { Name, Values (OptionValue(Label, Swatch?)), Index }`), empty when none. Paint, rim, interior, GT switches, PGR "lamp overlays"... A paint entry may carry a colour swatch. |
| `SetOption(option, value)` | apply it: retint, re-decode, or re-open the car inside the adapter (TDU2 rim/interior re-open). Update `Options[option].Index`. The shell then drops its scene cache and calls `BuildScene` again. |
| `BuildScene(lod)` | the neutral scene of that LOD with the current options (section 2). The shell caches it until an option changes; cache inside the adapter too if decoding is slow. Return NEW `SceneTexture` objects when an option changes their pixels (the GPU cache is by reference). |
| `Textures` | the car's textures for the Textures tab and "Export the car's textures": `TextureEntry { Name, Width, Height, Format, Info, State, UsedBy, Pixels }`. `Pixels` is lazy (RGBA8, top row first, null = not decodable). `Info` = game detail (TBP/CLUT, file, sampler). |
| `Report(lod)` (optional) | extra lines for the `--shot` report (decoder notes, dropped batches...). |
| `Dispose()` | close files. |

Threading: everything runs on the UI thread, except "Export every car", which opens its own `ICar` per car on a
worker thread. So no static mutable state in the decoder that two cars could share (PGR's `Geo.Scale` is a mutable
static set per car: make it per car, or lock around `OpenCar`/`BuildScene` in the adapter).

## 2. The neutral scene (common\Scene.cs)

```
Scene { Lod, Root: SceneNode }
SceneNode { Name, Children: SceneNode[], Parts: ScenePart[] }        grouping only (GT model/group, PGR wheel_FL, TDU path)
ScenePart { Name, Key, Meshes: SceneMesh[], HiddenByDefault }         a tree entry with a check box, one OBJ object
SceneMesh { Name, Positions, Normals, Uvs?, Colors?, Indices, Material, HiddenByDefault }   one material, triangle list
SceneMaterial { Name, BaseColor, Texture?, Alpha, AlphaCutoff, Metallic, Roughness, TextureOverColor, Note }
SceneTexture { Name, Width, Height, Rgba }
```
The exporters write `car > lod<N> > (Root's children and parts)`; `Root` itself is not a node.

### Conventions (the adapter converts, the common code never does)
- **Units**: metres. If the game's units are not metres and the scale is known, scale in the adapter; if it is not
  known, keep the game's units and say so in a comment (Enthusia: game units, the Odyssey is 2.06 x 1.64 x 4.96).
- **Axes**: Y up, right-handed. Car front towards +Z when the game allows it (then the car's left is +X and the
  default camera shows the front-left). Mirror (negate one axis AND reverse the winding) only when the source is
  left-handed, and prove it: a plate or badge text must read correctly in a `--shot` close-up. Write the decision
  and the proof in a comment of the adapter. As ported: PGR = game Z negated (old tool negated X, plus a half turn);
  BLUR decoder mirrors X; Ferrari X360 decoder mirrors Z; Ferrari PS3, TDU2, Enthusia need nothing; GT = half turn
  about Y (no mirror); FM1 = X negated (old tool negated Z, front -Z). Details in each `<game>\NOTES_PORT.md`.
- **UV**: image space, u right, **v down**: (0,0) = first pixel of the first row of `Rgba`. The OBJ writer writes
  `1 - v`, the FBX/glTF builders get "v up" from the exporter. Do not flip in the adapter unless the source is v up.
- **Winding**: counter-clockwise front faces when the source tells; renderer and exports are two-sided anyway.
- **Normals**: unit, outward. Give face normals when the source has none (the renderer can also go flat).
- **Indices**: triangle list, 3 per triangle, inside `Positions`. Weld vertices with a BIT-EXACT key if you weld:
  `Vector3` equality merges -0 and +0, the OBJ text does not, and the OBJ would differ from the old export.
- **Colors** (optional): per-vertex RGBA used as baked occlusion (GT colorSet1, TDU vertex colour): rgb multiplies
  the colour, softened (lerp 0.8), switch View > Vertex occlusion. Null when the game has none (PGR, Enthusia).

### Materials
| Field | Meaning |
|---|---|
| `Name` | the game material name, unique within the car (exports use `<part>_<Name>`). |
| `BaseColor` | multiplies the texture (glTF baseColorFactor); without a texture it is the colour. White under a texture that already carries its colour. Alpha < 1 makes a Blend material see-through without texture alpha (glass without a map). |
| `Texture` | the diffuse texture, or null. Share one `SceneTexture` between materials that use the same pixels. |
| `Alpha` | `Opaque`, `Cutout` (alpha test against `AlphaCutoff`; alpha to coverage under MSAA), `Blend` (glass, decals: premultiplied, keeps its reflection), `Additive` (lamps, glows; exported as BLEND). |
| `AlphaCutoff` | Cutout reference 0..1 (GT: GREATER ref/255; TDU 0.4; PGR 0.5). |
| `Metallic`, `Roughness` | preview hints, also written to the glb. Clear-coated body ~ 0 / 0.2, chrome 1 / 0.1, glass 0 / 0.1-0.25, rubber 0 / 0.85, plain plastic 0 / 0.6. Old "gloss" g of renderer A maps roughly to roughness = 1 - 0.8 g. |
| `TextureOverColor` | decal sheet over paint (GT/TDU rule of renderer A): the texture is laid OVER BaseColor by its alpha instead of multiplying it (opaque materials). The exports cannot express this and write the texture as it is. |
| `Note` | free text about the game material (MTL comment, `--shot` report). |

### Names and keys
- `ScenePart.Name`: written to the exports (OBJ `o`/`g`, FBX/glb node). Keep the names the old tool exported.
- `ScenePart.Key`: visibility key; the SAME for "the same part" in other LODs and cars (Enthusia: `body` for
  `lod0_body`), so ticks survive LOD and car changes. Defaults to Name. Must be unique within a scene.
- Mesh key = `<part key>:<mesh name>` (mesh ticks are reset on a car change).
- `SceneTexture.Name`: the file name without extension (`t05_paint` -> `t05_paint.png` / `.tga`). Within one
  export the same Name must mean the same pixels: give variants their own name (`_paint`, `_opaque`...).
- Default-hidden things (TDU caustics, GT helper/shadow shapes, PGR lamp overlays): `HiddenByDefault = true` on the
  part or mesh. They are then unticked in the tree, not drawn and not exported until the user ticks them.

## 3. Checklist for one game

1. Read the game's old MainForm / CarDoc (or StudioForm) and decoder entry points in its copied folder; list the
   pickers, LODs, default-hidden rules, material rules and axis handling (with file:line).
2. Create `<game>\<viewer>\<viewer>.csproj` like `enthusia\enthview\enthview.csproj`: WinExe, net9.0-windows, x64,
   `AssemblyName` = the old exe name, references to the decoder project and `..\..\common\common.csproj`.
   If the decoder project is not a separate library (BLUR, Ferrari: decoder and viewer in one project), make a
   decoder library project in the game folder that compiles the decoder files only (`<Compile Include=...>`), and
   leave the copied original project untouched as the reference.
3. Remove from the new viewer anything the common base provides: its Renderer/CarRenderer, OrbitCamera, MainForm,
   Shot, exporters and the private copies of FbxBuilder/FbxFile/GltfBuilder/Tga. Keep only decoding.
4. `Program.cs`: `[STAThread] static int Main(string[] args) => Analysis3D.ViewerApp.Run(new MyGame(), args);`
5. Implement `IGame` and `ICar` (sections 1 and 2). Port the old tool's material rules into `SceneMaterial`
   exactly (alpha mode, colour, which texture), and its default-hidden rules into `HiddenByDefault`.
6. Add the projects to the solution: `dotnet sln 3d_analysis.sln add --solution-folder <game> <decoder>.csproj <viewer>.csproj`.
7. Build the whole solution with 0 errors (all games, not only yours).
8. Test (section 5) and compare with the old tool's output.
9. Update the status table in STANDARD.md and the list in README.md and add a line to the change log below if you touched `common\`.

## 4. common\ is shared: rules for changing it

Several agents port games at the same time on the same `common\`. Changing it carelessly breaks the others.

- **Prefer the adapter.** Anything game-specific stays in the game folder. If an existing member can express it
  (a picker, a part key, HiddenByDefault, a material field, a TextureEntry.Info), use it.
- **Add, never change.** New capability = a new OPTIONAL member with a default that keeps today's behaviour:
  - interfaces: a default interface member (`IReadOnlyList<string> Report(int lod) => Array.Empty<string>();`
    is the model), never a new abstract member;
  - scene/material: a new `init` property whose default keeps the current look and export;
  - renderer: a new flag bit / mode used only when a material asks for it; never retune the shared lighting
    constants for one game (all games' shots would change);
  - exporters: never change file names, layout, OBJ rules or the read-back for one game.
- **Never rename or remove** a public member, enum value, command-line option, settings key or menu item.
- **Small, separate edits.** Re-read the file right before editing it (another agent may have changed it), edit
  only the lines you need, keep each change self-contained.
- **Prove nothing broke:** after any change to `common\`, build the WHOLE solution and rerun the Enthusia checks
  (section 5 commands on the Odyssey: shot, ui-check, export, export-all on `vol_test`) and compare with
  `_check\` of the reference port; the plate must still read "ODYSSEY Absolute".
- **Write it down:** one line per change in the change log at the end of this file (date, game, what, why).

## 5. How to test (look at your own output)

Only offscreen output: never capture the screen, never simulate mouse or keyboard. Put scratch output under
`_check\<game>\`.

```
V=<viewer exe>  D=<data folder>
$V --shot $D "<car>" _check/<game>/car.png                      look at the PNG: body painted, glass dark, wheels, decals
$V --shot $D "<car>" _check/<game>/rear.png --yaw 180 --pitch 4 --dist <near>   a plate / badge must READ correctly (handedness)
$V --shot $D "<car>" _check/<game>/wire.png --wire              also --flat, --no-alpha, --no-tex, --pick <option>=<n>, --lod N, --hide part
$V --shot $D "<car>" _check/<game>/exp.png --export _check/<game>/export     every format read back OK in exp.txt
$V --ui-check $D _check/<game>/uicheck.txt "<car>"              0 FAIL; look at uicheck.png and uicheck_textures.png
$V --export-all <small test folder> _check/<game>/all            export_all.txt: "with problems 0"
```
Compare with the old tool: its shots, and the geometry it exported (same triangle and vertex counts per part; the
harness `_check\objcompare` prints per-object v/vt/vn/f/material counts of two OBJ files:
`objcompare.exe <old.obj> <new.obj>`).

## 6. Reference port: Enthusia

Adapter decisions (`enthusia\enthview\EnthusiaCar.cs`):
- groups: `Set A (race models, 4 LODs)` / `Set B (showroom models)` from `cars_A` / `cars_B`; a car = a folder with `000.pc`;
- LOD N = slots N*16 .. N*16+14 (the shadow slot 15 left out, as the enth export); label shows the triangle count;
- picker `Paint` = the colour file entries (`PcModel.ReadPaints`) with swatches; changing it sets `PcModel.Paint`
  and rebuilds the materials (paint layer 0 textures are retinted: texture x colour / 0x80);
- parts = `PcModel.BuildMeshes` parts (`lod0_body`, `lod0_wheel_FL`, ...), key without the `lodN_` prefix;
  meshes = material groups in first-use order, corners in `Tri.Ord` order, bit-exact weld;
- materials (old CarDoc.Look): w28 bit 0x1000 off or paint layer 0 = Opaque (MaterialImage forces alpha 255: the
  texture alpha is a reflection mask there); ALPHA register 0x48 = Additive; other blending = Blend; paint layer 0
  without texture = body colour; TBP 3FFF (runtime texture) = flat grey 0.7; texture names `t<NN>[_paint|_opaque]`;
- axes: right-handed, Y up, front +Z, +X = car's left, NOT mirrored (no conversion); units = game units;
- the OBJ no longer goes through `PcModel.WriteObj` but through the common OBJ writer; the geometry is the same:
  per part the same v/vt/vn/f counts and materials as `ENTHUSIA\out\models_all\cars_A\1474_ODYSSEY Absolute\obj`
  (all 4 LODs, `_check\export\objcompare_odyssey.txt`) and the same sorted `v`/`vt` lines as a fresh
  `enth pcobj` of LOD 0. Differences: file names `<car>_lod<N>.obj` (was `lod<N>.obj`), faces grouped by material
  inside a part, `Kd` with 3 decimals, an `# alpha:` comment line.

## Change log of common\

- 2026-11-22 (stage 1, Enthusia): first version.
- 2026-11-22 (TDU2): optional `TextureEntry.PixelSize` (size known only after `Pixels`, for the 25,984 game
  textures); Preview / SavePreviewed use it; UiCheck previews the first Game textures row when that tab exists.
- 2026-11-22 (merge, for GT): pickers live in a scrolling host of at most 7 rows (GT has ~20 switches that pushed the
  part tree off the window); label column 110 px with the full name as tooltip. UiCheck: a ticked part missing from
  the second LOD is reported as `skip`, not FAIL (GT: hq body with one level -> LOD 1 is the race body file).
- PGR, BLUR, Ferrari X360, Ferrari PS3, FM1: no change to common.
- 2026-12-18 (Juiced 2, TDU1): UiCheck unticks the first part that is shown (`Visibility.IsShown`), not simply the first one: a part
  hidden by default (PGR overlays, broken lamps) gave a false FAIL. The time allowed for
  "Export every car" in UiCheck is 600 s, was 120 (FM1 with 231 cars needs about 110 on its own). All viewers rechecked: 0 FAIL.
- 2026-12-19 (Juiced 2): parts as separate files (`Export\PartsExport.cs`): File menu, toolbar "Parts", right click in the part tree,
  `--export-all ... parts`. Optional `ScenePart.Frame` / `SceneNode.Frame` (own axes and origin) and `SceneNode.Piece` (a group that is one
  thing: a wheel). Without them a part keeps the car's origin, or gets the middle of its base when that is more than 10 cm away.
