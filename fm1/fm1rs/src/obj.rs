//! FM1 (Xbox) car.carbin -> Wavefront OBJ (one file per LOD, one group per part, Turn10 part and
//! material names), plus the car's livery atlas as PNG and a UV check image. Port of fm1obj.cs.
//!
//!   fm1rs obj <car_x.cab> <out dir>     (reads cars\<x>\car.carbin and its livery0hi.xpr from the archive)
//!   fm1rs obj <car.carbin> <out dir>    (geometry only)
//!
//! Axes: FM1 is left-handed with the front at +Z. OBJ is right-handed: z is negated (front at -Z, like
//! FM2/FM4), which also flips the triangle winding; the winding is chosen to agree with the stored normals.
//! The text matches fm1.exe byte for byte, including its mixed line ends ("\r\n" from AppendLine).

use crate::cab::{Cab, CabError, Result};
use crate::le::net_float;
use crate::model::{material_name, triangles, Car, Part};
use crate::xpr::{save_png, XprTexture};
use std::collections::{BTreeMap, BTreeSet};
use std::fmt::Write as _;
use std::path::Path;

fn f(v: f32) -> String {
    net_float(v, 6, false)
}

fn io(e: std::io::Error) -> CabError {
    CabError(e.to_string())
}

pub fn main(a: &[String]) -> u8 {
    if a.len() != 2 {
        println!("fm1rs obj <car_x.cab | car.carbin> <out dir>");
        return 1;
    }
    run(Path::new(&a[0]), Path::new(&a[1])).unwrap_or_else(|e| {
        eprintln!("ERROR: {}", e);
        2
    })
}

/// Position with z negated (OBJ axes), as f64 like the C# winding test.
fn p(part: &Part, v: usize) -> [f64; 3] {
    [part.pos[v * 3] as f64, part.pos[v * 3 + 1] as f64, -part.pos[v * 3 + 2] as f64]
}

fn run(input: &Path, out_dir: &Path) -> Result<u8> {
    std::fs::create_dir_all(out_dir).map_err(io)?;
    let carbin;
    let mut livery_bytes = None;
    let is_carbin = input.extension().is_some_and(|x| x.eq_ignore_ascii_case("carbin"));
    if is_carbin {
        carbin = std::fs::read(input).map_err(io)?;
    } else {
        let cab = Cab::load(input)?;
        let ends = |e: &&crate::cab::CabEntry, s: &str| cab.full_path(e).to_ascii_lowercase().ends_with(s);
        let Some(ce) = cab.entries.iter().find(|e| ends(e, "\\car.carbin")) else {
            return Err(CabError(format!("no car.carbin in {}", input.display())));
        };
        carbin = cab.payload(ce)?;
        if let Some(le) = cab.entries.iter().find(|e| ends(e, "\\liveries\\standard\\livery0hi.xpr")) {
            livery_bytes = Some(cab.payload(le)?);
        }
    }
    // The texture borrows livery_bytes (lifetime), so the bytes live in this function.
    let livery = livery_bytes.as_deref().map(XprTexture::parse).transpose()?;
    let car = Car::parse(&carbin)?;

    // Every strip index must be a vertex of its part (the C# would throw IndexOutOfRange).
    for part in &car.parts {
        if part.subparts.iter().flat_map(|s| triangles(&s.strip, false)).flatten().any(|v| v >= part.count) {
            return Err(CabError(format!("part {}: strip index past the vertex count", part.name.as_deref().unwrap_or("Part"))));
        }
    }

    // Winding: OBJ counter-clockwise front faces. Pick the strip parity that agrees with the stored
    // normals (z negated for both positions and normals).
    let (mut agree, mut disagree) = (0u64, 0u64);
    for part in &car.parts {
        for sp in part.subparts.iter().filter(|s| s.lod == 1) {
            for t in triangles(&sp.strip, false) {
                let (p0, p1, p2) = (p(part, t[0]), p(part, t[1]), p(part, t[2]));
                let nx = (p1[1] - p0[1]) * (p2[2] - p0[2]) - (p1[2] - p0[2]) * (p2[1] - p0[1]);
                let ny = (p1[2] - p0[2]) * (p2[0] - p0[0]) - (p1[0] - p0[0]) * (p2[2] - p0[2]);
                let nz = (p1[0] - p0[0]) * (p2[1] - p0[1]) - (p1[1] - p0[1]) * (p2[0] - p0[0]);
                let n = &part.nrm;
                let dot: f64 = t
                    .iter()
                    .map(|&v| nx * n[v * 3] as f64 + ny * n[v * 3 + 1] as f64 - nz * n[v * 3 + 2] as f64)
                    .sum();
                if dot > 0.0 {
                    agree += 1
                } else if dot < 0.0 {
                    disagree += 1
                }
            }
        }
    }
    let flip = disagree > agree;
    println!(
        "winding vs stored normals: {:.1}% agree with (a,b,c) on even triangles{}",
        100.0 * agree as f64 / (agree + disagree).max(1) as f64,
        if flip { " -> using the other parity" } else { "" }
    );

    let mut mats = BTreeSet::new();
    let lods: BTreeSet<i32> = car.parts.iter().flat_map(|p| p.subparts.iter().map(|s| s.lod)).collect();
    for lod in lods {
        let mut sb = String::new();
        sb += &format!("# FM1 car.carbin LOD {} (fm1obj). Units: metres, front = -Z.\r\n", lod);
        sb += "mtllib car.mtl\r\n";
        let (mut base_index, mut tris) = (1, 0);
        for part in &car.parts {
            let subs: Vec<_> = part.subparts.iter().filter(|s| s.lod == lod).collect();
            if subs.is_empty() {
                continue;
            }
            let _ = write!(sb, "g {}\r\n", part.name.as_deref().unwrap_or("Part")); // Part v1: the chunk name
            let (ps, uv, ns) = (&part.pos, &part.uv, &part.nrm);
            for v in 0..part.count {
                let _ = write!(sb, "v {} {} {}\n", f(ps[v * 3]), f(ps[v * 3 + 1]), f(-ps[v * 3 + 2]));
            }
            for v in 0..part.count {
                let _ = write!(sb, "vt {} {}\n", f(uv[v * 2]), f(1.0 - uv[v * 2 + 1]));
            }
            for v in 0..part.count {
                let _ = write!(sb, "vn {} {} {}\n", f(ns[v * 3]), f(ns[v * 3 + 1]), f(-ns[v * 3 + 2]));
            }
            for sp in subs {
                mats.insert(sp.material);
                let _ = write!(sb, "usemtl {}\r\n", material_name(sp.material));
                for t in triangles(&sp.strip, flip) {
                    sb.push('f');
                    for v in t {
                        let i = base_index + v;
                        let _ = write!(sb, " {i}/{i}/{i}");
                    }
                    sb.push('\n');
                    tris += 1;
                }
            }
            base_index += part.count;
        }
        let name = format!("car_lod{}.obj", lod);
        std::fs::write(out_dir.join(&name), sb).map_err(io)?;
        println!("{}: {} triangles", name, tris);
    }

    let mut mtl = String::from("# Turn10 FM1 material names (default.xbe enum; GlobalMaterialSettings.xml Day/Night sections)\n");
    for &m in &mats {
        let _ = write!(mtl, "newmtl {}\nKd 0.8 0.8 0.8\n", material_name(m));
        if livery.is_some() {
            mtl += "map_Kd livery0hi.png\r\n";
        }
        mtl += "\r\n";
    }
    std::fs::write(out_dir.join("car.mtl"), mtl).map_err(io)?;

    if let Some(t) = livery {
        let (px, w, h) = t.decode_top()?;
        save_png(&out_dir.join("livery0hi.png"), &px, w, h)?;
        uv_check(&car, &px, w, h, &out_dir.join("uvcheck_lod1.png"))?;
    }
    Ok(0)
}

