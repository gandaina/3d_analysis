# Ferrari Studio (Test Drive: Ferrari Racing Legends, Xbox 360)

Run `Avvia.cmd` (→ `Studio\FerrariStudio.exe`). Needs the .NET 9 Desktop runtime. **No Python, QuickBMS or Blender**: everything is C# inside the exe. The original BFF archives are only read.

- **AUTO** tab: the vehicle `.bff` files of `PakFiles\Vehicles` (double click to open). Cockpits (`*_Cockpit.bff`) open as models. Liveries (`*_Livery.bff`) open as texture sets.
- GPU viewport (Direct3D 11, the same renderer as BlurViewer and Gran Studio): MSAA 4×, reflections, transparent glass, wireframe. LOD A/B/C/all; parts can be switched on and off.
- Textures tab with preview; export OBJ+MTL+PNG or glTF 2.0 (+BIN+PNG); PNG snapshot.
- CLI: `--info <bff>`, `--shot <bff> <png> [lod] [yaw] [pitch] [wire,flat,notex,noaa]`, `--export <bff> <obj|gltf> [lod]`.

## How it reads the data

- **BFF** (`PAK `): RC4-encrypted table of contents, 42 bytes per entry. Each archive uses one of the 19 keys of key set 2 in `nfsshift.bms` (Luigi Auriemma); the tool tries them in turn. Every entry is RC4 + raw XMem LZX (`shared\XMemLzx.cs`). The output is byte-identical to the QuickBMS extraction.
- **Names**: 64-bit UID hash (ported from PCarsTools, MIT) of the file names referenced inside the archive's own bmt/bml/vhf/xml.
- **MEB**: big endian; on Xbox each vertex property header is followed directly by its data. Normals are computed (the X360 files have no float normals).
- **BMT** (binary XML): the shader (`bodywork.fx`, `glass.fx`, `wheels.fx`, `tyres.fx`, `vehicles_basic.fx`) and the texture parameters. The paint colour comes from the `COMMON_PAINT` texture, not from a guess.
- **XTX**: Xenos texture (52-byte header + tiled data), DXT/DXN/8888 plus 8-bit grey.
- **VHF**: node matrices (offset + quaternion). The game is left-handed; the tool mirrors Z once, so the exports are right-handed and not mirrored.
- Not drawn: `_dmg` damage variants, light flare billboards, the `zprime.fx` depth-only occluder of the cockpits.

Tested: 156/158 BFFs in Vehicles open. `VehiclesGlobal`/`VehiclesPersistent` hold data only (no models or textures).

The old Python version (`App\`, `Standalone\`, `*.py`) is kept untouched for reference.
