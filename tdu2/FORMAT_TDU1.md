# Test Drive Unlimited 1 (Xbox 360) - differences from TDU 2

Same engine as [TDU 2](FORMATO_TDU2.md): BANK files, scene (.3dd) and textures (.2db) are read by the same code.
Checked on the full game: 465 vehicle banks, 99 cars and bikes, 21,676 texture slots, none missing.

- **Files**: no bigfiles. `EuroZ\Bnk\**\X.bnk.zc`, in an extracted folder or inside the Games on Demand package
  (`Data0000`...: one hash block, then groups of one hash block and 0xCC data blocks of 4 KB, holding an XDVDFS disc image).
- **.zc**: ".ZC\0", u32 size, then per 65,400 bytes { u16 packed size, zlib stream }. Big endian.
- **BANK**: 16-byte size records (20 in TDU 2).
- **.3dg** (version 3.3): the PRIM holds the description: payload words [2] DXIB, [3] DXVB, [6] material index, [9] vertex count,
  [11] index count; 12 slots of { count, type, 0, 0 } at +0x40 of the chunk: 00 float3, 0B half4, 02 colour, 0E half2. Buffers hold
  only data, starting at the first multiple of 32 after their 0x50-byte header; each stream is whole, one after the other.
  Strips with FFFF restart.
- **.2dm**: MAT. is short: four colours at +0xA0 (the third is the diffuse), D3D blend factors at +0x28 / +0x29 (2 1 opaque,
  5 6 alpha, 5 2 added, 9 1 multiplied), alpha test at +0x25 (0 = on) with its reference at +0x27, and a pointer at +0xE0 to PAR.,
  which points at +0x54 to LAY. with the texture slots. Without a DETAIL texture the tested alpha comes from GLOSS.

## Names (both games)
8-byte names are made by adding character i to byte i % 8, so names over 8 characters fold onto their first letters
("BUMP_F_HR" starts with B + R). They cannot be unfolded alone: `Names.cs` accepts a candidate only when its key is the same.
Candidates are the game's file names, the parameter words found in the ZModeler 2 filters, and part + side + LOD combinations.
For the very short folds more than one word can give the same key: the list keeps the sensible one.

## Open points
- Paint colours: the models carry one placeholder colour; the list is in the game's database (not read).
- Some rims are named after a family or tuner: the viewer then offers every rim of the make.
- Tyre size is picked from the rim's radius.
- Audi A3: a body panel (`PAINT_P`) covers the wheels; what hides it in the game is not known. Untick it in the part tree.
- About 900 rare names (over all cars and parts) stay unresolved and show a `?`.