/// LOD1 UV wireframe over the faded atlas, one colour per material; prints the UV range per material.
/// The lines are drawn here (DDA), so the image is close to, not pixel-identical with, the GDI+ one.
fn uv_check(car: &Car, px: &[u32], w: usize, h: usize, file: &Path) -> Result<()> {
    const COLOURS: [(&str, u32); 10] = [
        ("Red", 0xFF0000),
        ("Lime", 0x00FF00),
        ("Blue", 0x0000FF),
        ("Magenta", 0xFF00FF),
        ("Cyan", 0x00FFFF),
        ("Orange", 0xFFA500),
        ("Yellow", 0xFFFF00),
        ("DeepPink", 0xFF1493),
        ("SpringGreen", 0x00FF7F),
        ("DodgerBlue", 0x1E90FF),
    ];
    let colour = |m: i32| COLOURS[m.rem_euclid(COLOURS.len() as i32) as usize];
    let mut img: Vec<u32> =
        px.iter().map(|&c| if c & 0xFF00_0000 == 0 { 0xFF20_2020 } else { 0xFF00_0000 | ((c >> 1) & 0x7F_7F7F) }).collect();
    let mut plot_line = |(x0, y0): (f32, f32), (x1, y1): (f32, f32), rgb: u32| {
        let steps = (x1 - x0).abs().max((y1 - y0).abs()).ceil().max(1.0) as usize;
        for s in 0..=steps {
            let k = s as f32 / steps as f32;
            let (x, y) = ((x0 + (x1 - x0) * k).round(), (y0 + (y1 - y0) * k).round());
            if x >= 0.0 && y >= 0.0 && (x as usize) < w && (y as usize) < h {
                img[y as usize * w + x as usize] = 0xFF00_0000 | rgb;
            }
        }
    };
    // material -> (min u, min v, max u, max v, triangles)
    let mut ranges: BTreeMap<i32, (f32, f32, f32, f32, u32)> = BTreeMap::new();
    for part in &car.parts {
        for sp in part.subparts.iter().filter(|s| s.lod == 1) {
            let r = ranges.entry(sp.material).or_insert((9.0, 9.0, -9.0, -9.0, 0));
            let rgb = colour(sp.material).1;
            for t in triangles(&sp.strip, false) {
                let pts = t.map(|v| (part.uv[v * 2] * w as f32, part.uv[v * 2 + 1] * h as f32));
                for v in t {
                    r.0 = r.0.min(part.uv[v * 2]);
                    r.1 = r.1.min(part.uv[v * 2 + 1]);
                    r.2 = r.2.max(part.uv[v * 2]);
                    r.3 = r.3.max(part.uv[v * 2 + 1]);
                }
                r.4 += 1;
                for i in 0..3 {
                    plot_line(pts[i], pts[(i + 1) % 3], rgb);
                }
            }
        }
    }
    save_png(file, &img, w, h)?;
    let g = |v: f32| net_float(v, 3, true);
    for (m, r) in &ranges {
        println!(
            "  {:>2} {:<16} ({:<11}): {:>6} triangles, u {}..{}  v {}..{}",
            m,
            material_name(*m),
            colour(*m).0,
            r.4,
            g(r.0),
            g(r.2),
            g(r.1),
            g(r.3)
        );
    }
    Ok(())
}
