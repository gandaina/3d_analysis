//! The window: port of common\Ui\ViewerForm.cs on winit + egui, drawn with Direct3D 11 (egui-directx11).
//! Layout (3d_analysis README "The window"): menu bar, toolbar, left panel (group, search, car list, pickers,
//! part tree), tabs (3D view, Textures), status bar. Dark theme, English text.
//! The 3D view is rendered off screen by gpu::Renderer into a texture that egui shows; the target only grows,
//! a frame uses its top-left part.

use crate::camera::OrbitCamera;
use crate::car::{thousands, CarModel};
use crate::game::{self, CarEntry, SharedCabs, XprSource};
use crate::gpu::{RenderTarget, Renderer};
use crate::scene::{AlphaMode, Scene};
use crate::view::SceneGpu;
use egui::{Color32, Key, KeyboardShortcut, Modifiers, Pos2, Rect, Sense, Vec2};
use std::collections::HashMap;
use std::path::{Path, PathBuf};
use std::sync::mpsc::{channel, Receiver};
use std::sync::Arc;
use std::time::{Duration, Instant};
use windows::core::Interface;
use windows::Win32::Foundation::HWND;
use windows::Win32::Graphics::Direct3D11::*;
use windows::Win32::Graphics::Dxgi::Common::*;
use windows::Win32::Graphics::Dxgi::*;
use winit::application::ApplicationHandler;
use winit::dpi::LogicalSize;
use winit::event::WindowEvent;
use winit::event_loop::{ActiveEventLoop, ControlFlow, EventLoop};
use winit::raw_window_handle::{HasWindowHandle, RawWindowHandle};
use winit::window::{Window, WindowId};

const TITLE: &str = "FM1 Viewer (Xbox) - Rust";

// ---------------------------------------------------------------------------------------------
// settings: %APPDATA%\3d_analysis\fm1view_rs\settings.ini (key=value), saved on closing the window
// ---------------------------------------------------------------------------------------------

fn settings_path() -> Option<PathBuf> {
    std::env::var_os("APPDATA").map(|a| PathBuf::from(a).join("3d_analysis").join("fm1view_rs").join("settings.ini"))
}

fn load_settings() -> HashMap<String, String> {
    let Some(p) = settings_path() else { return HashMap::new() };
    std::fs::read_to_string(p)
        .unwrap_or_default()
        .lines()
        .filter_map(|l| l.split_once('=').map(|(k, v)| (k.trim().to_string(), v.trim().to_string())))
        .collect()
}

// ---------------------------------------------------------------------------------------------
// state (everything the UI shows; no GPU objects)
// ---------------------------------------------------------------------------------------------

#[derive(Clone, Copy, PartialEq)]
enum Tab {
    View3d,
    Textures,
}

#[derive(Clone, Copy)]
struct ViewFlags {
    wire: bool,
    tex: bool,
    alpha: bool,
    refl: bool,
    smooth: bool,
    occl: bool,
    aa: u32,
}

struct OpenCar {
    entry: CarEntry,
    model: CarModel,
    xprs: Vec<XprSource>,
    lod: usize, // index into model.lods
    scene: Scene,
}

/// What the UI asks for; done after the egui frame, where the renderer is at hand.
enum Action {
    Open(usize),
    Rebuild,
    PickFolder,
    FrameAll,
    FrameSelected,
}

struct State {
    folder: Option<PathBuf>,
    shared: SharedCabs,
    cars: Vec<CarEntry>,
    loading: Option<Receiver<(PathBuf, Vec<CarEntry>)>>,
    group: usize, // 0 all, 1 Cars, 2 Wheels
    search: String,
    list_sel: Option<usize>,
    open: Option<OpenCar>,
    part_ticks: HashMap<String, bool>,
    mesh_ticks: HashMap<(String, String), bool>,
    selected: Option<(usize, Option<usize>)>,
    camera: OrbitCamera,
    flags: ViewFlags,
    tab: Tab,
    status: String,
    actions: Vec<Action>,
    view_px: (u32, u32),
    shown_tris: (usize, usize),
}

const GROUPS: [&str; 3] = ["All groups", game::CARS, game::WHEELS];

