# Juiced 2: Hot Import Nights (PC) - formats

All little endian. Checked on the full game: 94 car archives, 183 hierarchies, 91 cars listed and exported.

## Archives: X.jfshdr + X.jfs
`.jfshdr` = u32 count, then 24-byte entries sorted by hash: { hash, offset, packed size, size, align (4), compressed }.
`.jfs` = the data, zlib when compressed. Names are not stored, only hashes.

**Name hash** (game exe 0x642510): upper-case name of n characters; sum over i < n-1 and j >= i of
(c[i]+7)(c[i]+i)(c[j]+j)(c[j]+19), modulo 2^32, then modulo 4,000,000,000.

| Path | Content |
|---|---|
| `mesh\X.d9m` | mesh |
| `mesh\mats\X.pmd` | material (text) |
| `textures\X.ddt` | texture |
| `models\<CAR>_STOCK.boh`, `_TUNE.boh` | node tree of the car, and of the workshop's x-ray view |
| `mesh\X_ocd.ocd` | occlusion (not read) |
| `cardefs\CarDef_<CAR>.txt`, `cardefs\CarDefs_07.txt` | pieces and kits of a car, list of the cars (in `scripts.jfs`) |

A car's files are in `cars\<car>.jfs`, the common ones in `cars\shared.jfs`. `cars\lo_*.jfs` is a second, lighter set.

## .d9m mesh
u32 index count, u16 indices; u32 sub-mesh count; per sub-mesh a 0x68-byte header { name[32] = material, first index
@0x20, count @0x24, list flag @0x28 (0 = strip) }, u32 n and n D3DVERTEXELEMENT9, u32 stride, u32 vertex count, vertices;
44 bytes at the end. Position float3, normal half4, uv half2. Centimetres, left-handed (front left wheel at -X, front +Z).

## .boh node tree
Node = name[32], 4x4 matrix @0x20 (translation in the 4th column), flags @0x60, mesh[32] @0x64 ("NONE"), u32 size of extra
data @0x84 and the data, u32 child count, children.

## .pmd and .ddt
`.pmd` = text lines `{type} name = value` after "Material Program". `.ddt` = 0x2C-byte header
(FourCC, width, height, mip count, seven more words) then DXT1 / DXT3 / DXT5 / ATI2 mips down to 1x1.

## Compiled scripts
02020202, u32 offset of the types, u32 offset of the values, string pool; one type character per value (s, f, i, newline),
4-byte values; strings are file offsets. Every `CarDef` and the catalogue (hash 0x0D62E011: 163 WHEEL, 15 SEAT, 12 STWHEEL lines) are in this form.

## How a car is put together
- STANDARD lines give the stock piece of each slot; CUSTOM, WIDEKIT and WIDECOMP lines the others. A custom piece takes the
  place of the mesh on the stock piece's node; pairs use the suffixes `_L _R _FL _FR`. A rear bumper brings its exhaust.
- Paint is set at run time (the colours in the `car` materials are placeholders): palette in `CarDef_None.txt`.
- `BACKFACED_POLY` repeats a panel from the inside; `NO_BUMPERS`, `NO_SSKIRTS`, `*_DEAD` show when a piece is broken or
  missing; `LIGHTSON`, `BRKLIGHT` are the lit lamps. All are hidden at the start.

## Wheels and tyres
- All rims are modelled for one section: bead radius 25.66 cm, whatever their real size.
- `TYRE_PROFILE` (hash 0x09B1C70B in `cars\shared`): name (16 bytes), 16 zero bytes, 4x4 matrix, u32 3, u32 knots (13), then per knot
  point, handle in, handle out (3 floats each): cubic Bezier section, x across (outer bead at -X), y radius, cm.
- `physics\X.txt` (compiled script): one `[BeginWheel]` block per axle, with `Location FRONT|REAR` and `TyreCode 225/45R17`.
- The game (exe 0x46E1E6) scales the rim by inches / (bead x 0.7874) in radius and mm / (half width x 20) across, and gives the shader
  `g_fTyreExtra` = (mm x aspect x 0.1 - modelled side wall) / radius scale: only the side wall is stretched.
- Material `toyo_tyre`: black, normal map `TOYO2_SKIN_NM_NEW` (u across the section, v twice round the wheel).

## Bought seats and steering wheels
- `STWHEEL X`: mesh `X` takes the place of the one on the car's STWHEEL node.
- `SEAT X`: meshes `X_FL` and `X_FR`, modelled in the space of one car. The game (exe 0x4760AC) moves the left one by the DRIVER_SEAT node
  (its x taken negative) plus (34, -35, 0) cm, the right one by the same with x negated.
