# PS3 Ferrari Studio (Ferrari: The Race Experience, PS3 BLES01453)

Run `Avvia.cmd` (→ `Studio\PS3FerrariStudio.exe`). Needs the .NET 9 Desktop runtime. It opens `PS3_GAME\USRDIR\FER\PS3\BURN\CDFILES.DAT` (next to `ARCHIVE0.AR`) read only and lists the 34 cars; double click opens one. GPU viewport (Direct3D 11, the same renderer as Ferrari Studio and BlurViewer), parts list, textures tab, OBJ/glTF export, PNG snapshot.
CLI: `--info <CDFILES.DAT> <CAR>`, `--shot <CDFILES.DAT> <CAR> <png> [yaw] [pitch] [flags]`, `--export <CDFILES.DAT> <CAR> <obj|gltf>`.

Tested: all 34 cars open with no warnings (the 550 Maranello was the reference car).

## Formats (worked out 2026-11-14)

- **CDFILES.DAT / ARCHIVE0.AR**: index reader kept from the earlier tool (`fil3` v5, as in Technyx by PredatorCZ).
- **ARC3** (Eutechnyx Arcbank, big endian): "ARC3", entry count. Compressed banks: at 0x74 the word 3, then little-endian packed size, unpacked size, block count, block sizes; raw deflate blocks of 64 KiB unpacked from the next 0x80 boundary (a block as big as its output is stored). Stored banks start at 0x80.
- Entries (16 bytes): hash, offset (from the end of the table), name offset (into the 0xFD names entry), type<<24 | size. Types as in Technyx: 01 texture, 02 material, 07 primitive, 09 mesh, 0F index buffer, 10 vertex buffer, 1C attachment, 1D model, 34 referenced texture.
- **Vertex buffer**: 44-byte header (count; stride at +36), then position f32×3, RGBA colour, CMP normal (11/11/10), UV half2 at +20.
- **Mesh**: bbox, primitive count at +28. **Primitive** (128 bytes): material, vertex buffer, index count, 8 bbox corners; the matching **index buffer** is u32 count, u16 type 5 (triangles), min/max vertex, u16 indices. The vertex buffer of each primitive is chosen by checking that its vertices lie inside the primitive's stored bbox.
- **Model** (0x1D): 4×4 matrix (the interior is authored Z-up). **Wheel1..4** attachments: hub matrices. The rim bank (`_ALLOY_0`) is authored in place at Wheel1, so it is moved back to the hub and mirrored on X for the other side. Brakes come from `_BRAKES_0`.
- **Material**: parameter table (count in word 13, records from word 14), then the texture list `count, 0, indices…, FFFFFFFF`. The indices count the bank's 01/34 entries; 34 entries are looked up by name in `<CAR>_TEXTURES.ARC`.
- **Texture**: 32-byte GCM header (format 0x86/0x87/0x88 = DXT1/3/5, width/height at +8/+10), linear DXT data.

## Preview choices (not game data)

- Paint: the body materials use small swatches (`Body-Front.png` …) that are neutral grey; in game the player picks the colour.
- Tyres: in the wheel banks the untextured materials are the tyres, with white vertex colours and no texture in the car data; they are shown dark rubber.
- Untextured materials use the average vertex colour.
- Known: some decals (e.g. on the 458 bonnet) show dark patches; `_X` banks (lower LODs) and upgrade rims (`<CAR>1_ALLOY`) are not shown yet.