impl State {
    fn new(settings: &HashMap<String, String>) -> State {
        let b = |k: &str, d: bool| settings.get(k).map_or(d, |v| v.eq_ignore_ascii_case("true"));
        State {
            folder: None,
            shared: SharedCabs::default(),
            cars: Vec::new(),
            loading: None,
            group: settings.get("Group").and_then(|g| GROUPS.iter().position(|x| x == g)).unwrap_or(0),
            search: String::new(),
            list_sel: None,
            open: None,
            part_ticks: HashMap::new(),
            mesh_ticks: HashMap::new(),
            selected: None,
            camera: OrbitCamera::default(),
            flags: ViewFlags {
                wire: b("View.wire", false),
                tex: b("View.tex", true),
                alpha: b("View.alpha", true),
                refl: b("View.refl", true),
                smooth: b("View.smooth", true),
                occl: b("View.occl", true),
                aa: settings.get("View.aa").and_then(|v| v.parse().ok()).filter(|v| [1, 2, 4, 8].contains(v)).unwrap_or(4),
            },
            tab: Tab::View3d,
            status: "Ready".into(),
            actions: Vec::new(),
            view_px: (1, 1),
            shown_tris: (0, 0),
        }
    }

    fn save_settings(&self) {
        let Some(p) = settings_path() else { return };
        let f = &self.flags;
        let lines = [
            format!("DataFolder={}", self.folder.as_ref().map(|x| x.display().to_string()).unwrap_or_default()),
            format!("Group={}", GROUPS[self.group]),
            format!("View.wire={}", f.wire),
            format!("View.tex={}", f.tex),
            format!("View.alpha={}", f.alpha),
            format!("View.refl={}", f.refl),
            format!("View.smooth={}", f.smooth),
            format!("View.occl={}", f.occl),
            format!("View.aa={}", f.aa),
        ];
        if let Some(d) = p.parent() {
            let _ = std::fs::create_dir_all(d);
        }
        let _ = std::fs::write(p, lines.join("\r\n") + "\r\n");
    }

    fn set_folder(&mut self, picked: &Path) {
        match game::resolve_data_folder(picked) {
            Ok(f) => {
                self.status = format!("Reading {} ...", f.display());
                self.shared = SharedCabs::default();
                self.cars.clear();
                self.list_sel = None;
                let (tx, rx) = channel();
                let shared = self.shared.clone();
                let folder = f.clone();
                // the archives are read on a worker thread: the window stays responsive
                std::thread::spawn(move || {
                    let cars = game::list_cars(&folder, &shared);
                    let _ = tx.send((folder, cars));
                });
                self.loading = Some(rx);
                self.folder = Some(f);
            }
            Err(m) => self.status = m,
        }
    }

    fn poll_loading(&mut self) {
        if let Some(rx) = &self.loading {
            if let Ok((folder, cars)) = rx.try_recv() {
                let (c, w) = (cars.iter().filter(|x| x.group == game::CARS).count(), cars.iter().filter(|x| x.group == game::WHEELS).count());
                self.status = format!("{}: {} cars, {} wheels", folder.display(), c, w);
                self.cars = cars;
                self.loading = None;
            }
        }
    }

    /// Indices of the cars shown by the group combo and the search box.
    fn filtered(&self) -> Vec<usize> {
        let q = self.search.to_lowercase();
        (0..self.cars.len())
            .filter(|&i| {
                let c = &self.cars[i];
                (self.group == 0 || c.group == GROUPS[self.group])
                    && (q.is_empty() || c.name.to_lowercase().contains(&q) || c.info.to_lowercase().contains(&q))
            })
            .collect()
    }

    fn mesh_visible(&self, pi: usize, mi: usize) -> bool {
        let Some(o) = &self.open else { return false };
        let p = &o.scene.parts[pi];
        *self.part_ticks.get(&p.key).unwrap_or(&true) && *self.mesh_ticks.get(&(p.key.clone(), p.meshes[mi].name.clone())).unwrap_or(&true)
    }

    fn is_selected(&self, pi: usize, mi: usize) -> bool {
        match self.selected {
            Some((p, None)) => p == pi,
            Some((p, Some(m))) => p == pi && m == mi,
            None => false,
        }
    }
}

// ---------------------------------------------------------------------------------------------
// the egui frame
// ---------------------------------------------------------------------------------------------

fn tick(label: &str, on: bool) -> String {
    format!("{} {}", if on { "☑" } else { "☐" }, label)
}

impl State {
    fn shortcuts(&mut self, ctx: &egui::Context) {
        let typing = ctx.egui_wants_keyboard_input();
        let sc = |m: Modifiers, k: Key| ctx.input_mut(|i| i.consume_shortcut(&KeyboardShortcut::new(m, k)));
        let ctrl_shift = Modifiers::CTRL | Modifiers::SHIFT;
        if sc(ctrl_shift, Key::O) {
            self.actions.push(Action::PickFolder);
        }
        if sc(ctrl_shift, Key::A) {
            self.flags.alpha ^= true;
        }
        if sc(Modifiers::CTRL, Key::W) {
            self.flags.wire ^= true;
        }
        if sc(Modifiers::CTRL, Key::T) {
            self.flags.tex ^= true;
        }
        if sc(Modifiers::CTRL, Key::R) {
            self.flags.refl ^= true;
        }
        if !typing {
            if sc(Modifiers::NONE, Key::F) {
                self.actions.push(Action::FrameAll);
            }
            if sc(Modifiers::NONE, Key::S) {
                self.actions.push(Action::FrameSelected);
            }
        }
    }

