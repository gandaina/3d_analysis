# TDU2 Xbox 360 formats (verified)

Game: Test Drive Unlimited 2, Xbox 360 (`E:\DEV\TDU_DEV\TDU2_DEV`, read only). Tools: `tools\tdu2` (console, study
commands) and `tools\tdu2view` (viewer). Build each with `dotnet build -c Release -o bin` in its folder.
Everything is big endian (the PC version is little endian).

## 1. Bigfiles (`bigfileN.big` + `bigfileN.map`)

- `.map` = XMBF (binary XML): header `XMBF`, 0x01010000, string pool @0x1C, schema @+0x0C, data @+0x10.
  Schema: Directory { Version, Hashcodes UINT64[], Files File[] }, File = { UncompressedSize, CompressedSize,
  BigfileOffset } (3 x UINT32). Data: +4 hash count, +8 hash offset, +12 file count, +16 file offset (relative to data).
- Payload = XMem LZX raw frames (0xFF + u16 out + u16 in), **window 512 KB**. Default xcompress parameters fail/crash.
- 3 bigfiles, 11,544 entries, 11,544 decompress.

## 2. BANK (`.bnk`, big-endian twin of the PC KNAB)

- Section = u32 length + u32 crc + payload. Header: 0x08 `BANK`, 0x20 block 0x20, 0x24 block 0x1000, 0x28 count,
  0x2C year, 0x30 sizes, 0x34 type map, 0x38 tree, 0x3C order, 0x44 data.
- Sizes: count+1 slots of 20 bytes { offset, size, u64 tag, u32 }. Tree: dir = (-nameLen, children, name); a dir
  named `.ext` gives the extension to its children; file = (len, stem); 0 = end. Order: slot per tree leaf.
- 9,682 banks, 142,315 files, real paths `d:/eden-prog/games/testdrive2/resources/5prepared/xenon/euro/...`.
- `GameIndex` caches the index in `%LOCALAPPDATA%\tdu2view\index_<hash>.tsv`.

## 3. REAL resource files (.3dg .3dd .2dm .2db)

- 16-byte file header (version, 0, size, tag reversed e.g. `GD3.` = .3DG); chunks: tag (reversed), 0, size, header size.
- Names: 8 bytes = swapped u64 (read backwards). Names longer than 8 chars are hashed: first bytes are not ASCII.

### .3dg geometry
- GEOA { HASH (name8, GEOM offset), GEOM { PRIM } }, VBA. { DXVB }, IBA. { DXIB }.
- PRIM: [0] DXIB offset, [1] DXVB offset, [4] material index << 16 | 0x400, [7] vertices, [10] indices.
- DXVB: +0x10 count, +0x14 declaration: 12 (count, type) pairs in fixed slots: 01 position, 09 normal, 02 colour,
  (unused), 0E uv x k, 16 tangent, 09 binormal, 11 bone indices (4 bytes), 12/13/14 bone weights (1/2/3 floats). +0x2C layout. Data at +0x30.
  - Stream 0: position half4 (w = 1.0) + per layout: 0x4001 nothing, 0x4002 bones, 0x4010 uvs, 0x4020 uvs + bones,
    0x4008 = billboard sprite (police lights: slot 1 type 0x0B = half4 corner offset + uv; colour in stream 1; not drawn).
  - Stream 1: normal (DEC3N, x in the low bits), colour ARGB, [uv half2 x k], tangent, binormal.
- DXIB: +0x10 count, +0x14 0x01000000 = strips with FFFF restart (fans are written as strips with a repeated centre).
- 111/111 cars: 0 warnings.

### .3dd scene
- MBNA { MBNK = material keys per instance, one per prim }, OBJA, INSA { HASH, INS. }, HIEA { HASH, HIE. }.
- INS.: 4x4 matrix (row vectors), +0x44 MBNK offset, +0x50 OBJA HASH entry of the object.
- HIE.: +4 INS offset, +8 flags, +12 parent HIE. World = local * parents. LOD = BODY_HR / BODY_MR / BODY_LR.
- Rims: own model `vehicules/rim/<make>/<car>_f_NN` (3dd without HIEA), placed on `D_RIM_xx` (scale 1.3).
  Tyres: `vehicules/common/common_maps/tire.3dg`, object `T_<inch>P` from the rim radius, on the `TIRE_` nodes.
  Tyre prim `T_F_*` = flat disc over the outer face (speed blur cap): not drawn.

### .2dm materials
- MATA { HASH (key = MBNK value), MAT. }. MAT.: +0x10 name, +0x20 label, +0xC0 4 RGBA, +0x10C slot count, slots at
  +0x110 x 0x20 { slot name8 (DETAIL, NORMAL, GLOSS, REFLECTION, ...), texture name8 = .2db header name }.
- Then a parameter table (16-byte entries name8 / 0x0002000x / 0x00100000) and one float4 per entry:
  RAMPCLR1 (main colour), RAMPCLR2, RAMPCLR3 (paint shader only), SPECPARM, MATPARAM, ENVCOEFF ...
- `<car>_color.2dm` = the game's paint list (e.g. 38 for the RS6). Shown colour = mean of RAMPCLR1 and RAMPCLR2
  (approximation of the 3-colour ramp).

### .2db textures
- +0x20 name8, +0x28 width, +0x2A height, +0x2F mips, +0x30 format: 0x84 DXT1, 0x88 DXT5, 0x90 A8R8G8B8,
  0xC4 / 0xC8 cube maps. Pixels at 0x1000, Xbox 360 tiled, 16-bit swapped. All 39,289 game textures use these 5.
- Texture lookup: by name8 key, nearest folder to the model first. RS6: 98/98 slots found; all cars 45,154/45,154.

## Open points
- Convertible roofs (HANIM_S, skinned on hardtop.anm "ANM!" bones): rest pose = roof closed, drawn and exported as is; the animation (11 tracks, time + quaternion keys) is not read.
- Tyre choice by rim inch is a guess (car data not read); RS6 gets T_22P.
- Paint ramp shading approximated; tyre DETAIL is a packed map (not used as colour).
- Interior `_i` model has dashboard fans under the bonnet (hidden by the body).
- 3 cars have no rim folder (e.g. generic/coupe).

## Export (tdu2 export / exportall, viewer File menu)
- FBX 7.4 binary (TGA next to it), glTF .glb (PNG inside), OBJ for ZModeler (one file per LOD, PNG). Writers in
  tools\shared (copy of PGR4DEV / Gran Studio, keep in sync by hand). Hierarchy: car > LOD0/1/2 > game scene nodes
  (rims / tyres under D_RIM_xx / TIRE_xx, interior under LOD0 > INTERIOR) > mesh per prim "<instance>__<material>".
- Same skip and colour rules as the viewer (tools\tdu2\LookRules.cs). FBX material names made unique.
- exportall 2026-11-14: 111/111 cars, FBX + glb + OBJ, every file re-read with the same counts.
