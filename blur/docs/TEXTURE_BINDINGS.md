# BLUR (X360) `.model`: materials and texture bindings

Research notes, 2026-11-14. Verified on `audi_s3_stock` and `audi_r8v10_stock`. Offsets are for `audi_s3_stock.model`.

## Texture list

- **Header textures** (scene start, after the fx list): count, then records `name, hash, AR AR 0 len name2, …, XDS`. They are the shared assets (paintdent, tyrewall, tyretred, tyretred_bump_nrm, breakdisc, plate such as cali_02/spain10, smashedglass_nrm, carbonfibre).
- **Car textures** (Render scene, after the second `RenderListNode_Common`): one group per texture. A name record (`AR02 AR00 0 len name …hash`) holding a 16×16 image is followed by 10 mip slots `AR AR 0 k next` (k=0..9; `next=1` = data present). The slots store the mip chain from small to **full size**. The old `_level_NN` names were the tool's own invention; the full texture is the largest level.
- A group can have no name record: R8 has the engine's missing-texture grid in the slot of `audir8_nrm` (the export log in `MtaDbg` says that file was not found). It is exported as `unnamed_<offset>`.
- The name hash (4 bytes after the name) occurs only in the texture's own record.

## Material blocks ("state blocks")

After `RenderListNode_Common` + `InstanceReset`: `0x2F` (47) blocks, i.e. `InstanceReset` + pairs per shader:
`AR len fx.fx, AR nParams, nParams × (AR len name, type, count), valueSize, align, AR n, n × u16 offset, u32 fxIndex`.
Types: 7 = texture (4 bytes), 6 = float × count, 9 = node reference (serialized as `AR idx 1`, 12 bytes).
`fxIndex` matches the fx list at the top of the scene (S3: veh_Light_c = 21, veh_Light_c_h = 20).

## Value pool

Right after the mesh table: `AR 0 AR 0 AR 0`, `entries` (S3 0x46 = 70), a second word (0x630), then entries `key, values`. `key − 1` is the block index, and values follow that block's layout. From entry 3 on, the pool parses with exact sizes to the end (S3 67/70, R8 54/57). The first three entries (tokens `0 1 0 1 2`) are not understood.

Mesh record bindings (32 bytes each, count at mesh+168): `AR kind a b offset 0 AR last 0`. kind 0 = vertex stream (a = stream index, offset in bytes). The `last` word of each binding is a **pool entry index** (S3 exterior: 1 = texture values, 2 = shared, 3 = its SH node; brake discs: 4 = texture values, 5–8 = one SH entry per wheel).

## Open: slot → texture

The texture values are slots numbered by first use (S3 0..14 = 7 header + 8 car textures; R8 0..15 = 8 + 7 + the missing-texture grid). The roles fit unambiguously, for example on the S3:
light textures = 6 → audis3_2 (lights atlas), interior meshes = 5 → audis3_1, plate (veh_Neon) = 9 → cali_02, glass/grille mesh = 8 → audis3_alpha, Dent on every paint = 0 → paintdent.
None of these orders reproduces that numbering: file order (header then car, or car then header), name hash order, alphabetical order. The table that maps slot to texture has **not** been found yet. Until then, only the Audi S3 has a (hand-made) material profile; other cars render untextured.

Tools: `BLUR_BIND_DIAG=1` prints every mesh's bindings; the scratch harness (`blocks`, `pool`, `tt`) is described in the session notes.

## 2026-11-14 late: all 81 cars textured (role resolution)

Corrections and new facts (tools: `BlurViewer --lab pool|slots|survey|mat|texlist <model>`, parser in `MaterialPool.cs`):

- **Pool keys are block indices directly**, not key − 1. With that, the pool parses from its first entry (key 0 = InstanceReset) to the end on every car; the "first three entries not understood" were this off-by-one. Header = u32 count, u32 size, then entries; found as the longest complete parse (short complete parses happen by chance in other data).
- Texture values are **slots = texture references** numbered by first use. Two slots can point at the same texture (Camaro: two `Paint.Dent` slots, 15 textures for 16 slots), so slots ≥ textures; 52/81 cars have exactly one slot per texture, the rest have 1–6 extra references.
- No slot → texture table exists in the model: permutation search (u8/u16/u32, strides 1–24), hash search (both endians), StrTab, MtaDbg, the second InstanceReset scene: nothing. Car textures are written roughly by size, header textures in the library's order.
- Viewer rule (`CarMaterials.cs`): each colour slot (`g_MeshTexture`, light `g_sOffTexture`) is resolved by **role** = shader family + parameter + part classes using it:
  disc → *disc*; plate → `^[a-z]+_?\d\d$` (else atlas test); tyre (no interior/light parts) → wall/tread by mean |normal.x| of the tyre meshes (two slots: highest = wall); glass/alpha family → *alpha* / *glass* (glass meshes never show another map); paint → livery decal *liv*, else the most transparent car texture (> 30 % alpha 0), baked over the preview paint colour; matt body → *bonnet* / carbonfibre;
  everything else → the car's own **atlas** with the best UV match: 70 % seam match (vertex pairs with the same position and different UVs must have the same colour; ratio to random pairs, a flat texture counts as no information) + 30 % coverage (UVs on non-background texels); coverage alone when no atlas has seam information.
- Checked by eye on a contact sheet of all 81 cars (work\shots\sheet.png). Doubt: Opel Astra glass shows its `*_alpha` map with crack-like content.
- xcompress64.dll can crash the process (access violation) on a chunk that looks valid (three Camaros). Texture decoding now runs in a child process (`--model-textures-safe`); a crash skips that one texture (`_skip.txt` in the cache folder) and the child runs again.
