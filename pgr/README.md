# PGR4DEV

Tools to read the car files (`.pak_hrd`) of **Project Gotham Racing 3 / 4** (Xbox 360): a viewer and a command line exporter (FBX, glTF, OBJ, textures).
The repository holds source code only. **No game data is included**: you need your own legally dumped copy of the game.

Italiano: [README.it.md](README.it.md)

## Requirements

- Windows 10/11 (the viewer uses Windows Forms and Direct3D 11)
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) to build (the .NET 9 Desktop Runtime is enough to run a build)
- A GPU with Direct3D 11 support
- The extracted game files (the `Game\Cars` folder of your dump, containing `*.pak_hrd`)

## Build

```powershell
git clone <repo-url> PGR4DEV
cd PGR4DEV
dotnet build PGR4DEV.sln -c Release
```

Output: `tools\pgr4\bin\Release\net9.0\pgr4.exe` and `tools\pgr4view\bin\Release\net9.0-windows\pgr4view.exe`.

## pgr4view (viewer)

```powershell
tools\pgr4view\bin\Release\net9.0-windows\pgr4view.exe [car.pak_hrd]
```

On first start the window is empty and asks for the folder of the extracted game; the cars are searched inside it
(`Game\Cars` is found automatically) and the folder is remembered (`%APPDATA%\pgr4view\folders.txt`).
Later: File > Open game folder (Ctrl+Shift+O), File > Open car file (Ctrl+O), or drop a `.pak_hrd` on the window.

- Mouse: left drag orbit, right/middle drag pan, wheel zoom, `F` frames the visible parts
- Tabs for parts tree (hide/show), LOD 0/1, texture browser
- File > Export: FBX with hierarchy + TGA textures, glTF `.glb` with the same hierarchy (Ctrl+B, PNG textures inside
  the file), OBJ + PNG textures, all textures, or every car of the folder (FBX or glTF)

`PGR_CARS` (folders separated by `;`) adds car folders to the list without the dialog.

## pgr4 (command line)

```powershell
pgr4 fbx <car.pak_hrd> <outDir> [all|lod0|lod1]
pgr4 fbxall <carsDir> <outDir>
pgr4 gltf <car.pak_hrd> <outDir> [all|lod0|lod1]
pgr4 gltfall <carsDir> <outDir>
pgr4 gltfcheck <file.glb|dir>...
pgr4 obj <car.pak_hrd> <outDir>
pgr4 tga <car.pak_hrd> <outDir>
pgr4 help
```

The other commands are research tools used to reverse the format.

Material names are generated automatically; to rename them edit `names\<car>.txt` (created on first export in the
current folder, or in the folder set by `PGR_NAMES`).

## Format documentation

- [docs/FORMATO_PGR4.md](docs/FORMATO_PGR4.md): verified format notes (container, textures, geometry, materials), in Italian
- [docs/Ferrari_288GTO_Analisi_Completa.md](docs/Ferrari_288GTO_Analisi_Completa.md): early analysis, superseded by the file above
- [docs/ferrari_texture_pass.md](docs/ferrari_texture_pass.md): first texture extraction pass

## Status (0.1.0)

Container, textures, geometry, LODs, normals, UVs and part/material naming are decoded. Vertex colour, second UV set and
skeleton/node transforms are not. Scale in metres is verified on one car only. See the table in `docs/FORMATO_PGR4.md`.

## Legal

Unofficial, not affiliated with Microsoft, Bizarre Creations or Turn 10. Do not share game files or models extracted from them.
Code under the [MIT License](LICENSE).
