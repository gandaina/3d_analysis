# Changelog

## 0.1.1

- glTF 2.0 export (`.glb`), the format asked for by users: same scene hierarchy as the FBX
  (`car > LOD0 | LOD1 > [wheel_XX | lamp_overlays >] part > part__material`), normals, UV, one material per mesh,
  textures embedded in the file as PNG (no textures folder).
- pgr4view: File > Export glTF (Ctrl+B) and Export all cars of this folder (glTF); `--shot ... --gltf <dir>`.
- pgr4: new commands `gltf`, `gltfall` and `gltfcheck` (rereads `.glb` files and checks indices, normals, bounds,
  node tree and images).
- Checked on every car: PGR4 123/123 and PGR3 80/80 exported and passing `gltfcheck`; node, mesh and triangle counts
  equal to the FBX export (Ferrari 288 GTO: 544 nodes, 395 meshes, 107,802 triangles).

## 0.1.0

- First public release: `pgr4` (CLI exporter: FBX, OBJ, TGA/PNG textures) and `pgr4view` (Direct3D 11 viewer).
- Decoded: `.pak_hrd` container, Xbox 360 tiled DXT1/DXT5/DXN textures, geometry with LODs, normals, UV0, part and material names.
- The viewer asks for the extracted game folder on first start and remembers it.
- Not yet: vertex colour, UV1, node transforms.
