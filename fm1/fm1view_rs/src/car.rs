//! One FM1 .carbin (a car or a wheel) as a viewer car. Port of Fm1CarModel.cs; the rules are the old fm1studio's:
//! - LODs: the Lod numbers of the subparts (1-5 on the cars; LOD1 is the best).
//! - Parts: the carbin parts with subparts in the LOD, with Turn10's stored names (the key); Part v1 = "Part".
//! - Meshes: one per subpart, named by the material enum, triangles from the strip (even/odd rule, flip = false).
//! - Textures: livery0hi.xpr on every material of a car; Body = atlas with the paint filled under its alpha,
//!   CarbonFiber = atlas over dark grey. Window, BlackGlass, RedGlass, HeadlightGlass blended at 0.55.
//! - Paint picker: livery0..n.livery ("override red= green= blue=").
//! Axes: FM1 is left-handed, front +Z. The common frame is right-handed, front +Z: x is negated.

use crate::scene::*;
use fm1rs::cab::{CabError, Result};
use fm1rs::model::{material_name, material_transparent, triangles, Car, Part, Subpart};
use fm1rs::xpr::XprTexture;
use std::collections::HashMap;
use std::rc::Rc;

pub struct Paint {
    pub file: String,
    pub rgb: [u8; 3],
    pub shader: String,
}

impl Paint {
    /// Picker text, as the C#: "livery0 shader (RR GG BB)".
    pub fn label(&self) -> String {
        let sh = if self.shader.is_empty() { String::new() } else { format!(" {}", self.shader) };
        format!("{}{} ({:02X} {:02X} {:02X})", self.file, sh, self.rgb[0], self.rgb[1], self.rgb[2])
    }
}

pub struct LodInfo {
    pub index: i32,
    pub label: String,
}

pub struct CarModel {
    pub name: String,
    pub source: String,
    car: Car,
    pub lods: Vec<LodInfo>,
    pub paints: Vec<Paint>,
    pub paint: usize,
    livery: Option<(Vec<u32>, usize, usize)>, // ARGB, width, height
    raw: Option<Rc<SceneTexture>>,
    painted: Option<Rc<SceneTexture>>,
    carbon: Option<Rc<SceneTexture>>,
    materials: HashMap<i32, Rc<SceneMaterial>>,
    pub notes: Vec<String>,
}

impl CarModel {
    /// `read_nearby(rel)` = a file next to the carbin (liveries\standard\...).
    pub fn new(name: &str, source: &str, carbin: &[u8], is_car: bool, read_nearby: &dyn Fn(&str) -> Option<Vec<u8>>) -> Result<Self> {
        let car = Car::parse(carbin)?;
        let mut lod_ids: Vec<i32> = car.parts.iter().flat_map(|p| p.subparts.iter().map(|s| s.lod)).collect();
        lod_ids.sort();
        lod_ids.dedup();
        let mut lods: Vec<LodInfo> = lod_ids
            .iter()
            .map(|&l| {
                let tris: usize = car
                    .parts
                    .iter()
                    .flat_map(|p| p.subparts.iter().filter(|s| s.lod == l))
                    .map(|s| triangles(&s.strip, false).count())
                    .sum();
                LodInfo { index: l, label: format!("LOD{} ({} tris)", l, thousands(tris)) }
            })
            .collect();
        if lods.is_empty() {
            lods.push(LodInfo { index: 1, label: "LOD1 (empty)".into() });
        }
        let mut m = CarModel {
            name: name.to_string(),
            source: source.to_string(),
            car,
            lods,
            paints: Vec::new(),
            paint: 0,
            livery: None,
            raw: None,
            painted: None,
            carbon: None,
            materials: HashMap::new(),
            notes: Vec::new(),
        };
        if is_car {
            m.load_livery(read_nearby)?;
        }
        Ok(m)
    }

