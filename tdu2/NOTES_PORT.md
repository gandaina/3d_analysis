# TDU2 (Xbox 360) port onto the common base - notes (2026-11-22)

## Layout
- `tdu2\` decoder + CLI (copied from `TDU_DEV\tools\tdu2`, unchanged; compiles `..\shared\*.cs` for its own `export`/`exportall`).
- `shared\` the old FBX/glTF/TGA writers, used only by the decoder CLI.
- `tdu2view\` the new viewer: `Program.cs`, `Tdu2Game.cs` (IGame + game textures), `Tdu2Car.cs` (ICar). Exe `tdu2view.exe`.
- `tdu2view_old\` the old viewer (MainForm, TduDoc, Shot, own Renderer/OrbitCamera), reference only; its project renamed
  `tdu2view.csproj.old` so it is never built.
- The copy used to be `tdu2\tools\{tdu2,shared,tdu2view}`; flattened to the enthusia layout (`<game>\<decoder>`, `<game>\<viewer>`).

Solution entries to add (not done here): `tdu2\tdu2\tdu2.csproj`, `tdu2\tdu2view\tdu2view.csproj` (solution folder `tdu2`).

## Launch
```
V=tdu2\tdu2view\bin\Release\net9.0-windows\tdu2view.exe   (or bin\x64\Debug\... from the solution build)
D=E:\DEV\TDU_DEV\TDU2_DEV                                     (default data folder; bigfile0..2.map/.big)
$V                                    the window
$V --shot $D rs6_avant out.png [--pick Rim=2 --pick Paint=33 --pick Interior=1 --lod 1 ...]
$V --ui-check $D report.txt rs6_avant
$V --export-all $D outdir [all] [car filter]
```
LZX is decoded by `..\shared\XMemLzx.cs` (no native library). Game index: the decoder's cache
`%LOCALAPPDATA%\tdu2view\index_<hash>.tsv` (same file as the old viewer; built in about a minute when missing).

## Adapter decisions (old file:line in tdu2view_old / tdu2)
- Car list: `vehicules/cars/<make>/<model>/<model>.3dg` (Shot.cs:75 CarList) -> 111 cars; list text `make / model`, no groups,
  search also matches the game path; ICar.Name = model (old export folder name).
- Pickers: `Rim` (CarLoader.Rims, stock `_f_01` first; reopening the body with that rim), `Paint` (`model default` + every
  RAMPCLR3 material of `<car>_color.2dm`, swatch = mean of RAMPCLR1/2 as LookRules.PaintColor; RS6: 38 paints),
  `Interior` (on/off, only when `<car>_i.3dg` exists; on by default as the old window).
- LODs 0/1/2 (CarModel.LodOf). The interior's LOD 0 meshes go into LOD 0 (old exporters; the old window showed every
  interior LOD >= 0 at LOD 0). Rims and tyres exist in LOD 0 only (decoder rule, same as before).
- Hierarchy = node path; a path level with meshes below becomes a SceneNode; one ScenePart per placed mesh (instance),
  one SceneMesh per prim named by material label. Part key = path without `_HR/_MR/_LR` per level (and `_H/_M/_L` on
  names the decoder truncates, see open points), so ticks survive LOD changes.
- Left out: empty prims, sprites (layout 0x4008, police light bars), AMBOC tyre discs, T_F_ tyre caps (LookRules.Skip).
  Hidden by default: helper boxes (decl 0101 0009, part or mesh) and caustics meshes (all prims "Caustics*").
- Materials (TduDoc.DrawItems:106-120): glass = Blend (alpha 0.35 when the texture has no alpha or there is none);
  caustics = Additive; texture with alpha (< 250) = Cutout 0.4; else Opaque. BaseColor = white under a texture (old shader
  drew the texture colour; old FBX/glb wrote white), else LookRules.Color. Roughness = 1 - 0.8 x gloss (gloss =
  Colors[8] clamped 0.08..1, 0.3 without material, chrome/mirror 1); chrome/mirror metallic 1.
- Vertex colours (ARGB, 0 = white) -> SceneMesh.Colors (occlusion).
- Axes: positions as decoded (node world matrices), Y up, front +Z, +X = left, not mirrored. Proof: `_check\tdu2\rs6_front.png`
  / `rs6_rear.png` plates read "TDU2", badges "RS 6"; `rs6_top.png` steering wheel on the car's left (LHD).
- Game textures tab: every .2db (25,984), Name = file, Info = folder; sizes known only once decoded (TextureEntry.PixelSize).

## Checks (2026-11-22)
- RS6 OBJ vs `TDU_DEV\out_all\rs6_avant\obj`: LOD1 4201/4201 faces and identical sorted `v` sets, LOD2 1020/1020 identical;
  LOD0 64875 vs 65855: the 980 missing = the 12 caustics meshes (hidden by default; the old `exportall` wrote them),
  no new positions. Veyron set: every car old - new = its caustics triangles.
- Export read-back OK in OBJ / FBX / glb (70096 triangles = 64875 + 4201 + 1020); export-all "veyron": 5/5, problems 0.

## Differences from the old tool
- Exports go through the common writers: OBJ objects per part (old: one object per prim `<instance>__<material>`),
  `usemtl <part>_<material>`, `Kd` white for textured materials (old: material colour), FBX/glb `car > lod<N>` (old `LOD<N>`).
- Caustics are not exported unless ticked (old CLI `exportall` exported them; old window export left hidden ones out).
- Glass whose texture has no alpha is drawn see-through (0.35); the old shader set 0.35 but then took the texture alpha (1).
- Old viewer extras not carried: per-prim status line with all texture slots (the material Note keeps the DETAIL path),
  `--only` path filter (use `--hide`), recent folders list.

## Decoder CLI
`tdu2 export` / `tdu2 exportall` still work (built, RS6 export run) but do NOT follow the common export rules (per-prim
objects, `LOD<N>` nodes, caustics included, no OBJ read-back, no textures folder). Use `tdu2view --export-all` for the standard.

## Open points
- Node names longer than 8 characters come out with a garbled first character and the last one cut (`BUMP_F_HR` ->
  `?UMP_F_H`, rim instance `?q?AN`): decoder 8-byte name issue, same in the old exports; not fixed here.
- Materials named `Paint_01` / `Paint_02` (not the paint shader) keep their own grey colour (washer / tow-hook covers on the
  RS6 show grey on a red car); same in the old tool; whether the game paints them is not known.
- Rims/tyres only in LOD 0; LOD 1/2 have no wheels (decoder LOD rule).

## Update 2026-12-18
- Test Drive Unlimited 1 opens in the same viewer: see `FORMAT_TDU1.md`.
- Names over 8 characters are resolved (`tdu2\Names.cs`): `BUMP_F_HR` instead of `?UMP_F_H`. LODs, triangles and pictures of three
  cars compared before and after: same counts, differences within the renderer's own noise. `tdu2 names <folder>` lists what is left.
