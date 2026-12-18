//! --shot: off-screen render with the real renderer + a report (<out>.txt). Port of common\Headless\Shot.
//!   fm1view --shot <data folder> <car search> <out.png> [--lod N] [--pick name=value]... [--size WxH] [--yaw D]
//!          [--pitch D] [--dist F] [--wire] [--flat] [--no-tex] [--no-alpha] [--no-env] [--no-occlusion] [--aa N]
//!          [--hide part,part]
//! (--export comes with the exports, phase 2.)

use crate::camera::OrbitCamera;
use crate::game::{self, CarEntry, SharedCabs};
use crate::gpu::Renderer;
use crate::scene::AlphaMode;
use crate::view::SceneGpu;
use std::path::Path;

/// Car search: exact name first, then the first name / info containing it (case-insensitive).
pub fn find_car<'a>(cars: &'a [CarEntry], q: &str) -> Option<&'a CarEntry> {
    let q = q.to_lowercase();
    cars.iter()
        .find(|c| c.name.to_lowercase() == q)
        .or_else(|| cars.iter().find(|c| c.name.to_lowercase().contains(&q) || c.info.to_lowercase().contains(&q)))
}

pub fn run(a: &[String]) -> i32 {
    if a.len() < 3 {
        eprintln!("fm1view --shot <data folder> <car search> <out.png> [options]");
        return 2;
    }
    match shot(a) {
        Ok(code) => code,
        Err(e) => {
            eprintln!("ERROR: {}", e);
            1
        }
    }
}

