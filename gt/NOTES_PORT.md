# GT5 / GT6 port to the common base (gtview)

2026-11-22. `gt\gtview` (exe `gtview.exe`) = Program.cs + the adapter (GtGame, GtCar, GtModel) over the decoder
`gt\src\GTFormats`. No game window, renderer or exporter: everything else is `common\`.

- Build: `dotnet build gt\gtview -c Release` -> `gt\gtview\bin\Release\net9.0-windows\gtview.exe`.
- Not in the build: `gt\src\GTViewer` (old viewer, left in place) and GTFormats' own writer copies
  `gt\src\GTFormats\Fbx\` (FbxBuilder, FbxFile, GltfBuilder, Tga): still compiled inside GTFormats.dll, but gtview
  never calls them (exports are common's). Deleting them is the parent's call.
- No change to `common\`.

## Data folder

`F:\GT_DEV` (the old default) does not exist on this PC; the volumes are in `E:\DEV\gt_dev\GT5_VOL` and
`GT6_VOL` (read only). The data folder may be a volume (holds `car`), a folder inside one (car, car\hq,
car\0001\0012...: the volume above is taken), or a folder holding volumes (`E:\DEV\gt_dev`, `F:\GT_DEV`: both
games listed). Default = the first of F:\GT_DEV, E:\DEV\gt_dev that holds a volume.

The GT6 spec database is decrypted by GTFormats into `%LOCALAPPDATA%\GTViewer\specdb` on first use (decoder
behaviour kept); the cache of the old viewer already exists there, so nothing is written.

## Car list (old File > Open game folder, Ctrl+G)

CarCatalog.Scan / ScanParts as the old CarListPanel. Groups:

| Group | What | Old place |
|---|---|---|
| `GT5 cars` / `GT6 cars` | CarCatalog cars, sorted by name, unnamed last | Cars tab |
| `GT5 wheels` / `GT6 wheels` | GT6 carparts `he*` aftermarket wheels, GT5 `wheel\hq\CODE.NN` rim variants | Wheels tab |
| `GT6 wing parts` | carparts `we/wm/wp/ws` | Wing parts tab |
| `files` | File > Open file / drag-drop | Ctrl+O |

A car's own wheels are inside the car (below), not repeated in the wheels group. Search text = name + model code
(GT5 `00010007`, GT6 `00010105`) + database label + game, so `--shot <data> 00010105 ...` finds a car by code.
`CarEntry.Id` carries the entry's files (GtSpec.Encode), so any entry opens without the list (export worker).

## Car -> LODs and pickers (the mapping)

A car is several MDL3 files: hq body, race body, cockpit (interior), wheel hq / wheel race (GT6) or wheel (GT5
`wheel\hq\CODE`); exactly the files of the old "Export the whole car" (ObjExport.WriteCar: GT5 CODE.NN rims left
out, files without shapes skipped, e.g. the GT5 standard-car interior: "the cockpit is in the hq body").

**LOD index = file * 10 + level** (`GtCar.LodStride`): hq body lod0-9, race body lod10-19, cockpit lod20, wheel
hq lod30, wheel race lod40 (for a wing part / aftermarket wheel: hq 0, race 10). Labels say it:
`hq body LOD0 (most detail)`, `race body LOD3`, `cockpit LOD0`, `wheel hq LOD0`. The LOD levels of a file are the old
viewer's (max of op8 LOD branches and GT5 packed levels; ViewerDocument.cs:41-44). Each scene's top node is named
`<file>_lod<level>` (hq_lod0, race_lod3...), so the FBX/glb hierarchy is `car > lod13 > race_lod3 > models > groups >
parts`.

Why: the standard export writes every LOD, so one Export OBJ/FBX/glb (and Export every car) writes the whole car =
the old "whole car" export (hq, race, cockpit, wheels, all levels); the view shows one file at a time, as the old
viewer did. Wheels are single wheels at the origin (box -0.29..0 in X for the 458), so they cannot be merged into the
body scene. "Export the current LOD only" = the old "export visible" (one file, one level).

Pickers (`CarOption`), all files together:
- `Paint colour` (GT6, swatches): the database colours (VARIATION.ColorChip), MainColor first, applied to every file
  with `_CLR_VARI_` materials (old ViewerDocument.LoadPaints / SetPaint; old `--paint N`).
- one picker per switch name (op5 state switches, op54 GT6 custom parts) over every file that has it (hq and race
  share them); `[hq body]` etc. when only some files have it. Names put the words first: `rear wing (custom_c0)`,
  `DAYTIME / NIGHT / (nothing) (switch 7)`. Branch labels and defaults are Mdl3Scene's (DAYTIME first). Old
  `--set <selector id>=<branch>` -> `--pick "<name words>=<branch>"`.

## Visibility, parts, materials

- Tree: model > Maya groups > shape; one ScenePart per shape drawn (old tree). Only shapes drawn in the current switch
  state at that level are in the scene (old VisibleShapes).
- Hidden by default (unticked, not exported unless ticked): helper/menu/occlusion/FIXn models and the
  "(not drawn by any model)" node (Mdl3Scene.DefaultOn), shadow shapes (IsShadowShape) - ViewerDocument.cs:36-39.
- Part key = model/groups/shape name without the `.sN` index (`#k` when repeated); Name keeps the index (OBJ `o` =
  old `o`). Ticks carry over levels of one file (MX-5 hq LOD0 -> LOD1 OK) and over hq/race where the Maya names
  match.