    fn menu(&mut self, ui: &mut egui::Ui) {
        egui::MenuBar::new().ui(ui, |ui| {
            ui.menu_button("File", |ui| {
                if ui.add(egui::Button::new("Open game folder...").shortcut_text("Ctrl+Shift+O")).clicked() {
                    self.actions.push(Action::PickFolder);
                    ui.close();
                }
                ui.separator();
                for (t, k) in [("Export OBJ...", "Ctrl+E"), ("Export FBX...", "Ctrl+F"), ("Export glTF .glb...", "Ctrl+B")] {
                    ui.add_enabled(false, egui::Button::new(t).shortcut_text(k)).on_disabled_hover_text("exports: phase 2 of the Rust port");
                }
                ui.add_enabled(false, egui::Button::new("Export every car..."));
                ui.separator();
                if ui.button("Exit").clicked() {
                    ui.ctx().send_viewport_cmd(egui::ViewportCommand::Close);
                }
            });
            ui.menu_button("View", |ui| {
                let f = &mut self.flags;
                for (label, key, v) in [
                    ("Wireframe", "Ctrl+W", &mut f.wire),
                    ("Textures", "Ctrl+T", &mut f.tex),
                    ("Texture alpha", "Ctrl+Shift+A", &mut f.alpha),
                    ("Reflections", "Ctrl+R", &mut f.refl),
                    ("Smooth shading", "", &mut f.smooth),
                ] {
                    if ui.add(egui::Button::new(tick(label, *v)).shortcut_text(key)).clicked() {
                        *v ^= true;
                    }
                }
                ui.menu_button("Antialiasing", |ui| {
                    for (n, t) in [(1, "Off"), (2, "2x MSAA"), (4, "4x MSAA"), (8, "8x MSAA")] {
                        if ui.add(egui::Button::new(tick(t, f.aa == n))).clicked() {
                            f.aa = n;
                        }
                    }
                });
                ui.separator();
                if ui.add(egui::Button::new("Frame all").shortcut_text("F")).clicked() {
                    self.actions.push(Action::FrameAll);
                    ui.close();
                }
                if ui.add(egui::Button::new("Frame selected").shortcut_text("S")).clicked() {
                    self.actions.push(Action::FrameSelected);
                    ui.close();
                }
            });
        });
    }

    fn toolbar(&mut self, ui: &mut egui::Ui) {
        ui.horizontal(|ui| {
            if ui.button("Open folder").on_hover_text("Ctrl+Shift+O").clicked() {
                self.actions.push(Action::PickFolder);
            }
            ui.separator();
            for t in ["OBJ", "FBX", "glb", "All cars"] {
                ui.add_enabled(false, egui::Button::new(t)).on_disabled_hover_text("exports: phase 2 of the Rust port");
            }
            ui.separator();
            let f = &mut self.flags;
            for (t, v, k) in [
                ("Wire", &mut f.wire, "Ctrl+W"),
                ("Tex", &mut f.tex, "Ctrl+T"),
                ("Alpha", &mut f.alpha, "Ctrl+Shift+A"),
                ("Refl", &mut f.refl, "Ctrl+R"),
                ("Smooth", &mut f.smooth, ""),
            ] {
                ui.toggle_value(v, t).on_hover_text(k);
            }
            egui::ComboBox::from_id_salt("aa")
                .width(70.0)
                .selected_text(if f.aa == 1 { "AA off".to_string() } else { format!("AA {}x", f.aa) })
                .show_ui(ui, |ui| {
                    for (n, t) in [(1, "Off"), (2, "2x"), (4, "4x"), (8, "8x")] {
                        ui.selectable_value(&mut f.aa, n, t);
                    }
                });
            ui.separator();
            if ui.button("Frame").on_hover_text("F").clicked() {
                self.actions.push(Action::FrameAll);
            }
        });
    }

