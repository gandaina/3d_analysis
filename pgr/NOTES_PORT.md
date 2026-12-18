# PGR3 / PGR4 port onto the common base (stage 2, 2026-11-22)

`pgr\pgrview` (exe `pgrview.exe`) = Program.cs + `PgrGame` (IGame) + `PgrViewCar` (ICar) over the decoder
`pgr\tools\pgr4`. No window, renderer or exporter of its own. `common\` was NOT changed.

## Build / launch
```
dotnet build pgr\pgrview\pgrview.csproj -c Release
pgr\pgrview\bin\Release\net9.0-windows\pgrview.exe [data folder]
pgrview --shot E:\DEV\X360Ext Ferrari_288GTO out.png [--lod 1] [--pick "LOD 1=1"] ...
pgrview --ui-check E:\DEV\X360Ext report.txt Enzo
pgrview --export-all E:\DEV\X360Ext outdir all Ford_GT
```
Settings: `%APPDATA%\3d_analysis\pgrview\settings.ini` (ToolName `pgrview`, the new exe name; the old tool used
`%APPDATA%\pgr4view\folders.txt`, not read).

## Data folder
Any of: a folder of `.pak_hrd`, an extracted game (its `Game\Cars` is found), or a folder holding several extracted
games. Each car folder found (the folder, `Game\Cars`, every sub-folder and its `Game\Cars`; a recursive search only when
none of those has cars, like the old FindCarFolder) becomes a group labelled by its relative path without `\Game\Cars`.
Default: `E:\DEV\X360Ext` (holds `PGR3_Extracted` 80 cars and `PGR4_Extracted` 123 cars -> 203 cars, 2 groups), then
`F:\Xenia\Games` if it ever holds them. NOTE: the brief named `F:\Xenia\Games\PGR*_Extracted`; they are not there, the
data is in `E:\DEV\X360Ext` (also the old viewer's folders.txt). Ctrl+O / drag-drop of a `.pak_hrd` via
`OpenFileFilter` / `EntryForFile` (group = the extracted game when the file is in `<game>\Game\Cars`).

## Decisions (with proof)
- Axes: game data is +X = car's left, Y up, -Z = front (left-handed). The decoder's PgrScene.Build negates X (old
  exports: right-handed, front -Z). The adapter also turns that 180 deg about Y, so the net conversion is "game Z negated":
  front +Z, left +X (PORTING convention; default camera shows the front-left). Same handedness as the old exports, the
  shape is the old one turned round. Proof (`_check\pgr\shots`): steering wheel on the car's left for the Ferrari 288 GTO
  and the Callaway (`288_top.png`, `callaway_front.png`), on the car's right for the RHD Austin Mini Cooper S
  (`mini_dash.png`); a mirror would swap both. No readable plate text found (plates/badges are symmetric or runtime).
- Hierarchy = the old FBX / tree: `[wheel_FL.. | lamp_overlays >] part > meshes` (PgrFbx.GroupOf). Part name/key = the
  old object name (`body`, `tyre_FL`, `p28_1`), same in both LODs. Mesh = one game material of the part (draw records
  of the same material in a part merged), name = the material name of the names tables.
- Lamp overlays (PartNames.IsOverlay, PGR3 parts 0x28-0x2B): parts with HiddenByDefault under `lamp_overlays`: unticked,
  not drawn, not exported until ticked (old: `_lights.obj` / hidden node).
- Materials = old PgrDoc rules: main texture (P.MainSlot), else colour col1; type 4 glass = Blend (alpha 0.4 without
  texture); DXT5 texture with alpha (< 250) = Cutout 0.5; else Opaque. Roughness 0.2 / metallic 0 everywhere (the old
  renderer had gloss 1 on every item). Note = game material id, type, class, flags, slots, texture.
- LOD 1: picker `LOD 1` = "cleaned (winding + crease normals)" (default, what the old WINDOW showed: PgrScene.CleanLowLod)
  or "as stored in the game" (what the old EXPORTS wrote). One scene serves view and exports, so a default had to be
  chosen; triangle counts are identical either way. Parent/user may want the default flipped.
- Threading: Geo.Scale / Geo.Tail are decoder statics: PgrCar.Load + PgrScene.Build of both LODs run under one lock in
  the PgrViewCar constructor; nothing reads the statics later.
- Names tables: `pgr\tools\names` (found from the exe folder upwards; PGR_NAMES still wins). The viewer never writes a
  template (new `PgrCar.WriteNamesTemplate = false`); cars without a table keep the auto names.

## Decoder changes (pgr\tools\pgr4, CLI still works: obj / fbx / gltf checked on Enzo)
- `pgr4.csproj`: `InternalsVisibleTo pgrview`; compiles the common writers
  (`..\..\..\common\Export\Writers\*.cs`, linked read-only) instead of `..\shared\*.cs`; `PgrFbx.cs` / `Program.cs`
  use namespace `Analysis3D.Writers` instead of `Fbx`.
- `PgrCar.cs`: `NamesDir` is a settable static property (same default), new `WriteNamesTemplate` (default true = CLI as
  before); a missing table is simply skipped when templates are off.
- Now unused: `pgr\tools\pgr4view` (old viewer; it no longer builds against the changed decoder because it calls
  `Fbx.GltfBuilder.Check`) and `pgr\tools\shared` (old writers). Not deleted.

## Verification (2026-11-22)
- Build 0 errors 0 warnings.
- Shots `_check\pgr\shots`: Ferrari_288GTO (+ wire / flat / no-alpha / lod1 / lod1 raw / rear / top), Callaway, Audi_R8,
  PGR3 Enzo (+ no-tex); old exe shots for comparison in `_check\pgr\old` (same drawn 199 / textured 85 on the 288).
- `--ui-check` (288 GTO and Enzo): 0 FAIL; `_check\pgr\ui\uicheck.png`, `uicheck_textures.png`.
- Exports (`_check\pgr\exp`): OBJ/FBX/glb read back OK. Face counts per object equal to the old OBJ
  (`E:\DEV\PGR4DEV\out`) for 288 GTO, Callaway, R8, both LODs (86729/21073, 70761/16163, 66010/14687); Enzo (PGR3) equal
  to the CLI OBJ main files (117154/24098; its `_lights` 1766/430 are the hidden overlay parts).
- `--export-all ... Ford_GT`: 2/2 OK (the PGR3 and PGR4 Ford_GT, second folder `Ford_GT (PGR4_Extracted)`).

## Open points
- Names tables are per car NAME: Ford_GT, Joss_Supercar, Ultima_GTR exist in both games and share one table, generated
  from one game; applied to the other it renames by material id (Ford_GT: "renamed 74 materials"), so that game's
  material names can be wrong. Same as the old tool; needs per-game tables or a check.
- Lost: the old `PGR_CARS` variable and the folders.txt list (replaced by the data folder + groups); a car file as the
  command-line argument (common takes a folder; Ctrl+O / drag-drop still open a file); the old separate "Export all
  textures (TGA)" (common exports PNG textures); old OBJ texture/normal-map extras (`map_d`, `map_bump`, `d 0.4`).
- Scale is from the header bounding box per car (default 288 GTO scale when none fits, flagged in the report).
- glTF lamp overlays keep the old opaque/cutout look when ticked (game: additive); not changed to avoid guessing.