    fn load_livery(&mut self, read: &dyn Fn(&str) -> Option<Vec<u8>>) -> Result<()> {
        let Some(x) = read("liveries\\standard\\livery0hi.xpr") else {
            self.notes.push("no liveries\\standard\\livery0hi.xpr: flat colours".into());
            return Ok(());
        };
        let t = XprTexture::parse(&x)?;
        let (mut px, mut w, h) = t.decode_top()?;
        if t.depth > 1 {
            // volume: keep the first slice
            w /= t.depth;
            px = (0..h).flat_map(|y| px[y * w * t.depth..y * w * t.depth + w].to_vec()).collect();
        }
        self.notes.push(format!("livery0hi.xpr {}", t.describe()));
        for n in 0..64 {
            let Some(lv) = read(&format!("liveries\\standard\\livery{}.livery", n)) else {
                if n == 0 {
                    continue;
                }
                break;
            };
            let txt = String::from_utf8_lossy(&lv);
            let Some(rgb) = parse_override(&txt) else { continue };
            self.paints.push(Paint { file: format!("livery{}", n), rgb, shader: parse_shader(&txt) });
        }
        if self.paints.is_empty() {
            self.paints.push(Paint { file: "default".into(), rgb: [140, 140, 140], shader: String::new() }); // fm1studio's ModelInfo.Paint
        }
        self.raw = Some(Rc::new(texture("livery0hi", &px, w, h)));
        self.carbon = Some(Rc::new(texture("livery0hi_carbon", &fill_under(&px, [38, 38, 42]), w, h)));
        self.livery = Some((px, w, h));
        self.set_paint(0);
        Ok(())
    }

    pub fn set_paint(&mut self, i: usize) {
        if self.paints.is_empty() {
            return;
        }
        self.paint = i.min(self.paints.len() - 1);
        if let Some((px, w, h)) = &self.livery {
            let p = &self.paints[self.paint];
            self.painted = Some(Rc::new(texture(&format!("livery0hi_{}", p.file), &fill_under(px, p.rgb), *w, *h)));
        }
        self.materials.clear();
    }

    fn material(&mut self, m: i32) -> Rc<SceneMaterial> {
        if let Some(x) = self.materials.get(&m) {
            return x.clone();
        }
        let tex = if self.raw.is_none() {
            None
        } else if m == 1 {
            self.painted.clone()
        } else if m == 19 {
            self.carbon.clone()
        } else {
            self.raw.clone()
        };
        let glass = material_transparent(m);
        let rgb = if tex.is_some() {
            [1.0; 3]
        } else if m == 1 && !self.paints.is_empty() {
            self.paints[self.paint].rgb.map(|c| c as f32 / 255.0)
        } else if m == 1 {
            [140.0 / 255.0; 3]
        } else {
            utilities(m)
        };
        let chrome = matches!(m, 7 | 17 | 22 | 23);
        let rubber = matches!(m, 8 | 9 | 10 | 21);
        let mut note = format!("FM1 material {} ({})", m, material_name(m));
        if let Some(t) = &tex {
            note += &format!(", texture {}", t.name);
        }
        if glass {
            note += ", see-through 0.55 (fm1studio)";
        }
        // Metallic / roughness are preview hints only (FM1's own values are in GlobalMaterialSettings.xml, not read).
        let mat = Rc::new(SceneMaterial {
            name: material_name(m),
            base_color: [rgb[0], rgb[1], rgb[2], if glass { 0.55 } else { 1.0 }],
            texture: tex,
            alpha: if glass { AlphaMode::Blend } else { AlphaMode::Opaque },
            alpha_cutoff: 0.5,
            metallic: if chrome { 1.0 } else { 0.0 },
            roughness: if m == 1 {
                0.25
            } else if chrome {
                0.15
            } else if glass {
                0.1
            } else if rubber {
                0.85
            } else {
                0.6
            },
            note,
        });
        self.materials.insert(m, mat.clone());
        mat
    }

