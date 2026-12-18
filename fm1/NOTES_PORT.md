# FM1 port to the common base (stage 2) - 2026-11-22

Forza Motorsport (2005, original Xbox). The old one-file tools of `E:\DEV\fm4dev\Fm1_CAB` (fm1studio = WinForms + XNA 3.1,
x86, .NET Framework, csc) are now:

| Project | What |
|---|---|
| `fm1\fm1\` (`fm1.exe`, net9.0-windows, Exe used as a library) | the decoder: `fm1cab.cs` (CAB/CA2), `fm1model.cs` (carbin), `fm1xpr.cs` (XPR), plus the old CLIs behind one dispatcher (`Cli.cs`): `fm1 cab list/extract/verify/hashhunt`, `fm1 obj`, `fm1 xpr`, `fm1 census`, `fm1 xbeptr`. New: `Fm1CabIndex.cs` (paths of a .cab from its header + path table only, for a fast car list). Classes are internal, visible to `fm1view`. net9.0-windows only because fm1obj / fm1xpr save PNG with System.Drawing, as before. |
| `fm1\fm1view\` (`fm1view.exe`) | the thin adapter: `Program.cs`, `Fm1Game.cs` (IGame), `Fm1CarModel.cs` (ICar). No window, renderer or exporter of its own. |

Removed: `fm1studio.cs`, `fm1studio.exe.config` (XNA). The icon is now `fm1view\fm1view.ico` (exe icon only). The
original sources stay in `E:\DEV\fm4dev\Fm1_CAB`.

Build: `dotnet build -c Release` in `fm1\fm1view` (builds fm1 and common). Solution entry still to be added by the
parent: `dotnet sln 3d_analysis.sln add --solution-folder fm1 fm1\fm1\fm1.csproj fm1\fm1view\fm1view.csproj`.

## Data

`F:\Xenia\Games\FM1_Extracted\media\cabs` (the old fm1studio's import folder; read-only): 231 `car_*.cab`, `Mega.ca2`,
`MegaXPR.ca2`, `Cars.ca2`, engine cabs, `mini.cab`, `ui_NTSC.ca2`. ResolveDataFolder also accepts the game folder
(`media\cabs` or `cabs` below it).

## Mapping of the old tool

| fm1studio | fm1view |
|---|---|
| File > Import one .cab / .ca2 / .carbin / .xpr | data folder list: group **Cars** (234: every `cars\<car>\car.carbin` of the .cab files) and **Wheels** (269 of Mega.ca2: `tires\art\<style>\tire.carbin` + `rotors.carbin`, plus the 3 `tire.carbin` inside car_gto / car_toyotasupra35 / 36). File > Open file takes a car .cab or a loose .carbin (livery looked up next to it, as before). A loose .xpr or a whole .ca2 can no longer be opened on its own. |
| tree carbin > LOD > part > mesh | LOD picker (LOD1..LOD5, LOD1 first = the one fm1studio checked) + part tree (part > mesh per material) |
| Turn10 part names, material enum names | same: `ScenePart.Name` = stored part name (`body_LOD1`, also in LOD2..5, so it is the key; Part v1 = "Part", key `Part#2`...), mesh = material enum name (`Body`, `Window`...) |
| livery0hi atlas on every material; Body = atlas over the paint colour; CarbonFiber = atlas over (38,38,42); glass (2, 6, 16, 28) blended at 0.55; no livery = flat colours (Utilities, Body 140 grey) | same rules (`Fm1CarModel.Material`) |
| paint = `livery0.livery` override colour | **Paint** picker: `livery0..n.livery` override colours with swatch and shader file name (livery0 stays the default) |
| Textures tab: .xpr of the archive, Save As / Extract PNG | Textures tab: the car archive's .xpr (livery0, livery0hi, livery0nc; volumes = slices side by side, as before); for a Mega.ca2 wheel the .xpr of its folder in MegaXPR.ca2; Save previewed / Export the car's textures |
| Extract Checked / All -> one OBJ, `g <part>`, `usemtl <material>`, livery PNG | common OBJ (one file per LOD, `o/g <part>`, `usemtl <part>_<material>`), plus FBX, glb, read-back, Export every car, --shot / --ui-check / --export-all |
| wireframe, textures toggles, FM1 theme | common View menu / toolbar (more toggles), common dark theme |

Lost: opening a single loose .xpr or a whole .ca2 archive; the per-model material prefix for several models in one OBJ
(one car per export now). Not carried over (as before): wheels on the cars, damage vertices, the per-vertex 2-byte
"Light" values (meaning not proven, so no vertex colours), Flare/Line/Pivot data.

## Axes (decision and proof)

FM1 is left-handed, Y up, front +Z, metres (fm1obj header). fm1studio negated z (front -Z). The common frame wants
right-handed with the front at +Z, so fm1view negates **x**: `(x, y, z) -> (-x, y, z)` for positions and normals.
That equals fm1studio's output turned 180 degrees about Y (no mirror), and keeps its strip winding (counter-clockwise
against the stored normals). Front axis used: **+Z**, car's left = +X.

Proof (`_check\fm1\shots`): `gtr_y90.png` / `gtr_y270.png` (BMW M3 GTR #42) - "Hasseroder", "ZURICH 42", "BMW
Motorsport", "Castrol" read left to right on both sides; `audi_tt.png` - Audi rings badge; `supra_y0.png` - the
driver of the (Japanese) Abflug Supra sits on the car's right (-X). Geometry check: `_check\fm1\objcheck` (C#) matches
every triangle of the old `fm1 obj` output (z negated) with the new OBJ turned back, positions within 3e-5 m and
same winding: abflugsupra LOD1-5 (10541/7219/4940/2801/100) and bmwm3gtr42 LOD1-5 (9956/6710/3891/827/120), 0 groups
differ. Vertex counts are lower than fm1obj's because fm1obj wrote every vertex of a part in every LOD file; fm1view
writes the vertices the LOD uses.

## Open points

1. Wheels are not placed on the cars: the car -> stock wheel link is in the undecoded `forzadb\cardb\*.dat`
   (fm1_names.md open 1). The 4 wheel centres are in `Car.Attribs` (printed in the --shot report) if it is decoded.
2. Every body-kit variant is shown at once (bumperFa.., wingrace.., skirt..), as in fm1studio; the stock set is in
   `cars\<car>\tooldata.xml` (Cars.ca2, `StockLevel`) + DefaultParts.xml, not read. Visible e.g. on audi_tt (skirt
   pieces below the sills).
3. Wheel textures: Mega.ca2 wheels are drawn with flat colours, as before. MegaXPR's `tires\art\<style>\wheel.xpr`
   exists for only a few styles and the material -> texture rule is not known, so they are listed, not applied.
4. Metallic / roughness are preview hints chosen here (Body 0.25, chrome metal 1 / 0.15, glass 0.1, tire/black/rubber
   0.85); FM1's values are in `cars\GlobalMaterialSettings.xml` and ShaderSettings (not read).
5. LOD5 (about 100 triangles, body only) is listed like the other LODs, as fm1studio did.
