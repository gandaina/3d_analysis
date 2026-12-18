# BLUR (Xbox 360) on the common base - port notes (2026-11-22)

## Layout
- `BlurViewer\` - the copied original project, still building on its own (reference). Its old window, renderer and
  exporters moved to `BlurViewer\_old\` (MainForm, StudioForm, CarPreview + CarPreviewForm, CarExport, CarVerification,
  Program, Rendering\CarRenderer, Rendering\OrbitCamera) and the old `CarGeometry.ExportObj` became the extension
  `_old\CarGeometryObj.cs` (the SDK glob of BlurViewer.csproj still compiles `_old\`).
- `blurdec\blurdec.csproj` - decoder library = `BlurViewer\*.cs` (top folder only): Pak2Archive (+ xcompress64.dll),
  TaggedContainer, BlurGeometry, CarMaterials, MaterialPool, BlurTextureDecoder, XdsTexture, Dxt, XenosTiling,
  CabinetLzx, BlurModelInspector, BindLab. UseWindowsForms only for System.Drawing (PNG cache); no form code.
  Decoder edits: `ExportObj` removed from `CarGeometry` (moved to `_old`), `CarMaterials.CacheFolder` added (read-only
  property: the texture-cache folder, for the Textures tab).
- `blurview\` - `blurview.exe`: Program.cs (console tools, then `ViewerApp.Run`), BlurGame.cs, BlurCar.cs.

## Launch
```
blur\blurview\bin\<cfg>\net9.0-windows\blurview.exe [E:\DEV\X360Ext\Blur_Extracted]
```
Data folder = the extracted game (holds `cache\root.pak`); also accepted: its `cache` folder. 81 cars.
File > Open file also opens a loose `.model` (rims from a `wheels` folder beside it).

## Adapter decisions
- cars = `\models\vehicles\<car>.model` of root.pak (top folder; `wheels\` = rim models), as the old StudioForm; one
  group (combo hidden). The model and its rim model are extracted once to `cache\models` beside the exe (old behaviour).
- LODs 0-3 = `BlurGeometry.GetLod(n)`; only LODs that decode with triangles are listed, failures go to the report.
- parts = one per mesh record (the old PARTI list), Name = old name (`e_body_012`, `rim_FL_..._003`), key without the
  running number (+ `#2`... for repeats) so ticks survive LOD changes; one mesh per part, named after its material.
- materials = CarMaterials (textures by role, livery baked over the preview paint, tyre wall/tread, atlas by UV seams):
  Cutout when `Cutout`, Blend when colour alpha < 1 (glass), else Opaque; cutoff 0.5; metal/rough as CarMaterials.
  Name = `<fx>_<shader>[_<texture>]` (unique; the old MTL merged same-fx materials with different textures).
- Textures tab = the decoded PNGs of the car's and the rim model's texture cache (state used / not drawn, used by).
- report (old DETTAGLI) = counts, rim model, LOD notes, the slot -> texture choices of CarMaterials.
- axes: the decoder already mirrors X (game left-handed: front +Z, "left" parts at -X) and fixes the winding, so the
  output is right-handed, front +Z, car's left +X: no conversion. Proof `_check\blur\audi_rear_close.png` (plate
  "California / 2GAT123" reads correctly). NB: PORTING.md says "BLUR mirrors Z": the code mirrors X.
- threading: one static lock (`BlurGame.DecodeLock`) around extract/open/LOD decode/material report (the decoder has
  static caches and the xcompress context).

## Console modes kept (before the common entry point)
`--pak-index`, `--pak-extract`, `--pak-extract-all`, `--describe-360`, `--inspect-model`, `--texture-png`,
`--model-textures`, `--lab`, and the internal `--model-textures-safe` (child process of the texture decode: required).
Dropped (replaced by the common base): old `--shot <file.model>` (-> `--shot <folder> <car>`), `--model-obj` /
`--model-gltf` (-> `--shot ... --export`), `--ui-shot` (-> `--ui-check`), `--model-preview`, `--browser` and the
"Esplora file / PAK" window (PAK browser GUI; its work is in the console modes), `--verify-3d` (-> export read-back).

## Checks (2026-11-22, `_check\blur\`)
- shots audi_s3_stock / chevrolet_camaro_stock / ford_gt_stock (+ `_wire`, `_flat`, `_noalpha`, `_rear`) vs the old
  exe (`old\*_shot.png`, built from the copy into `_check\blur\old_exe`): same look; framing a little wider (common
  camera distance factor 0.75 vs 0.68).
- export audi_s3_stock: OBJ / FBX / glb / textures all read back OK (73041 triangles, 4 LODs). LOD 0 vs the old
  `--model-obj`: 34067 faces in both, per-part face counts identical for all 103 parts (old groups `<mesh>_mat<N>`);
  vertices 33748 vs 34926 (common writer welds identical v/vt/vn text).
- `--ui-check` 0 FAIL (`uicheck.png`, `uicheck_textures.png`); `--export-all ... audi_tt`: 2 cars, problems 0.