    fn left_panel(&mut self, ui: &mut egui::Ui) {
        // 1. group combo
        egui::ComboBox::from_id_salt("group").width(ui.available_width()).selected_text(GROUPS[self.group]).show_ui(ui, |ui| {
            for (i, g) in GROUPS.iter().enumerate() {
                ui.selectable_value(&mut self.group, i, *g);
            }
        });
        // 2. search box (Enter opens the first car)
        let r = ui.add(egui::TextEdit::singleline(&mut self.search).hint_text("search").desired_width(f32::INFINITY));
        let list = self.filtered();
        if r.lost_focus() && ui.input(|i| i.key_pressed(Key::Enter)) {
            if let Some(&first) = list.first() {
                self.list_sel = Some(first);
                self.actions.push(Action::Open(first));
            }
        }
        // 3. car list (double click or Enter opens)
        let h = (ui.available_height() * 0.42).max(120.0);
        let row = ui.text_style_height(&egui::TextStyle::Body) + 4.0;
        if self.loading.is_some() {
            ui.label("reading the archives ...");
        }
        egui::ScrollArea::vertical().id_salt("cars").max_height(h).auto_shrink([false, false]).show_rows(ui, row, list.len(), |ui, range| {
            for &i in &list[range] {
                let c = &self.cars[i];
                let open = self.open.as_ref().is_some_and(|o| o.entry.id == c.id);
                let text = if open { egui::RichText::new(&c.name).strong() } else { egui::RichText::new(&c.name) };
                let r = ui.add(egui::Button::selectable(self.list_sel == Some(i), text).min_size(Vec2::new(ui.available_width(), 0.0)));
                let r = r.on_hover_text(&c.info);
                if r.clicked() {
                    self.list_sel = Some(i);
                }
                if r.double_clicked() {
                    self.actions.push(Action::Open(i));
                }
            }
        });
        if !ui.ctx().egui_wants_keyboard_input() && ui.input(|i| i.key_pressed(Key::Enter)) {
            if let Some(i) = self.list_sel {
                self.actions.push(Action::Open(i));
            }
        }
        ui.separator();
        // 4. pickers: LOD, then Paint
        let mut rebuild = false;
        if let Some(o) = &mut self.open {
            ui.horizontal(|ui| {
                ui.label("LOD");
                let cur = o.model.lods[o.lod].label.clone();
                egui::ComboBox::from_id_salt("lod").width(ui.available_width()).selected_text(cur).show_ui(ui, |ui| {
                    for (i, l) in o.model.lods.iter().enumerate() {
                        if ui.selectable_label(o.lod == i, &l.label).clicked() && o.lod != i {
                            o.lod = i;
                            rebuild = true;
                        }
                    }
                });
            });
            if !o.model.paints.is_empty() {
                ui.horizontal(|ui| {
                    ui.label("Paint");
                    let sw = |ui: &mut egui::Ui, rgb: [u8; 3]| {
                        let (rect, _) = ui.allocate_exact_size(Vec2::splat(12.0), Sense::hover());
                        ui.painter().rect_filled(rect, 2.0, Color32::from_rgb(rgb[0], rgb[1], rgb[2]));
                    };
                    sw(ui, o.model.paints[o.model.paint].rgb);
                    let cur = o.model.paints[o.model.paint].label();
                    let mut pick = None;
                    egui::ComboBox::from_id_salt("paint").width(ui.available_width()).selected_text(cur).show_ui(ui, |ui| {
                        for (i, p) in o.model.paints.iter().enumerate() {
                            ui.horizontal(|ui| {
                                sw(ui, p.rgb);
                                if ui.selectable_label(o.model.paint == i, p.label()).clicked() {
                                    pick = Some(i);
                                }
                            });
                        }
                    });
                    if let Some(i) = pick.filter(|&i| i != o.model.paint) {
                        o.model.set_paint(i);
                        rebuild = true;
                    }
                });
            }
            ui.separator();
        }
        if rebuild {
            self.actions.push(Action::Rebuild);
        }
        // 5. part tree with check boxes
        let Some(o) = &self.open else {
            ui.label("Open a car: double click it in the list.");
            return;
        };
        let parts: Vec<(String, String, Vec<(String, String)>)> = o
            .scene
            .parts
            .iter()
            .map(|p| {
                let meshes = p
                    .meshes
                    .iter()
                    .map(|m| {
                        let mode = match m.material.alpha {
                            AlphaMode::Opaque => "opaque",
                            AlphaMode::Cutout => "cutout",
                            AlphaMode::Blend => "blend",
                            AlphaMode::Additive => "additive",
                        };
                        let tex = m.material.texture.as_ref().map_or("no texture".to_string(), |t| t.name.clone());
                        (m.name.clone(), format!("{} · {} tris · {} · {}", m.name, thousands(m.triangles()), mode, tex))
                    })
                    .collect();
                (p.key.clone(), p.name.clone(), meshes)
            })
            .collect();
        egui::ScrollArea::vertical().id_salt("parts").auto_shrink([false, false]).show(ui, |ui| {
            for (pi, (key, name, meshes)) in parts.iter().enumerate() {
                let id = ui.make_persistent_id(("part", key));
                egui::collapsing_header::CollapsingState::load_with_default_open(ui.ctx(), id, false)
                    .show_header(ui, |ui| {
                        let mut on = *self.part_ticks.get(key).unwrap_or(&true);
                        if ui.checkbox(&mut on, "").changed() {
                            self.part_ticks.insert(key.clone(), on);
                        }
                        let label = if key != name { format!("{} [{}]", name, key) } else { name.clone() };
                        if ui.selectable_label(self.selected == Some((pi, None)), label).clicked() {
                            self.selected = if self.selected == Some((pi, None)) { None } else { Some((pi, None)) };
                        }
                    })
                    .body(|ui| {
                        for (mi, (mname, text)) in meshes.iter().enumerate() {
                            ui.horizontal(|ui| {
                                let k = (key.clone(), mname.clone());
                                let mut on = *self.mesh_ticks.get(&k).unwrap_or(&true);
                                if ui.checkbox(&mut on, "").changed() {
                                    self.mesh_ticks.insert(k, on);
                                }
                                if ui.selectable_label(self.selected == Some((pi, Some(mi))), text).clicked() {
                                    self.selected = if self.selected == Some((pi, Some(mi))) { None } else { Some((pi, Some(mi))) };
                                }
                            });
                        }
                    });
            }
        });
    }