    pub fn build_scene(&mut self, lod: i32) -> Result<Scene> {
        let mut scene = Scene { lod, parts: Vec::new() };
        let mut keys: HashMap<String, usize> = HashMap::new();
        // Parts are taken out of self.car for the loop because material() needs &mut self.
        let parts = std::mem::take(&mut self.car.parts);
        let mut result = Ok(());
        for part in &parts {
            let subs: Vec<&Subpart> = part.subparts.iter().filter(|s| s.lod == lod).collect();
            if subs.is_empty() {
                continue;
            }
            let name = part.name.clone().unwrap_or_else(|| "Part".into());
            // Same name twice in one carbin (Part v1 "Part"): the key gets #2, #3... so the ticks stay apart.
            let k = keys.entry(name.clone()).or_insert(0);
            *k += 1;
            let key = if *k == 1 { name.clone() } else { format!("{}#{}", name, k) };
            let mut sp = ScenePart { name, key, meshes: Vec::new() };
            let mut mesh_names: HashMap<String, usize> = HashMap::new();
            for s in subs {
                match self.mesh(part, s, &mut mesh_names) {
                    Ok(Some(m)) => sp.meshes.push(m),
                    Ok(None) => {}
                    Err(e) => {
                        result = Err(e);
                        break;
                    }
                }
            }
            if !sp.meshes.is_empty() {
                scene.parts.push(sp);
            }
        }
        self.car.parts = parts;
        result.map(|_| scene)
    }

    fn mesh(&mut self, part: &Part, s: &Subpart, names: &mut HashMap<String, usize>) -> Result<Option<SceneMesh>> {
        let mut map: HashMap<usize, u32> = HashMap::new();
        let mut order: Vec<usize> = Vec::new();
        let mut idx: Vec<u32> = Vec::new();
        for t in triangles(&s.strip, false) {
            for v in t {
                if v >= part.count {
                    return Err(CabError(format!(
                        "{}: strip index {} >= {} vertices",
                        part.name.as_deref().unwrap_or("Part"),
                        v,
                        part.count
                    )));
                }
                let n = *map.entry(v).or_insert_with(|| {
                    order.push(v);
                    (order.len() - 1) as u32
                });
                idx.push(n);
            }
        }
        if idx.is_empty() {
            return Ok(None);
        }
        let (mut pos, mut nrm, mut uv) = (Vec::new(), Vec::new(), Vec::new());
        for &v in &order {
            pos.push([-part.pos[v * 3], part.pos[v * 3 + 1], part.pos[v * 3 + 2]]);
            let n = [-part.nrm[v * 3], part.nrm[v * 3 + 1], part.nrm[v * 3 + 2]];
            let l2 = n[0] * n[0] + n[1] * n[1] + n[2] * n[2];
            nrm.push(if l2 > 1e-12 { n.map(|c| c / l2.sqrt()) } else { n });
            uv.push([part.uv[v * 2], part.uv[v * 2 + 1]]); // image space already
        }
        let mname = material_name(s.material);
        let c = names.entry(mname.clone()).or_insert(0);
        *c += 1;
        let name = if *c == 1 { mname } else { format!("{}_{}", mname, c) };
        Ok(Some(SceneMesh { name, positions: pos, normals: nrm, uvs: uv, indices: idx, material: self.material(s.material) }))
    }

    /// Report lines (status / --shot): version, parts, LODs, wheel centres, paint, notes.
    pub fn report(&self) -> Vec<String> {
        let c = &self.car;
        let lods: Vec<String> = self.lods.iter().map(|l| l.index.to_string()).collect();
        let mut first = format!("fm1: {}: Car v{}, {} parts, LODs {}", self.source, c.version, c.parts.len(), lods.join(","));
        if c.attribs.len() >= 12 {
            let a = &c.attribs;
            let w: Vec<String> = (0..4).map(|i| format!("({:.3},{:.3},{:.3})", a[i * 3], a[i * 3 + 1], a[i * 3 + 2])).collect();
            first += &format!(", wheel centres (Attribs, FM1 axes) {}", w.join(" "));
        }
        let mut r = vec![first];
        if let Some(p) = self.paints.get(self.paint) {
            r.push(format!("fm1: paint {} = {} {} {}", p.file, p.rgb[0], p.rgb[1], p.rgb[2]));
        }
        r.extend(self.notes.iter().map(|n| format!("fm1: {}", n)));
        r
    }
}

