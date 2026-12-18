# Ferrari: The Race Experience (PS3) on the common base - port notes (2026-11-22)

## Layout
- `src\PS3FerrariStudio\` - the copied original project, still building on its own (reference). Old window, renderer
  and exporters moved to `src\PS3FerrariStudio\_old\` (MainForm, Program, Rendering\*, Shared\CarExport,
  Shared\CarPreview); the old `CarGeometry.ExportObj` became the extension `_old\Shared\CarGeometryObj.cs`.
- `ferrarips3dec\ferrarips3dec.csproj` - decoder library: Ps3Car.cs, Formats\* (Ps3FerrariArchive, Arc3),
  Shared\Model/Dxt/XdsTexture/XenosTiling. UseWindowsForms only for System.Drawing (PNG cache).
  Decoder edit: only `ExportObj` removed from `CarGeometry`.
- `ferrarips3view\` - `ferrarips3view.exe`: Program.cs (`--info`, then `ViewerApp.Run`), Ps3Game.cs, Ps3CarAdapter.cs.

## Launch
```
ferrari_ps3\ferrarips3view\bin\<cfg>\net9.0-windows\ferrarips3view.exe [E:\DEV\FERRARI_DEV\PS3_Ferrari_Extracted\PS3_GAME\USRDIR\FER\PS3\BURN]
```
Data folder = the folder of CDFILES.DAT + ARCHIVE0.AR (parents up to the extracted root are accepted). 34 cars.

## Adapter decisions
- cars = Ps3FerrariArchive.Cars (groups with a _BODY_ bank); index opened once per folder.
- one LOD (LOD 0): the old tool decodes only `_BODY_0` / `_ALLOY_0` / `_BRAKES_0`; `_X` banks (lower LODs) and the
  upgrade rims `<CAR>1_ALLOY` are still not decoded (open point of the old README).
- parts = Ps3Car meshes (`LOD0_UPG0_body`, `Wheel1 LOD0_UPG0_Alloy`...), one mesh per primitive.
- materials = old Ps3Car.Surface + CarPreview rule; an untextured material takes each primitive's average vertex
  colour, so one game material can give several looks: named `<name>`, `<name>_2`...
- report = banks, counts, wheel hub positions, warnings.
- axes: Ps3Car does not mirror and none is needed: front +Z, car's left +X. Proof `_check\ferrari_ps3\458_badge.png`
  (rear horse faces left, "FERRARI" reads), `458_side_badge.png` ("SF" shield reads).

## Console mode kept
`--info <CDFILES.DAT> <CAR>`. Dropped: old `--shot`, `--export` (-> common), `--ui-shot` (-> `--ui-check`).

## Checks (2026-11-22, `_check\ferrari_ps3\`)
- shots FERRARI550M / FERRARIF40 / FERRARIENZO / FERRARI458ITALIA (+ `_wire`, `_flat`, `_noalpha`, `_rear`) vs
  `old\*_shot.png`: same look (glass as grey-blue as before). Triangles equal to the old exe: 157197 / 173690 / 184779.
- export FERRARIF40: OBJ / FBX / glb / textures read back OK (173690 triangles, 16 textures). vs the old `--export`:
  173690 faces in both, per-part identical (15 parts); vertices 118172 vs 160752 (weld).
- `--ui-check` 0 FAIL; `--export-all ... F40`: 1 car, problems 0.