    fn status_bar(&mut self, ui: &mut egui::Ui) {
        ui.horizontal(|ui| {
            match &self.open {
                Some(o) => ui.label(format!("{}  LOD{}", o.model.name, o.model.lods[o.lod].index)),
                None => ui.label("no car"),
            };
            ui.separator();
            ui.label(format!("{} of {} triangles", thousands(self.shown_tris.0), thousands(self.shown_tris.1)));
            ui.separator();
            ui.label(&self.status);
            ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                ui.weak("drag: orbit · right/middle drag: pan · wheel: zoom · double click / F: frame");
            });
        });
    }

    /// The 3D view: reserves the rect, handles the mouse, paints the off-screen texture.
    fn view3d(&mut self, ui: &mut egui::Ui, tex: Option<(egui::TextureId, u32, u32)>) {
        let rect = ui.available_rect_before_wrap();
        let ppp = ui.ctx().pixels_per_point();
        self.view_px = (((rect.width() * ppp) as u32).max(1), ((rect.height() * ppp) as u32).max(1));
        let resp = ui.allocate_rect(rect, Sense::click_and_drag());
        if let Some((id, cw, ch)) = tex {
            let uv = Rect::from_min_max(Pos2::ZERO, Pos2::new((self.view_px.0 as f32 / cw as f32).min(1.0), (self.view_px.1 as f32 / ch as f32).min(1.0)));
            ui.painter().image(id, rect, uv, Color32::WHITE);
        }
        if self.open.is_none() {
            ui.painter().text(rect.center(), egui::Align2::CENTER_CENTER, "Open a car from the list", egui::FontId::proportional(18.0), Color32::GRAY);
        }
        let d = resp.drag_delta() * ppp;
        if resp.dragged_by(egui::PointerButton::Primary) {
            self.camera.orbit(d.x, d.y);
        } else if resp.dragged_by(egui::PointerButton::Secondary) || resp.dragged_by(egui::PointerButton::Middle) {
            self.camera.pan(d.x, d.y, self.view_px.1 as f32);
        }
        if resp.hovered() {
            let scroll = ui.input(|i| i.smooth_scroll_delta.y);
            if scroll != 0.0 {
                self.camera.zoom(scroll / 50.0);
            }
        }
        if resp.double_clicked() {
            self.actions.push(Action::FrameAll);
        }
    }

    fn textures_tab(&mut self, ui: &mut egui::Ui) {
        let Some(o) = &self.open else { return };
        ui.label("Textures of the car (preview, save and the full columns come with phase 2):");
        egui::ScrollArea::vertical().show(ui, |ui| {
            egui::Grid::new("tex").striped(true).show(ui, |ui| {
                ui.strong("Name");
                ui.strong("Source");
                ui.end_row();
                for x in &o.xprs {
                    ui.label(&x.path);
                    ui.label(&x.source);
                    ui.end_row();
                }
            });
        });
    }

    fn frame_ui(&mut self, ctx: &egui::Context, root: &mut egui::Ui, tex: Option<(egui::TextureId, u32, u32)>) {
        self.shortcuts(ctx);
        egui::Panel::top("menu").show(root, |ui| self.menu(ui));
        egui::Panel::top("toolbar").show(root, |ui| self.toolbar(ui));
        egui::Panel::bottom("status").show(root, |ui| self.status_bar(ui));
        egui::Panel::left("left").resizable(true).default_size(300.0).min_size(220.0).show(root, |ui| self.left_panel(ui));
        egui::CentralPanel::default().frame(egui::Frame::NONE).show(root, |ui| {
            ui.horizontal(|ui| {
                ui.add_space(6.0);
                ui.selectable_value(&mut self.tab, Tab::View3d, "3D view");
                let n = self.open.as_ref().map_or(0, |o| o.xprs.len());
                ui.selectable_value(&mut self.tab, Tab::Textures, format!("Textures ({})", n));
            });
            match self.tab {
                Tab::View3d => self.view3d(ui, tex),
                Tab::Textures => self.textures_tab(ui),
            }
        });
    }
}

