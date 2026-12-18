//! fm1view (Rust): Forza Motorsport 1 (Xbox) car viewer on Direct3D 11 + egui.
//! Port of fm1\fm1view + 3d_analysis\common (README.md of 3d_analysis = the standard it follows).
//!
//!   fm1view [data folder]                                    the window
//!   fm1view --shot <data folder> <car search> <out.png> ...  off-screen render + report

// no console window behind the viewer in release builds (--shot then writes its .txt report)
#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod app;
mod camera;
mod car;
mod game;
mod gpu;
mod scene;
mod shot;
mod view;

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let code = match args.first().map(String::as_str) {
        Some("--shot") => shot::run(&args[1..]),
        Some(x) if x.starts_with("--") => {
            eprintln!("unknown command {} (phase 1: --shot; --ui-check and --export-all come with phase 2)", x);
            2
        }
        _ => app::run(args.first().cloned()),
    };
    std::process::exit(code);
}
