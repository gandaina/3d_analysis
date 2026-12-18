# Ferrari Racing Legends (Xbox 360) on the common base - port notes (2026-11-22)

The old tool (FerrariStudio) and its data are "Test Drive: Ferrari Racing Legends" (Xbox 360), not "Ferrari
Challenge": the window title says Racing Legends.

## Layout
- `src\FerrariStudio\` - the copied original project, still building on its own (reference). Old window, renderer and
  exporters moved to `src\FerrariStudio\_old\` (MainForm, Program, Rendering\*, Shared\CarExport, Shared\CarPreview);
  the old `CarGeometry.ExportObj` became the extension `_old\Shared\CarGeometryObj.cs`.
- `ferraridec\ferraridec.csproj` - decoder library: FerrariCar.cs, Formats\* (Bff + xcompress64.dll, BffNames, Bmt,
  Meb), Shared\Model/Dxt/XdsTexture/XenosTiling. UseWindowsForms only for System.Drawing (PNG cache).
  Decoder edit: only `ExportObj` removed from `CarGeometry`.
- `ferrariview\` - `ferrariview.exe`: Program.cs (`--info`, then `ViewerApp.Run`), FerrariGame.cs, FerrariCarAdapter.cs.

## Launch
```
ferrari_x360\ferrariview\bin\<cfg>\net9.0-windows\ferrariview.exe [E:\DEV\FERRARI_DEV\Ferrari_Racing_Legends_Extracted\PakFiles\Vehicles]
```
Data folder = PakFiles\Vehicles (the .bff files); the game root or PakFiles are accepted too.

## Adapter decisions
- list = the .bff archives with a model (MEB entries, read from the table of contents): groups "Cars" (52) and
  "Cockpits" (52). `<car>_Livery.bff` (materials + textures only) and VehiclesGlobal / VehiclesPersistent (data only,
  the old tool refused them) are not listed, so Export every car stays a model export; a livery opens with File > Open
  file / drag-drop (one empty LOD "no model (textures only)" + its textures) - not exercised headless.
- LODs = the parts' `_LOD<letter>` suffix, A = 0, B = 1, C = 2 (old export numbering); parts without a suffix are in
  every LOD (old behaviour; cockpits have only those: one LOD "all parts"). The old "Tutti" entry (all LODs overlaid)
  is gone: exports write every LOD.
- parts = MEB parts (Name `FERRARI_F40_BODYWORK_LODA`, key without `_LOD<x>`), one mesh per primitive (BMT material);
  billboards and zprime.fx left out (decoder).
- materials = old FerrariCar.Surface + CarPreview rule: Cutout (texture alpha, not glass), Blend (glass), Opaque.
- report (old DETTAGLI) = archive, counts, materials with shader + diffuse, warnings, and a "sides" line (centres of
  the _LF/_RF/_LR/_RR parts) as a handedness check.
- axes: the decoder mirrors Z and reverses the winding (game left-handed). Result: front +Z, `_LF` parts at +X =
  common convention, no conversion. Proof `_check\ferrari_x360\458_badge.png` (rear "FERRARI" and the horse read
  correctly), `458_side_badge.png`. Seen: the 250 GTO steering wheel is on the car's left (real cars were RHD; F40 too
  is LHD): that is the game's model, the old viewer showed the same.

## Console mode kept
`--info <car.bff> [bmt]`. Dropped: old `--shot`, `--export` (-> common `--shot ... --export`), `--ui-shot` (-> `--ui-check`).

## Checks (2026-11-22, `_check\ferrari_x360\`)
- shots 250GTO / F40 / Enzo / 458 (+ `_wire`, `_flat`, `_noalpha`, `_rear`, `_top`) vs `old\*_shot.png`: same look.
- export F40: OBJ / FBX / glb / textures read back OK (35910 triangles, 3 LODs, 36 textures). LOD A vs the old
  `--export ... A`: 28220 faces in both, per-part face counts identical (23 parts); vertices 25249 vs 25593 (weld).
- `--ui-check` 0 FAIL; `--export-all ... F40`: 4 archives (F40, F40LM + cockpits), problems 0.