// ---------------------------------------------------------------------------------------------
// GPU side: swap chain, egui renderer, the 3D view target, the open car on the GPU
// ---------------------------------------------------------------------------------------------

struct Gfx {
    window: Arc<Window>,
    r: Renderer,
    swap: IDXGISwapChain1,
    rtv: Option<ID3D11RenderTargetView>,
    egui_ctx: egui::Context,
    egui_r: egui_directx11::Renderer,
    egui_w: egui_winit::State,
    view: Option<(RenderTarget, egui::TextureId)>,
    retired: Vec<egui::TextureId>,
    scene_gpu: Option<SceneGpu>,
}

impl Gfx {
    fn new(window: Arc<Window>) -> windows::core::Result<Gfx> {
        let r = Renderer::new()?;
        let RawWindowHandle::Win32(h) = window.window_handle().expect("window handle").as_raw() else { panic!("not a Win32 window") };
        let hwnd = HWND(h.hwnd.get() as _);
        let size = window.inner_size();
        let swap = unsafe {
            let factory: IDXGIFactory2 = r.device.cast::<IDXGIDevice>()?.GetAdapter()?.GetParent()?;
            let desc = DXGI_SWAP_CHAIN_DESC1 {
                Width: size.width.max(1),
                Height: size.height.max(1),
                Format: DXGI_FORMAT_R8G8B8A8_UNORM, // egui blends in gamma space: not an _SRGB format
                SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
                BufferUsage: DXGI_USAGE_RENDER_TARGET_OUTPUT,
                BufferCount: 2,
                SwapEffect: DXGI_SWAP_EFFECT_FLIP_DISCARD,
                ..Default::default()
            };
            factory.CreateSwapChainForHwnd(&r.device, hwnd, &desc, None, None)?
        };
        let egui_ctx = egui::Context::default();
        egui_ctx.set_visuals(egui::Visuals::dark());
        let egui_r = egui_directx11::Renderer::new(&r.device)?;
        let egui_w = egui_winit::State::new(egui_ctx.clone(), egui_ctx.viewport_id(), &window, Some(window.scale_factor() as f32), None, None);
        let mut g = Gfx { window, r, swap, rtv: None, egui_ctx, egui_r, egui_w, view: None, retired: Vec::new(), scene_gpu: None };
        g.make_rtv()?;
        Ok(g)
    }

    fn make_rtv(&mut self) -> windows::core::Result<()> {
        unsafe {
            let buf: ID3D11Texture2D = self.swap.GetBuffer(0)?;
            let mut rtv = None;
            self.r.device.CreateRenderTargetView(&buf, None, Some(&mut rtv))?;
            self.rtv = rtv;
        }
        Ok(())
    }

    fn resize(&mut self, w: u32, h: u32) {
        self.rtv = None;
        unsafe {
            self.r.context.OMSetRenderTargets(None, None);
            let _ = self.swap.ResizeBuffers(0, w.max(1), h.max(1), DXGI_FORMAT_UNKNOWN, DXGI_SWAP_CHAIN_FLAG(0));
        }
        let _ = self.make_rtv();
    }

    /// The 3D view target, grown (and MSAA matched) when needed; the old egui id is freed after the frame.
    fn ensure_view(&mut self, w: u32, h: u32) -> windows::core::Result<()> {
        let samples = self.r.supported_samples();
        let ok = self.view.as_ref().is_some_and(|(t, _)| t.cap_w >= w && t.cap_h >= h && t.samples == samples);
        if ok {
            return Ok(());
        }
        let (cw, ch) = match &self.view {
            Some((t, _)) => (t.cap_w.max(w), t.cap_h.max(h)),
            None => (w, h),
        };
        // grow with some room so dragging the window edge does not reallocate every frame
        let t = self.r.create_target((cw + 255) / 256 * 256, (ch + 255) / 256 * 256)?;
        let id = self.egui_r.register_user_texture(t.srv.clone());
        if let Some((_, old)) = self.view.replace((t, id)) {
            self.retired.push(old);
        }
        Ok(())
    }
}