/// fm1studio Utilities: flat colours without a livery.
fn utilities(m: i32) -> [f32; 3] {
    match m {
        1 => [0.6; 3],
        2 | 28 => [0.55, 0.65, 0.75],
        7 | 17 | 22 | 23 => [0.85; 3],
        8 | 9 | 10 | 21 => [0.12; 3],
        3 | 16 | 30 => [0.8, 0.1, 0.1],
        _ => [0.55; 3],
    }
}

/// fm1studio FillUnder: the colour shows where the atlas is transparent (the paint areas of the body).
fn fill_under(px: &[u32], under: [u8; 3]) -> Vec<u32> {
    px.iter()
        .map(|&c| {
            let a = (c >> 24) & 255;
            let mix = |s: u32, u: u8| (((c >> s) & 255) * a + u as u32 * (255 - a)) / 255;
            0xFF00_0000 | mix(16, under[0]) << 16 | mix(8, under[1]) << 8 | mix(0, under[2])
        })
        .collect()
}

pub fn argb_to_rgba(px: &[u32]) -> Vec<u8> {
    px.iter().flat_map(|&c| [(c >> 16) as u8, (c >> 8) as u8, c as u8, (c >> 24) as u8]).collect()
}

fn texture(name: &str, argb: &[u32], w: usize, h: usize) -> SceneTexture {
    SceneTexture { name: name.to_string(), width: w, height: h, rgba: argb_to_rgba(argb) }
}

/// Regex `override\s+red=(\d+)\s+green=(\d+)\s+blue=(\d+)`, by hand.
fn parse_override(txt: &str) -> Option<[u8; 3]> {
    let mut from = 0;
    while let Some(i) = txt[from..].find("override") {
        let mut s = &txt[from + i + "override".len()..];
        let mut out = [0u8; 3];
        let mut ok = true;
        for (k, key) in ["red=", "green=", "blue="].iter().enumerate() {
            let t = s.trim_start();
            if t.len() == s.len() || !t.starts_with(key) {
                ok = false;
                break;
            }
            let t = &t[key.len()..];
            let n = t.bytes().take_while(u8::is_ascii_digit).count();
            match t[..n].parse::<u32>() {
                Ok(v) if n > 0 => out[k] = v.min(255) as u8,
                _ => {
                    ok = false;
                    break;
                }
            }
            s = &t[n..];
        }
        if ok {
            return Some(out);
        }
        from += i + 1;
    }
    None
}

/// Regex `<shaders\s+name="([^"]*)"` -> the file name without extension.
fn parse_shader(txt: &str) -> String {
    let mut from = 0;
    while let Some(i) = txt[from..].find("<shaders") {
        let s = &txt[from + i + "<shaders".len()..];
        let t = s.trim_start();
        if t.len() < s.len() {
            if let Some(rest) = t.strip_prefix("name=\"") {
                if let Some(end) = rest.find('"') {
                    let v = &rest[..end];
                    let file = v.rsplit(['\\', '/']).next().unwrap_or(v);
                    return match file.rfind('.') {
                        Some(d) => file[..d].to_string(),
                        None => file.to_string(),
                    };
                }
            }
        }
        from += i + 1;
    }
    String::new()
}

/// "{0:N0}" with the Italian thousands separator, as the C# window shows it.
pub fn thousands(n: usize) -> String {
    let s = n.to_string();
    let mut out = String::new();
    for (i, ch) in s.chars().enumerate() {
        if i > 0 && (s.len() - i) % 3 == 0 {
            out.push('.');
        }
        out.push(ch);
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn livery_text() {
        assert_eq!(parse_override("x override  red=12 green=3\tblue=255 y"), Some([12, 3, 255]));
        assert_eq!(parse_override("overridered=1 green=2 blue=3"), None);
        assert_eq!(parse_shader(r#"<shaders name="media\cars\metal.fx" />"#), "metal");
        assert_eq!(thousands(10143), "10.143");
        assert_eq!(thousands(100), "100");
    }
}
