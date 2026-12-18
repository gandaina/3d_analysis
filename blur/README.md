# BlurViewer (Xbox 360)

WinForms desktop viewer for the extracted Xbox 360 edition of BLUR. It recursively catalogs the extracted game, inspects PAK2 indexes, extracts selected or filtered archive entries, classifies known file families, and shows their headers.

## Run

Open `BlurViewer/BlurViewer.csproj` in Visual Studio 2022 or run `dotnet run --project BlurViewer/BlurViewer.csproj` on Windows with the .NET 9 Windows Desktop runtime. By default the app looks for `E:\DEV\X360Ext\Blur_Extracted`; pass a different extracted root as the first command-line argument.

## Findings so far

- The Xbox 360 archives start with `PAK2`; representative files include `cache/root.pak`, `cache/root_streaming.pak`, and `cache/gamedata.pak`.
- Level folders contain `.level`, `.levelrender`, `.levelphysics`, and `.levelstream`. `.level` files look like tagged/serialized objects; `.levelstream` is a separate large archive.
- The extracted `Ui/movies` folder contains Bink `.bik` videos. No loose sound files were found in the initial extension inventory; audio assets may be inside archives.
- Existing PGR4 and GTViewer projects provide useful UI/rendering patterns, but their parsers are game-specific and cannot decode BLUR assets directly.
- PAK2's encrypted names table and big-endian directory table are parsed. The `--pak-index` command dumps an index, and the UI can browse entries.
- `--pak-extract-all <archive.pak> <output-directory>` unpacks a whole PAK2 archive while preserving paths and records failed entries in `_extract_errors.tsv`. The Xbox LZX frames are decoded by `shared\XMemLzx.cs`.
- The Audi S3 model `\\models\\vehicles\\audi_s3_stock.model` was extracted again from `root.pak` and its SHA-256 matches the earlier sample byte for byte.
- The eight unique cache PAKs have been unpacked to `exports/unpacked_paks/` (the two `root_streaming.pak` copies are identical). The extraction produced about 1.37 GiB. `exports/pak_contents_inventory.txt` summarizes file counts and types. `root.pak` yielded 3,388 files; 22 model entries failed at later LZX blocks and are listed in `exports/unpacked_paks/root/_extract_errors.tsv` for targeted follow-up.
- A raw-entry workaround is also handled for the different payload framing observed in `gamedata.pak`; the first `.bin` and `.aid` entries have been extracted with sizes matching their PAK directory entries.
- Extract an individual selected entry from the UI, or filter the PAK list (for example `.model`) and use **Estrai risultati filtro…** to extract the visible results while preserving their internal paths.
- The `.model` inspector recognizes the `360 Model` tagged container and reports the `MdlDat` and `Render` section tree, including offsets and byte lengths. The UI classifies `.model` and `.texture` assets separately.
- To browse vehicles, open `cache/root.pak` and filter for `models\\vehicles\\`; for example, `\\models\\vehicles\\audi_s3_stock.model`. Use **← Indietro** to return to the game file list, or clear the filter to show every PAK entry again. The sample Audi model has been extracted to `exports/audi_s3_stock.model`.
- The UI uses explicit dark row, header, selection, toolbar, and details colors, with a dedicated `← Indietro` action when browsing into a PAK. Select a `.texture` or `.model` and use **Esporta mappe PNG…** to decode its image payloads.
- Xbox 360 Xenos tiled textures are decoded with the XDS/Xenos code adapted from the local Forza Studio source. Vehicle material textures use an additional serialized, aligned, multi-chunk XMem/LZX layer; this is now decompressed before untile/endian conversion and DXT decoding.
- Audi S3 vehicle pass: 49 PNGs (named material textures and their resolution variants) are in `exports/audi_s3_final/`. They include the 512×512 interior and exterior atlases, lights, instruments/grilles, alpha/damage maps, 1024×1024 scratch and broken-glass maps, normals, tires, brake disc and license plate. `exports/audi_s3_final_textures.png` is the visual contact sheet.
- **Analisi binaria modello…** writes a report for a selected `.model` (also works directly from a PAK entry); `--inspect-model <file.model> [report.txt]` provides the same operation on the command line. The Audi report is `exports/audi_s3_stock.binary.txt`.
- Binary findings for `audi_s3_stock.model`: `Scene` starts at `0x36B2`; metadata are big-endian; 13 vertex definitions, 12 vertex streams and 2 index streams. The 99 mesh records were parsed and every face/vertex range validates against its selected streams. `exports/audi_s3_verified_mesh_ranges.obj` contains 99 named mesh groups, 31,326 emitted vertices, UVs and 31,099 triangles. `exports/audi_s3_verified_mesh_ranges.png` shows the plausible Audi silhouette from top, side and front.
- A public Blender importer describes related model, vertex, face, and mesh records, but it does not directly handle this tagged Xbox 360 file. Schema reference: [BlurImportExport by TimberStalker](https://github.com/TimberStalker/BlurImportExport) and its [format discussion](https://reshax.com/topic/278-blur-by-bizarre-creations-model-levelstream/). The add-on is not bundled in this viewer.
- A ResHax thread describes the PAK2 layout and the Xbox decompression obstacle: [Blur (xb360) .pak/PAK2, .levelstream/ARCH](https://reshax.com/topic/9539-blur-xb360-pakpak2-levelstreamarch/).

## Next work

1. Replace the explicit Audi material reconstruction profile with a complete parser of render-state texture bindings and game shader parameters.
2. Verify lower LOD surfaces against a reference: ranges validate but coarse meshes show angular surfaces.
3. Continue on other cars only after the Audi material path is verified.

## Audi 3D viewer (2026-11-14)

Double-click `Apri Audi 3D.cmd` to open the Audi directly. In the main browser select a `.model` and choose **Apri 3D…**. Drag to orbit, wheel to zoom, **Centra** to reset. The parts list isolates and frames individual meshes; **Esporta OBJ / glTF…** exports the whole selected LOD. **← Chiudi 3D** returns to the browser (or exits the standalone preview).

The C# reader now decompresses the original model's vertex/index buffers directly, discovers mesh records and declarations, checks every range, reads element names and applies stored element matrices. These matrices already contain vehicle-space translations; applying the parent translations again would misplace wheels. Mesh element IDs are the low 16 bits of the packed field; the high bits contain flags. Four LOD ranges are available: 31,099 / 19,625 / 11,416 / 5,461 triangles. UV channel 0 is exported from the first two half components. Materials/textures and game shader effects are not yet reproduced; UV appearance is not yet verified. Only Audi S3 has been validated.

`exports/audi_s3_assembled_lod0.obj` through `lod3.obj` and their PNG previews were generated from the original model using this reader. The older `verified_mesh_ranges.obj` predates assembly and should not be used as the final export.

CLI: `dotnet publish/BlurViewer.dll --model-obj exports/audi_s3_stock.model exports/audi_s3_assembled_lod0.obj 0` also saves a PNG using the same depth-buffer renderer as the UI. `--model-preview <file.model>` opens the standalone interactive viewer. Temporary extraction/CAB files stay beside the executable on E: and are removed after use.

### Smooth shading, textures, AA and portable exports

The C# reader decodes original Xenos HEND3N normals: signed 11/11/10 components in a big-endian word. The mean absolute alignment with Audi LOD0 triangle normals is 0.9874 across 31,099 triangles (the incorrect signed 10/10/10 interpretation scored 0.4258). Normals are transformed with the inverse transpose; existing vertex splits preserve authored hard edges. Preview lighting interpolates normals per pixel. Triangle winding is aligned to the stored normals for export.

**Smooth**, **Texture**, and **AA 4×** can be toggled independently. Antialiasing renders at twice the width and height and averages four samples per output pixel; orbiting uses native resolution and restores AA on release. Texture sampling is bilinear. Glass has approximate transparency. The Audi material profile uses extracted color atlases, tire, brake and plate maps; it reconstructs diffuse bindings from shader/part identities and is explicitly provisional. Paint color, metallic/roughness and glass values are preview choices, not recovered original shader constants. Damage, normal-map effects and game reflections remain unsupported. Texture cache is keyed by the model SHA-256 and lives beside the executable on E:.

OBJ export writes `vn`, UVs, smoothing declarations, `.mtl` and a sibling texture directory. glTF 2.0 export writes `.gltf`, `.bin` and PNGs with relative URIs, normals, UVs, PBR materials and alpha modes. Keep each export together with its BIN/MTL and texture directory when moving it. The glTF writer follows the [Khronos schema](https://github.com/KhronosGroup/glTF/tree/main/specification/2.0/schema).

Latest exports: `exports/audi_s3_rendered/audi_s3_lod0.obj` and `.gltf`, plus LOD1–3 and PNG previews. Run `dotnet publish/BlurViewer.dll --verify-3d exports/audi_s3_stock.model exports/audi_s3_rendered` for C# checks of finite unit normals, UVs, index bounds, OBJ counts, glTF buffer/accessor sizes and alignment, and referenced texture files. The renderer comparison checks that smoothing, AA and texturing each change the image. Results are saved as `verification.txt`; this is a targeted structural check, not a full Khronos validator or a claim of exact game-material fidelity.

## 2026-11-14 evening: all cars, GPU viewer

- **LZX:** PAK and model chunks are native XMem streams, decoded in process by `shared\XMemLzx.cs` (plain C#, same output as Microsoft's library on every chunk compared). Neither `xcompress64.dll` nor 7-Zip is needed any more.
- **Geometry, all 81 vehicles × 4 LODs (324/324):**
  - stream type 0 = stored (13-byte header, raw buffer), seen on a 72-byte Opel Astra stream;
  - position type `0x6` = 3 big-endian floats (Hummer H2 rat); UV accepts `0x8` (2 halves) besides `0x9`;
  - mesh word `+12` is the topology (0 list, 1 strip). Each model has one index buffer per topology, but the file order varies (Foose 69: lists first) and word `+16` does not follow it; the buffer is chosen per topology by validating every range and index of all LODs;
  - **handedness:** the game is left-handed (front +Z; parts named `*_left` and the LHD steering wheel at -X). The reader mirrors X once so OBJ/glTF and the viewer are right-handed. Exports made before this are mirror images (plate text reversed).
- **Viewer:** Direct3D 11 (Vortice, derived from Gran Studio's renderer) replaces the CPU rasterizer: 4× MSAA, studio sky reflections driven by metallic/roughness, premultiplied glass, floor contact shadow, wire overlay, pan/orbit/zoom. `--shot <model> <png> [lod] [yaw] [pitch] [wire,flat,notex,noaa]` renders off screen.
- **UI:** index reading, extraction, PNG export, reports and 3D loading run off the window thread (the window used to hang). Double click opens a `.pak` index or a `.model` in 3D.
- Still open: materials are reconstructed for the Audi S3 only; other cars are grey.