- Material: Mdl3TextureSet.Look (texture + colour); opaque/cutout with a texture = TextureOverColor (old shader:
  lerp(colour, tex, tex.a)); blend/additive = texture's own colour and alpha. Blend mode from the RSX render state,
  only with a texture: SRC_ALPHA/ONE additive, alpha blend, alpha test GREATER ref -> Cutout at ref/255
  (ViewerDocument.Mode). Metallic/Roughness are preview hints only (paint 0.2, glass 0.15, additive 1, else 0.5); the
  old viewer had one clear-coat look for everything.
- Vertex colours: colorSet1 (GT6 baked occlusion) -> SceneMesh.Colors (View > Vertex occlusion).
- Texture names: `<file key>_<image>_<short name>` (hq_066_FrontWindw_shade_256_256_dxt5), unique per car export.

## Handedness (evidence)

The MDL3 positions are right-handed, Y up, metres, **car front towards -Z**. Evidence (offscreen `--shot`):
- with the file's axes unchanged, the FALKEN RX-7 livery ("TEIN", "VIGOR") reads correctly; negating X mirrors it;
- after the conversion, GT6 RX-7 Spirit R rear view (`--yaw 180 --pitch 4 --dist 4.5`): badges "RX-7", "mazda" and the
  plate "RX-7" read correctly (`_check\gt\final\gt6_spirit_rear.png`); GT5 RX-7 front plate "RX-7" reads correctly
  (`gt5_rx7_front.png`);
- unchanged axes + the common default camera (yaw 35 = front and left side for front +Z) showed the rear: front = -Z;
- steering wheel: JDM RX-7 Spirit R (right-hand drive) seen from the front with the glass hidden: the wheel is on the
  car's right (`_check\gt\spirit_steer.png`), also in the cockpit file;
- old GTViewer `--yaw 215` renders the same view as gtview `--yaw 35` (half turn).
Conversion (GtModel.Axis): (x, y, z) -> (-x, y, -z), a half turn about Y, no mirror, winding unchanged. Units: metres
(RX-7 FD box 1.91 x 1.26 x 4.29).

## Checks done (2026-11-22, scratch `_check\gt\`)

- Build: 0 errors, 0 warnings (gtview).
- Shots (`final\`): GT6 RX-7 Spirit R (paint + rear wing + bonnet picks, cockpit LOD20, rear badges), GT6 MX-5 NA LOD2,
  GT6 FALKEN RX-7 wire / flat / no-alpha / no-tex, GT5 Ferrari 458 (body, cockpit LOD20; race LOD14 = `f458_lod14.png`),
  GT5 RX-7, GT6 aftermarket wheel he012 and wing part wp001, both games from `E:\DEV\gt_dev`.
  Same triangles as the old GTViewer `--shot` (Spirit R paint 4 + sets: 248251 = 248251; GT6 interior 90006 = 90006;
  GT5 458 race LOD4 12182 = 12182, including the same broken triangles at that level: decoder, not port).
- `--ui-check` GT6 `Mazda MX-5 (NA) '89`: 0 FAIL (`ui_mx5\uicheck.png`, `_textures.png`).
  `--ui-check` on a car whose LOD list goes from a 1-level hq body to the race body (RX-7 Spirit R, Ferrari 458) gives
  1 FAIL "tick of <first part> kept on race body LOD0": that part does not exist in the race body file (GT6 unnamed
  body shapes, GT5 hq interior). Expected with the file*10+level mapping; not a port defect.
- Export MX-5 NA (OBJ/FBX/glb + textures): read back OK, 328832 triangles each; per LOD the OBJ face counts equal the
  old `--obj-car` export exactly (hq 89149/48068/15420, race the same, cockpit 10970, wheels 10980/1608); per object
  only vertex counts drop (common welds) and usemtl names change (`<part>_<material>`).
- `--export-all` GT6 filter "MX-5": 22/22 OK; GT5 filter "Ferrari 458": 14/14 OK.

## Lost / changed vs the old viewer

- Layout: common shell (list top-left, pickers, tree) instead of the tree on top / car list in a bottom panel.
- Car list columns (code, year, files) and the spec-database dealer sheet: the sheet is gone; name/code/label/year
  go to the report and the search; the thumbnail is the first row of the Textures tab (`thumbnail_<label>`).
- Texture browser: channel views (R/G/B/A, alpha over checker...) are gone; the common Textures tab shows the image.
- Textures-off mode: the old soft colour per material is the common no-texture look.
- `--shot <file>`, `--ui-shot`, `--tex-shot`, `--only`, `--obj-lods`: replaced by the common headless options
  (`--hide`, `--export`, `--lod`, `--pick`).
- Gained: both games in one list, the GT5 rim variants / GT6 wheels / wing parts in the same list, whole-car export
  in every format, export every car.

## Open points

- GT cars have many switch pickers (up to ~20, e.g. the four "BODY / (nothing)" switches the old viewer also showed);
  at the default window height they push the part tree low in the left panel (common layout).
- File > Open file / drag-drop (EntryForFile, MDL3 or TXS3 by magic) is not exercised by the headless checks.
- GT6 premium glass draws opaque (render state not blending), as in the old viewer.
