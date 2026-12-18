# Enthusia Professional Racing (PS2, PAL SLES-53125) - research notes

Input (read-only): `E:\DEV\ENTHUSIA` (`SLES_531.25`, `VOL\D000.BIN`, `VOL\D001.BIN`).
Tool: `tools\enth` (C#, net9.0). Build: `dotnet build -c Release -o bin`. Output: `out\`.
`E:\DEV\Enthusia_DEv\Extracted` is a byte-identical copy of the same disc files.

## enth commands
| command | what |
|---|---|
| `elf <elf>` | section list (3442 sections, no .symtab) |
| `strings <file> <min> <out>` | ASCII strings with offset / vaddr |
| `dis <elf> <va> [bytes\|func]` | annotated R5900 disassembly (lui pairs, strings, floats, names) |
| `xref <elf> <va>` | code (lui+addiu/load/store, jal) and data references |
| `off <elf> <hex>` | every load/store with that displacement (struct field users) |
| `imm <elf> <dec>` | instructions with that immediate |
| `names <elf> <regex>` | known names (linkonce sections + `out\names.txt`) |
| `words <elf> <va> <n>` | u32/float/string dump |
| `cartable <elf> <va> <out.tsv>` | car table -> `out\cars_elf.tsv` |
| `vol / pak <D000> <D001> <out>` | VOL survey / container survey |
| `pakstr <D000> <D001> <a-b> <out>` | ASCII names inside containers |
| `extract <D000> <D001> <dir> [a-b]` | raw extract of an index range |
| `extractall <D000> <D001> <dir> <cars.tsv>` | full extract by category + `vol_map.tsv` |

## ELF facts
- MIPS R5900, entry 0x100008, .text 0x100000-0x320864. No symbol table, no .mdebug.
- 3400+ `.gnu.linkonce.*` sections keep mangled C++ names of inline/template functions
  and vtables (`_vt$...`) -> class names and many struct field offsets.
- `.eh_frame` FDEs give exact start/size of EVERY function (used by `dis ... func`).
- Physics classes: `I_Car_c`, `I_Tire_c`, `I_RigidBody_c`, `I_DifferentialGear_c`,
  `I_CenterDiff_c`, `I_RevTrans_c`, `I_Revolution_c`, `I_SteerDevice_c`, `I_GTForceDevice_c`.
  Sound: `WSSdMission_c` ("mission" = transmission, Japanese usage), `WSSdNormalEngine_c`, `WSSdHybridEngine_c`.

### I_Car_c fields (from inline getters)
| off | meaning |
|---|---|
| +0x1A0 | velocity vector (3 floats, m/s) |
| +0x234 | drive layout (4 -> driven tire = rear set, see 0x1187D0) |
| +0x374 | driver mode (0 normal; 2/3 use the second AT routine) |
| +0x404 | control type (1 or 5 = human) |
| +0x6C0 | Mission (transmission controller) object, `getMissionRpm` -> 0x1187F0 |
| +0xB6C | shift position = Mission+0x4AC (`getShiftPosition`) |
| +0x1D30 | longitudinal delta-velocity per frame (accel = v/0.02/9.81 g) |
| +0x1D48 | shiftType (bit0 = manual) (`getShiftType` / `setShiftType`) |
| +0x1D68 | shift lock flag (keeps previous target gear) |

### Mission object (car+0x6C0)
| off | meaning |
|---|---|
| +0x00 | controller input: +4 throttle, +8 clutch (1.0 = engaged), +0x14 shift up, +0x18 shift down, +0x1C brake/sign |
| +0x04 | owner I_Car_c |
| +0x08 | engine; [+0x1C] -> engine spec: +8 limit rpm, +0xC red-zone rpm, +0x10 idle rpm (to confirm) |
| +0x38 | gearbox; [+0]->+4 gear count; total ratio(g) = 0x115788 (gear ratio * final drive spec+0x2C * scale) |
| +0x4A4 | shift in progress (+1 up / -1 down) |
| +0x4A8 | upshift delay timer (+0.02 s per frame) |
| +0x4AC | current gear (-1 R, 0 N, 1..n) |
| +0x4B0 | requested gear |
| +0x4B4 | shift time left: 0.6 s (0.3 s when car+0x374 != 0) |
| +0x4B8 | "ideal" gear picked by the AT |
| +0x4BC | kick/anti-hunting counter (frames, wraps at 150) |

### Per-frame order: `Mission_update` 0x116848
1. if `shiftType & 1` and human control -> manual, skip AT.
2. else `car+0x374` not 2/3 -> **AT 0x116BB0**, otherwise AT variant 0x1172D0.
3. 0x117558 shift execution (button handling, clamp to [-1..n], reverse blocked above
   8.333 m/s = 30 km/h, shift timer 0.6/0.3 s), then clutch/torque/rpm helpers.

### Automatic gearbox 0x116BB0 (first-pass reading)
- Runs only when no shift is in progress and clutch = 1.0. Frame time 0.02 s (50 Hz PAL).
- `top = limitRpm - 300` (500 when car+0x374 != 0); `low = idle + (top - idle) * 0.3`.
- Throttle t: t <= 0.2 -> `up = low`; else `up = low + (top - low) * min((t-0.2)/0.8, 1)`.
  AI (not human): `up = redZone - margin`.
- Speed of a gear at rpm r: `v = r / totalRatio(g) * 2pi/60 * tireRadius`.
- Ideal gear = first g (1..n-1) where |velocity| < v(up, g) * 0.9.
- Downshift speed: base `up * 0.5` (x0.8 in 2nd); braking raises it toward the
  red-zone speed of the lower gear with factor `(2 * decel_g)^2`, decel clamped to 0.5 g.
- Upshift when current < ideal after a delay `2 * (1 - Mission+0x408)` s;
  kick counter (0x4BC) stops repeated up/down hunting. Downshift one gear when speed
  < down threshold and the car is decelerating.

## VOL archive
- `D000.BIN` = 4080 u32 sector starts (2048-byte sectors) into `D001.BIN`; file i = [e[i], e[i+1]).
  No names. Equal neighbours = empty slot.
- Container `87FC0010`: u32 magic, u32 0, u32 count, then count x (offset, size).
- Index map:
  - 0-2 movies (header FF FF FE 45), 31-82 music `LP  ` / sound `AP  ` streams.
  - **1236-1314 tracks** (69 PAKs): `PC` model (chunk `BG06`), `POS` (896 B, build stamps
    "KRD008"), `PVC`, `SVD`, others. 1307 = POS only.
  - **1435-1645 cars set A**, **1657-1867 cars set B** (211 each): `PC` model (chunk `CA06`),
    `.wd` 488-byte float block (physics spec?), colour names file, others.
    **file = 1435 + row (or 1657 + row) of the ELF car table**; row 210 = test car
    ("Unknown Name Color").
  - 1868-1935 texts (maker histories, Driving Revolution stage texts, 5 languages).
- Car table in ELF .rodata 0x492320, 210 rows x 16 bytes: {jpName*, enName*, carId, kind(8/9)}.
  Exported: `out\cars_elf.tsv`.
- Track names are images in menus; texts name Tsukuba Circuit, Marco Strada,
  Speediapolis Ring, Nurburgring. Track file -> name mapping still open.

## PC model format (2026-11-22, decoded: every node ends exactly where the next starts)
- File: `PC` + u16 version (2 cars, 4 tracks), 0x20 header; chunk at 0x20 (`CA06` car / `BG06` track).
  Chunk +0x0C geometry end, +0x10 u16 slot count, +0x18 node-table end, +0x1C texture table,
  all offsets relative to 0x20. Node slots 0x100 bytes from 0x40: +0 data offset (0 = empty slot),
  +0xC count, +0x10 s16 id, +0x40 matrix, +0x80 bbox min/max, +0xC0 second matrix.
- Material header (qword): u16 id, u8 kind, u8 n, n x u16, then 0xFF bytes (cars) or 0xFF + zeros (tracks).
- Cars (CA06): 63 slots = 4 LODs x 16: 0 body, 1-4 wheels (2/4 mirrored), 5-8 calipers, 9-10 lights
  (pop-ups have their matrix), 14 cockpit, 15 shadow plane. Batch = FLUSHE, V4-32 header (nPos, nNrm, nUv),
  V3-32 positions, V3-16 normals (1.14 fixed: /16384 = unit), V2-32 UV, then V4-16 strip lists (pos|0x8000 no-kick, nrm, uv, colour 0x80=1).
  Wheels are at the origin: placed from .wd (rear axle z=0, front z=wheelbase, x = +-track/2, y = wheel radius).
- **Orientation (2026-11-22, after the user's ZModeler check showed broken faces/normals/names):**
  - **CORRECTED 2026-11-22 (later): source is RIGHT-handed, export is NOT mirrored.** +Y up, +Z front, +X = car's
    LEFT. Proof: with the textures read correctly, the Odyssey rear plate "ODYSSEY Absolute" reads right only
    unmirrored; the text textures are STORED mirrored (Absolute, ODYSSEY, ROADSTER) and their U grows toward +X,
    so the old "ROADSTER" argument for left-handed was the same fact read backwards. Odd wheel/caliper slots sit
    at +X = LEFT: names now 1 FL, 2 FR, 3 RL, 4 RR (light slots 9/10 named light_9/light_10 until checked).
    Unlit triangles take the reversed strip order. ENTH_MIRROR=1 gives the old X-negated export.
  - (old, wrong) Source is LEFT-handed: +X = car's right. OBJ export negated X.
  - Stored normals point INTO the model (Eunos 3968 of 4542 inward): negated on export.
  - Strip parity restarts at every strip start (two ADC vertices in a row); with even = (B,A,C) 4829/4836 lit
    triangles agree with the stored normals. Global parity (old code) gave 35/65 = half the faces flipped.
  - Wheel slot 1/3 outer face (spokes, hub decal) at local +X -> right side: 1 FR, 2 FL, 3 RR, 4 RL.
    Slots 2/4 store already X-mirrored vertices; their matrix (diag -1,1,-1) is NOT applied.
  - Extra passes: unlit batch with the same triangles as a lit one (env/decal), or a lit batch with the same
    triangles AND texture (rim mat 62/71) -> left out of the OBJ (10 on the Eunos LOD0).
  - OBJ: one `o`/`g` per part (lod0_body, lod0_wheel_FR, lod0_caliper_FL, lod0_light_L, lod0_cockpit ...),
    degenerate strip triangles dropped. ZModeler 2.2.6 (user check: geometry OK, but no materials/UV with
    separate v/vt/vn indices and PNGs in tex\): now ONE index per (position, uv, normal) `f i/i/i` like the PGR4
    OBJ it reads, PNGs next to the OBJ (tracks: `<obj>_tNN.png`), material = `<part>_mNNN` (ZModeler names
    objects after usemtl). Unlit triangles get the flat face normal.
  - Check: `objview <obj> <png>` re-reads the OBJ and renders it right-handed, back faces magenta
    (ENTH_NOALPHA=1 ignores texture alpha). `pcbatch <pc> [a b]` = per batch normal/winding stats, `pcmats`.
  - Texture alpha: SOLVED, see Textures (reflection mask on non-blending materials -> exported opaque).
  - **4-bit CLUT fix (2026-11-22, ZModeler check of the Odyssey: olive glass, black rim, light on the hub):** the
    GS02 register at +0x20 is a PSMT8 TEX0 = one 256-colour CLUT loaded once (CBP 0x18/0x1C/0x20, 16 textures
    each); a 4-bit texture uses entries csa*16..+15 IN THE 256-COLOUR LAYOUT (bit 3<->4 swap). The old 8x2-per-CSA
    reading was right only for CSA 0. Now Honda logo, rims, red tail lights, dark glass are right (Gs.cs Clut).
  - Wheels: batches with a runtime texture (TBP 3FFF) that repeat other triangles (env passes, Odyssey mat 85) and
    the flat disc over the wheel face (mat 24 / Eunos mat 29, blur or glow) are left out.
  - Some decals are stored mirrored in the PNG ("Absolute", "ODYSSEY"): the UVs flip them back (checked: plate
    reads right on the unmirrored export).
  Set B (1657+) = one high-detail showroom LOD (closed roof, no cockpit) + a small extra set (slots 16-20).
- Tracks (BG06): not indexed. Batch = STCYCL 4/1, S-16 flags (bit15 no-kick, element 0 also count),
  V2-16 UV (int, 1/256 assumed), V3-32 position, V4-8 colour, MSCNT. Node 0 = sky dome.
- `.wd` 488 bytes = car spec: 0x00 mass, 0x04 length, 0x08 width, 0x0C height, 0x10 wheelbase, 0x14/0x18 tracks,
  0x24 drive (0 FR, 1 FF ...), 0x28 front weight, 0x3C/0x48 tyre F/R (width m, aspect, rim inch),
  0x84 cc, 0x88 turbo, 0x8C red zone, 0x90 limiter, 0x94 idle, 0x98 torque rpm, 0x9C power rpm,
  0xA4.. torque curve (rpm, kgm) every 500 rpm, 0x168 gear count, 0x16C ratios, 0x18C reverse, 0x190 final.
- Track sub-file with first u32 = 5: block `CSL` (course line): +0x30 length m, +0x34 point count,
  +0x38 closed loop (1) / point-to-point (0). Lengths in `out\models\tracks\csl_lengths.txt`.
  1248/1299/1309/1313 = 20,796 m = Nordschleife; 1252/1310 = 4,007 m oval; 1257/1258 5 km straight;
  1259-1274 = 16 variants of a 4,679 m point-to-point road. 1287-1305 repeat 1236-1255 (reverse or night? open).
- Exports: `cars <dir> <out>` (out\models\cars_A, cars_B: lod0-3.obj + png), `tracks <dir> <out>`
  (out\models\tracks: obj + top map png, sheet1-3.png), `pcobj`, `pcnodes`, `vif`, `fdump`, `csl`, `montage`.

## Textures (2026-11-22, cars done)
- `GS02` block at geometry end: "GS02", u16 count, u16 0x40; +0x10 table size, +0x1C data size;
  entries 0x30 bytes from +0x20: u16 index, u16 ?, u16 TBP copy, u16 ?, u16 w, u16 h, u8 log2 h/w,
  +0x10 TEX0 (TBP, TBW, PSM 0x14 = 4-bit / 0x13 = 8-bit, TW, TH, CBP for 8-bit, CSA), +0x20 second
  register whose CBP (bits 37-50) is the CLUT block of 4-bit textures.
- Data = DMA tag + VIF DIRECT + GIF A+D (BITBLTBUF/TRXPOS/TRXREG) + IMAGE: one CT32 64x736 upload
  (cars) into GS memory. `Gs.cs` emulates GS memory (CT32 write, PSMT8/PSMT4 swizzled read, CSM1 CLUT).
- **Upload layout (2026-11-22, second fix; checked on all 422 cars with `gshdr`):** header u16 +6 = A, u16 +0xC = B,
  u16 +0xE = C, A+B+C = upload height in blocks. [0, A) = CLUTs (8-bit CBP and 4-bit CBP as is), [A, A+B) = the
  4-bit textures, [A+B, A+B+C) = the 8-bit textures; TBP counts from the start of ITS group (Gs02.GroupBase).
  No group overflows, no texture overlaps another of its group. The old fixed "TBP + 0x30" read every texture
  partly from its neighbour (wrong colours, wrong image on the part, black/noise) - the user's ZModeler complaint.
  A = 0x20 (92 set-A cars), 0x40 (116), 0x60 (3).
- So there is NO runtime paint buffer: the 512x256 4-bit texture (Odyssey t36, Eunos t8) is the real body sheet
  (grey, panel lines, handles, frames), the old "overlap" was 8-bit textures read in the wrong group.
- TBP 0x3FFF = texture loaded at runtime from a shared file (tyre tread, env/reflection maps, calipers).
- Material table (after the node table, 0x40 each, count u16 at 0x32), u16 words:
  w1 = texture index; w2 high byte = paint layer (00 body colour, 01 second layer, FF none), low byte = light/state
  group (0F always, 02..09 light functions); w16 = GS ALPHA register: 0x44 (Cs-Cd)*As+Cd, 0x48 Cs*As+Cd (lights,
  additive), 0x58 Cs*Ad+Cd (reflection pass weighted by the frame-buffer alpha the base pass wrote), 0x54, 0x40;
  w28 = draw flags, bit 0x1000 = alpha blending (decals, badges, glass overlays, lights), 8002 = opaque panels.
  => on non-blending materials the texture alpha is only a reflection mask: exported opaque (`tNN_opaque.png`).
  Batch header vals = material list; vals[0] = base material, the rest are extra passes (env/decal).
- Colour file (sub-file 005): u32 count, entries 0x34: u32 id, u32 name offset (absolute), RGBA (A 0x80) = paint,
  then more colours not decoded (50 50 50 xx, a second RGB, 96 96 96 ...). Names after the table
  (Odyssey: Raisin Mauve Pearl 42 3B 4D, Milano Red, Signet Silver Metallic, ...). Paint-layer-0 materials export
  the texture multiplied by the first paint (PS2 modulate, 0x80 = 1.0) as `tNN_paint.png`; layer 1 is left neutral
  (its colour source is unknown).
- Exports write lodN.mtl (comments: material, texture, paint layer, ALPHA, blend) + PNGs next to the OBJ.
- Tracks: 256 textures, streamed in 64x128 uploads to the same GS address; u16[2] of each entry looks like
  a virtual block address (chunk*0x80 + offset). Not decoded yet.
- File 112 (`other\0112.pc`) holds one 256x256 8-bit texture (sky/env?). Shared tyre/env textures not found yet.

## Next
0. Viewer tools\enthview (D3D11/Vortice, like tdu2view) BUILT 2026-11-22: bin\enthview.exe [volDir]; car list A/B,
   LOD, paint (colour file), part tree, 3D + Textures tabs, export OBJ (= `enth cars` byte for byte) / FBX / glb /
   PNGs; `--shot`, `--ui-check`; checks in work\viewer_check. enth refactor: PcModel.Open/BuildMeshes/WriteObj.
   Colour file found by layout (set B = 003.*, set A = 005.*; 62-byte single-colour files): `enth paints <dir>` 211/211.
   Open: user check in the window + ZModeler; set B slot 16 (12-tri box: proxy?); paint looks dark (colour x tex/0x80);
   tNN_paint.png name has no paint index (second export with another paint overwrites); runtime 3FFF = grey 0.7.
   out\models still stale (old texture base, mirrored).
   EXPORT ALL (2026-11-22): File > Export EVERY car, or `enthview --export-all <vol> <out> [obj|fbx|glb|all] [A|B|all]`
   (ExportAll.cs): <out>\cars_A|cars_B\<car>\obj|fbx|gltf, default paint, every file read back (triangle count,
   face indices, PNGs present, glb Check), report export_all.txt/.tsv. Full run: out\models_all, 422/422 OK, 1.5 GB.
1. Track textures (streamed chunks), shared tyre/env textures, paint layer 1 colour, other colour-file fields.
2. Track names: draw the CSL course line alone (clean outline) and match lengths/shapes.
3. User check of car OBJ in ZModeler (unmirrored now; light slots 9/10 side).
   Debug commands added: gshdr <carsdir>, gsmap <pc>, alphas <pc>; objview [size] writes _vN.png per view,
   ENTH_ZOOM scales the close-ups, ENTH_ALLBUF=1 (diagnosis only).
4. Second AT routine 0x1172D0 and 0x118008 (speed logic) - AT reading is KEPT ASIDE for the user's idea.