fn shot(a: &[String]) -> Result<i32, String> {
    let folder = game::resolve_data_folder(Path::new(&a[0]))?;
    let out = Path::new(&a[2]);
    let (mut w, mut h) = (1280u32, 720u32);
    let mut cam = OrbitCamera::default();
    let (mut lod, mut dist, mut hide, mut picks) = (None, None, Vec::<String>::new(), Vec::<String>::new());
    let mut r = Renderer::new().map_err(|e| e.to_string())?;
    let mut i = 3;
    let next = |i: &mut usize| -> Result<String, String> {
        *i += 1;
        a.get(*i).cloned().ok_or_else(|| format!("{} needs a value", a[*i - 1]))
    };
    while i < a.len() {
        match a[i].as_str() {
            "--lod" => lod = Some(next(&mut i)?.parse::<i32>().map_err(|e| e.to_string())?),
            "--pick" => picks.push(next(&mut i)?),
            "--size" => {
                let v = next(&mut i)?;
                let (x, y) = v.split_once(['x', 'X']).ok_or("--size WxH")?;
                w = x.parse().map_err(|_| "--size WxH")?;
                h = y.parse().map_err(|_| "--size WxH")?;
            }
            "--yaw" => cam.yaw = next(&mut i)?.parse().map_err(|_| "--yaw D")?,
            "--pitch" => cam.pitch = next(&mut i)?.parse().map_err(|_| "--pitch D")?,
            "--dist" => dist = Some(next(&mut i)?.parse::<f32>().map_err(|_| "--dist F")?),
            "--wire" => r.wireframe = true,
            "--flat" => r.smooth = false,
            "--no-tex" => r.textured = false,
            "--no-alpha" => r.texture_alpha = false,
            "--no-env" => r.reflections = false,
            "--no-occlusion" => r.vertex_occlusion = false,
            "--aa" => r.antialiasing = next(&mut i)?.parse().map_err(|_| "--aa N")?,
            "--hide" => hide.extend(next(&mut i)?.split(',').map(|s| s.trim().to_lowercase())),
            x => return Err(format!("unknown option {}", x)),
        }
        i += 1;
    }

    let shared = SharedCabs::default();
    let cars = game::list_cars(&folder, &shared);
    let entry = find_car(&cars, &a[1]).ok_or_else(|| format!("no car matches '{}'", a[1]))?;
    let (mut car, xprs) = game::open_car(entry, &shared).map_err(|e| e.0)?;
    for p in &picks {
        let (name, value) = p.split_once('=').ok_or("--pick name=value")?;
        if !name.eq_ignore_ascii_case("paint") {
            return Err(format!("no picker '{}' (FM1 has: paint)", name));
        }
        let idx = value.parse::<usize>().ok().or_else(|| car.paints.iter().position(|x| x.label().to_lowercase().contains(&value.to_lowercase())));
        car.set_paint(idx.ok_or_else(|| format!("no paint '{}'", value))?);
    }
    let lod = lod.unwrap_or(car.lods[0].index);
    let scene = car.build_scene(lod).map_err(|e| e.0)?;
    let gpu = SceneGpu::new(&r, &scene).map_err(|e| e.to_string())?;
    let hidden = |pi: usize| {
        let p = &scene.parts[pi];
        hide.iter().any(|x| *x == p.name.to_lowercase() || *x == p.key.to_lowercase())
    };
    let (items, min, max) = gpu.items(&scene, &|pi, _| !hidden(pi), &|_, _| false);
    cam.frame(min, max);
    if let Some(d) = dist {
        cam.distance = d;
    }
    let target = r.create_target(w, h).map_err(|e| e.to_string())?;
    r.render(&target, w, h, &cam, &gpu.meshes, &gpu.textures, &items, min, max).map_err(|e| e.to_string())?;
    let rgba = r.read_rgba(&target, w, h).map_err(|e| e.to_string())?;
    save_png(out, &rgba, w, h)?;

    // report
    let mut rep = vec![
        format!("device: {}, MSAA {}x", if r.software { "WARP (software)" } else { "hardware" }, target.samples),
        format!("car: {} ({})", car.name, entry.info),
        format!("LOD: {} of {}", lod, car.lods.iter().map(|l| l.label.clone()).collect::<Vec<_>>().join(", ")),
    ];
    if !car.paints.is_empty() {
        rep.push(format!("picker Paint: {} of {}", car.paints[car.paint].label(), car.paints.len()));
    }
    let shown: usize = items.len();
    let tris: usize = scene.parts.iter().flat_map(|p| p.meshes.iter()).map(|m| m.triangles()).sum();
    rep.push(format!("parts {}, meshes {} drawn, triangles {} in the LOD, textures {}, xpr in the Textures tab {}", scene.parts.len(), shown, tris, gpu.textures.len(), xprs.len()));
    rep.push(format!("box min ({:.3} {:.3} {:.3}) max ({:.3} {:.3} {:.3})", min[0], min[1], min[2], max[0], max[1], max[2]));
    rep.push(format!("camera yaw {} pitch {} distance {:.3}", cam.yaw, cam.pitch, cam.distance));
    rep.extend(car.report());
    for (pi, p) in scene.parts.iter().enumerate() {
        rep.push(format!("part {}{}{}", p.name, if p.key != p.name { format!(" [{}]", p.key) } else { String::new() }, if hidden(pi) { " (hidden)" } else { "" }));
        for m in &p.meshes {
            let mt = &m.material;
            let mode = match mt.alpha {
                AlphaMode::Opaque => "opaque",
                AlphaMode::Cutout => "cutout",
                AlphaMode::Blend => "blend",
                AlphaMode::Additive => "additive",
            };
            rep.push(format!(
                "  mesh {}: {} tris, {}, colour ({:.2} {:.2} {:.2} {:.2}), metallic {} roughness {}, texture {} | {}",
                m.name,
                m.triangles(),
                mode,
                mt.base_color[0],
                mt.base_color[1],
                mt.base_color[2],
                mt.base_color[3],
                mt.metallic,
                mt.roughness,
                mt.texture.as_ref().map_or("-".to_string(), |t| format!("{} {}x{}", t.name, t.width, t.height)),
                mt.note
            ));
        }
    }
    let txt = out.with_extension("txt");
    std::fs::write(&txt, rep.join("\r\n") + "\r\n").map_err(|e| e.to_string())?;
    println!("{} ({}x{}) + {}", out.display(), w, h, txt.display());
    Ok(0)
}

pub fn save_png(file: &Path, rgba: &[u8], w: u32, h: u32) -> Result<(), String> {
    let f = std::fs::File::create(file).map_err(|e| format!("{}: {}", file.display(), e))?;
    let mut enc = png::Encoder::new(std::io::BufWriter::new(f), w, h);
    enc.set_color(png::ColorType::Rgba);
    enc.set_depth(png::BitDepth::Eight);
    enc.write_header().and_then(|mut wr| wr.write_image_data(rgba)).map_err(|e| e.to_string())
}