/// Runs the actions the UI queued (they need the renderer).
fn do_actions(s: &mut State, g: &mut Gfx) {
    for a in std::mem::take(&mut s.actions) {
        match a {
            Action::PickFolder => {
                let mut d = rfd::FileDialog::new().set_title("Open the FM1 game folder (or its media\\cabs)");
                if let Some(f) = &s.folder {
                    d = d.set_directory(f);
                }
                if let Some(p) = d.pick_folder() {
                    s.set_folder(&p);
                }
            }
            Action::Open(i) => {
                let entry = s.cars[i].clone();
                let t0 = Instant::now();
                match game::open_car(&entry, &s.shared) {
                    Ok((model, xprs)) => {
                        let lod = 0;
                        match build(&mut s.open, model, xprs, entry.clone(), lod, g) {
                            Ok(()) => {
                                s.mesh_ticks.clear(); // mesh ticks reset on a car change; part ticks stay
                                s.selected = None;
                                s.actions.push(Action::FrameAll);
                                s.status = format!("Opened {} ({} ms)", entry.name, t0.elapsed().as_millis());
                            }
                            Err(e) => s.status = format!("{}: {}", entry.name, e),
                        }
                    }
                    Err(e) => s.status = format!("{}: {}", entry.name, e.0),
                }
                let _ = &s.actions; // FrameAll queued above runs on the next frame (the GPU scene is ready)
            }
            Action::Rebuild => {
                if let Some(o) = s.open.take() {
                    let OpenCar { entry, model, xprs, lod, .. } = o;
                    if let Err(e) = build(&mut s.open, model, xprs, entry, lod, g) {
                        s.status = e;
                    }
                    s.selected = None;
                }
            }
            Action::FrameAll | Action::FrameSelected => {
                let sel = matches!(a, Action::FrameSelected) && s.selected.is_some();
                if let (Some(o), Some(sg)) = (&s.open, &g.scene_gpu) {
                    let (_, min, max) = if sel {
                        sg.items(&o.scene, &|p, m| s.is_selected(p, m), &|_, _| false)
                    } else {
                        sg.items(&o.scene, &|p, m| s.mesh_visible(p, m), &|_, _| false)
                    };
                    s.camera.frame(min, max);
                }
            }
        }
    }
}

fn build(slot: &mut Option<OpenCar>, mut model: CarModel, xprs: Vec<XprSource>, entry: CarEntry, lod: usize, g: &mut Gfx) -> Result<(), String> {
    let lod = lod.min(model.lods.len() - 1);
    let scene = model.build_scene(model.lods[lod].index).map_err(|e| e.0)?;
    g.scene_gpu = Some(SceneGpu::new(&g.r, &scene).map_err(|e| e.to_string())?);
    *slot = Some(OpenCar { entry, model, xprs, lod, scene });
    Ok(())
}

