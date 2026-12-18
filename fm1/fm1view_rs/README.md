# fm1view (Rust)

Rust port of `..\fm1view` + the parts of `3d_analysis\common` it uses: Forza Motorsport 1 (Xbox) car viewer.
Direct3D 11 through the `windows` crate with the SAME HLSL as `common\Rendering\Renderer.cs`; window = winit,
UI = egui drawn on D3D11 (`egui-directx11`). Decoders from `..\fm1rs` (library).

FM1 leaves the common C# base with this port (user decision 2026-11-28): changes to `common\` must be redone here.

```
fm1view [data folder]                                    the window
fm1view --shot <data folder> <car search> <out.png> [--lod N] [--pick paint=N|text] [--size WxH] [--yaw D]
        [--pitch D] [--dist F] [--wire] [--flat] [--no-tex] [--no-alpha] [--no-env] [--no-occlusion] [--aa N]
        [--hide part,part]                                off-screen render + <out>.txt report
```

Build: `cargo build --release` -> `target\release\fm1view.exe` (no console window in release; use
`Start-Process -Wait` to get the exit code of `--shot`).

## Sources

| File | Port of | What |
|---|---|---|
| src/game.rs | fm1view\Fm1Game.cs | data folder, car/wheel list, shared archives, open a model |
| src/car.rs | fm1view\Fm1CarModel.cs | LODs, paints, materials, livery fill, scene build, report |
| src/scene.rs | common\Scene.cs | neutral scene model |
| src/camera.rs | common\Rendering\OrbitCamera.cs | orbit camera + System.Numerics matrices |
| src/gpu.rs | common\Rendering\Renderer.cs | D3D11 renderer, same HLSL, MSAA, WARP fallback |
| src/view.rs | common\Rendering\SceneGpu.cs | scene -> GPU meshes/textures, draw list |
| src/shot.rs | common\Headless (Shot) | --shot |
| src/app.rs | common\Ui\ViewerForm.cs | the window |

## Status

Phase 1 (2026-11-28) DONE: window (menu, toolbar, group combo, search, car list, LOD and Paint pickers with swatches,
part tree with ticks (part ticks survive LOD/car changes by key, mesh ticks reset on a car change), selection
highlight, 3D view, Textures tab as a list, status bar), shortcuts (Ctrl+Shift+O, Ctrl+W, Ctrl+T, Ctrl+Shift+A, Ctrl+R,
F, S), orbit/pan/zoom/double click, settings ini (`%APPDATA%\3d_analysis\fm1view_rs\settings.ini`), `--shot`.
Check: `--shot abflugrx7` vs the C# fm1view: same 71 meshes / 10,143 triangles / box / paint; image differs in
269 of 921,600 pixels (MSAA edges).

Phase 2 (to do): exports OBJ / FBX / glb + textures with read-back, Export every car, Textures tab preview and
Ctrl+S, `--shot --export`, `--ui-check`, `--export-all`.