fn redraw(s: &mut State, g: &mut Gfx) {
    s.poll_loading();
    let tex = g.view.as_ref().map(|(t, id)| (*id, t.cap_w, t.cap_h));
    let input = g.egui_w.take_egui_input(&g.window);
    let ctx = g.egui_ctx.clone();
    let out = ctx.run_ui(input, |ui| s.frame_ui(&ctx, ui, tex));
    let repaint = out.viewport_output.get(&egui::ViewportId::ROOT).is_some_and(|v| v.repaint_delay < Duration::from_secs(1));
    let (r_out, platform, _) = egui_directx11::split_output(out);
    g.egui_w.handle_platform_output(&g.window, platform);
    do_actions(s, g);

    // 3D view into its texture
    let f = s.flags;
    g.r.wireframe = f.wire;
    g.r.textured = f.tex;
    g.r.texture_alpha = f.alpha;
    g.r.reflections = f.refl;
    g.r.smooth = f.smooth;
    g.r.vertex_occlusion = f.occl;
    g.r.antialiasing = f.aa;
    let (vw, vh) = s.view_px;
    let mut need_more = false;
    if s.tab == Tab::View3d && g.ensure_view(vw, vh).is_ok() {
        need_more = g.view.as_ref().is_some_and(|(_, id)| Some(*id) != tex.map(|t| t.0)); // new texture: show it next frame
        let (items, min, max, total) = match (&s.open, &g.scene_gpu) {
            (Some(o), Some(sg)) => {
                let (items, min, max) = sg.items(&o.scene, &|p, m| s.mesh_visible(p, m), &|p, m| s.is_selected(p, m));
                let total: usize = o.scene.parts.iter().flat_map(|p| p.meshes.iter()).map(|m| m.triangles()).sum();
                (items, min, max, total)
            }
            _ => (Vec::new(), [0.0; 3], [0.0; 3], 0),
        };
        if let (Some(o), Some(sg)) = (&s.open, &g.scene_gpu) {
            let shown: usize = items.iter().map(|it| sg.meshes[it.mesh].index_count as usize / 3).sum();
            let _ = o;
            s.shown_tris = (shown, total);
        }
        let (t, _) = g.view.as_ref().unwrap();
        let empty: [crate::gpu::GpuMesh; 0] = [];
        let (meshes, textures) = match &g.scene_gpu {
            Some(sg) if s.open.is_some() => (&sg.meshes[..], &sg.textures[..]),
            _ => (&empty[..], &[][..]),
        };
        if let Err(e) = g.r.render(t, vw, vh, &s.camera, meshes, textures, &items, min, max) {
            s.status = format!("render: {}", e);
        }
    }

    // egui over the swap chain
    if let Some(rtv) = &g.rtv {
        unsafe { g.r.context.ClearRenderTargetView(rtv, &[0.1, 0.1, 0.1, 1.0]) };
        if let Err(e) = g.egui_r.render(&g.r.context, rtv, &g.egui_ctx, r_out) {
            s.status = format!("egui: {}", e);
        }
        unsafe {
            let _ = g.swap.Present(1, DXGI_PRESENT(0));
        }
    }
    for id in std::mem::take(&mut g.retired) {
        g.egui_r.unregister_user_texture(id);
    }
    if repaint || need_more || !s.actions.is_empty() || s.loading.is_some() {
        g.window.request_redraw();
    }
}

// ---------------------------------------------------------------------------------------------
// winit application
// ---------------------------------------------------------------------------------------------

struct App {
    state: State,
    gfx: Option<Gfx>,
    first_folder: Option<PathBuf>,
}

impl ApplicationHandler for App {
    fn resumed(&mut self, el: &ActiveEventLoop) {
        if self.gfx.is_some() {
            return;
        }
        let attrs = Window::default_attributes().with_title(TITLE).with_inner_size(LogicalSize::new(1400.0, 880.0));
        let window = Arc::new(el.create_window(attrs).expect("create window"));
        match Gfx::new(window) {
            Ok(g) => {
                if g.r.software {
                    self.state.status = "No hardware Direct3D 11 device: WARP (software) renderer".into();
                }
                self.gfx = Some(g);
            }
            Err(e) => {
                eprintln!("Direct3D 11: {}", e);
                el.exit();
                return;
            }
        }
        if let Some(f) = self.first_folder.take() {
            self.state.set_folder(&f);
        }
        self.gfx.as_ref().unwrap().window.request_redraw();
    }

    fn window_event(&mut self, el: &ActiveEventLoop, _id: WindowId, event: WindowEvent) {
        let Some(g) = &mut self.gfx else { return };
        let resp = g.egui_w.on_window_event(&g.window, &event);
        match event {
            WindowEvent::CloseRequested => {
                self.state.save_settings();
                el.exit();
            }
            WindowEvent::Resized(sz) => {
                g.resize(sz.width, sz.height);
                g.window.request_redraw();
            }
            WindowEvent::RedrawRequested => redraw(&mut self.state, g),
            _ => {}
        }
        if resp.repaint {
            g.window.request_redraw();
        }
    }

    fn about_to_wait(&mut self, el: &ActiveEventLoop) {
        // while the archives are read, look for the result a few times a second
        if self.state.loading.is_some() {
            el.set_control_flow(ControlFlow::WaitUntil(Instant::now() + Duration::from_millis(100)));
            if let Some(g) = &self.gfx {
                g.window.request_redraw();
            }
        } else {
            el.set_control_flow(ControlFlow::Wait);
        }
    }
}

pub fn run(folder_arg: Option<String>) -> i32 {
    let settings = load_settings();
    let first = folder_arg
        .map(PathBuf::from)
        .or_else(|| settings.get("DataFolder").filter(|s| !s.is_empty()).map(PathBuf::from))
        .or_else(|| Some(PathBuf::from(game::DEFAULT_DATA_FOLDER)).filter(|p| p.is_dir()));
    let el = EventLoop::new().expect("event loop");
    let mut app = App { state: State::new(&settings), gfx: None, first_folder: first };
    if let Err(e) = el.run_app(&mut app) {
        eprintln!("{}", e);
        return 1;
    }
    0
}
