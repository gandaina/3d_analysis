//! FM1 game adapter: data folder, car/wheel list, opening a model. Port of Fm1Game.cs.
//! Wheels are not attached to cars: the car -> wheel link is not decoded (fm1_names.md, open point 1).

use crate::car::CarModel;
use fm1rs::cab::{Cab, CabError, Result, MAGIC, RECORD_SIZE, RECORD_TABLE};
use std::collections::HashMap;
use std::io::{Read, Seek, SeekFrom};
use std::path::{Path, PathBuf};
use std::sync::{Arc, Mutex, OnceLock};

pub const CARS: &str = "Cars";
pub const WHEELS: &str = "Wheels";
const MEGA_MODELS: &str = "Mega.ca2";
const MEGA_TEXTURES: &str = "MegaXPR.ca2";
pub const DEFAULT_DATA_FOLDER: &str = r"F:\Xenia\Games\FM1_Extracted\media\cabs";

#[derive(Clone)]
pub struct CarEntry {
    /// "<archive>|<path inside>", or the path of a loose .carbin
    pub id: String,
    pub name: String,
    pub group: &'static str,
    /// archive file name + inner path (shown as a tooltip)
    pub info: String,
}

fn err(s: String) -> CabError {
    CabError(s)
}

fn is_cabs(d: &Path) -> bool {
    d.is_dir()
        && (d.join(MEGA_MODELS).is_file()
            || std::fs::read_dir(d).map_or(false, |r| {
                r.filter_map(|e| e.ok()).any(|e| {
                    let n = e.file_name().to_string_lossy().to_lowercase();
                    n.starts_with("car_") && n.ends_with(".cab")
                })
            }))
}

/// The picked folder, or its cabs / media\cabs.
pub fn resolve_data_folder(picked: &Path) -> std::result::Result<PathBuf, String> {
    let full = std::path::absolute(picked).unwrap_or_else(|_| picked.to_path_buf());
    for p in [full.clone(), full.join("cabs"), full.join("media").join("cabs")] {
        if is_cabs(&p) {
            return Ok(p);
        }
    }
    Err(format!(
        "No car_*.cab / Mega.ca2 in {}: pick the extracted FM1 game folder or its media\\cabs.",
        full.display()
    ))
}

/// Archives shared by the cars of one data folder, loaded once (thread-safe).
#[derive(Default, Clone)]
pub struct SharedCabs(Arc<Mutex<HashMap<String, Arc<OnceLock<Option<Arc<Cab>>>>>>>);

impl SharedCabs {
    pub fn get(&self, folder: &Path, file: &str) -> Option<Arc<Cab>> {
        let path = folder.join(file);
        let cell = {
            let mut m = self.0.lock().unwrap();
            m.entry(path.to_string_lossy().to_lowercase()).or_default().clone()
        };
        // loaded outside the lock: another archive can load at the same time
        cell.get_or_init(|| if path.is_file() { Cab::load(&path).ok().map(Arc::new) } else { None }).clone()
    }
}

/// Full paths (base path + path) of a .cab, from the header and path table only (Fm1CabIndex.Paths).
fn cab_paths(file: &Path) -> Result<Vec<String>> {
    let mut f = std::fs::File::open(file).map_err(|e| err(e.to_string()))?;
    let mut head = vec![0u8; RECORD_TABLE];
    f.read_exact(&mut head).map_err(|e| err(e.to_string()))?;
    let u32at = |o: usize| u32::from_le_bytes(head[o..o + 4].try_into().unwrap());
    if u32at(0) != MAGIC {
        return Err(err("not an FM1 CAB (a .ca2 must be inflated)".into()));
    }
    let (count, table) = (u32at(8) as u64, u32at(0x18) as usize);
    let base_field = &head[0x32..0x132];
    let base_len = base_field.iter().position(|&b| b == 0).unwrap_or(base_field.len());
    let base = fm1rs::cab::ascii(&base_field[..base_len]);
    f.seek(SeekFrom::Start(RECORD_TABLE as u64 + count * RECORD_SIZE as u64)).map_err(|e| err(e.to_string()))?;
    let mut t = vec![0u8; table];
    f.read_exact(&mut t).map_err(|e| err(e.to_string()))?;
    Ok(t.split(|&b| b == 0).take(count as usize).map(|s| format!("{}{}", base, fm1rs::cab::ascii(s))).collect())
}

fn is_carbin(p: &str) -> bool {
    p.to_ascii_lowercase().ends_with(".carbin")
}

fn file_name(p: &str) -> &str {
    p.rsplit(['\\', '/']).next().unwrap_or(p)
}

fn is_car_model(inner: &str) -> bool {
    file_name(inner).eq_ignore_ascii_case("car.carbin")
}

/// cars\abflugsupra\car.carbin -> "abflugsupra"; tires\art\abflugsupra\tire.carbin -> "abflugsupra_tire";
/// cars\gto\tire.carbin (inside car_gto.cab) -> "cars_gto_tire".
pub fn model_name(inner: &str) -> String {
    let p = inner.replace('/', "\\");
    if is_car_model(&p) {
        let dir = p.rsplit_once('\\').map_or("", |x| x.0);
        let car = file_name(dir);
        return if car.is_empty() { "car".into() } else { car.to_string() };
    }
    const PREFIX: &str = "tires\\art\\";
    let p = if p.len() >= PREFIX.len() && p[..PREFIX.len()].eq_ignore_ascii_case(PREFIX) { &p[PREFIX.len()..] } else { &p[..] };
    let stem = match p.rfind('.') {
        Some(i) if !p[i..].contains('\\') => &p[..i],
        _ => p,
    };
    stem.replace('\\', "_")
}

fn entry(id: String, inner: &str, source: &str) -> CarEntry {
    CarEntry {
        id,
        name: model_name(inner),
        group: if is_car_model(inner) { CARS } else { WHEELS },
        info: format!("{} {}", source, inner),
    }
}

/// Cars (one per car_*.cab) then wheels (car cabs + Mega.ca2), each sorted by name; names made unique.
pub fn list_cars(folder: &Path, shared: &SharedCabs) -> Vec<CarEntry> {
    let (mut cars, mut wheels) = (Vec::new(), Vec::new());
    let mut cabs: Vec<PathBuf> = std::fs::read_dir(folder)
        .map(|r| r.filter_map(|e| e.ok().map(|e| e.path())).collect())
        .unwrap_or_default();
    cabs.retain(|p| p.extension().is_some_and(|x| x.eq_ignore_ascii_case("cab")));
    cabs.sort_by_key(|p| p.to_string_lossy().to_lowercase());
    for cab in &cabs {
        let Ok(paths) = cab_paths(cab) else { continue };
        let src = cab.file_name().unwrap().to_string_lossy().into_owned();
        for p in paths.iter().filter(|p| is_carbin(p)) {
            let e = entry(format!("{}|{}", cab.display(), p), p, &src);
            if e.group == CARS { cars.push(e) } else { wheels.push(e) }
        }
    }
    if let Some(mega) = shared.get(folder, MEGA_MODELS) {
        let mut inner: Vec<String> = mega.entries.iter().map(|e| mega.full_path(e)).filter(|p| is_carbin(p)).collect();
        inner.sort_by_key(|p| p.to_lowercase());
        for p in inner {
            wheels.push(entry(format!("{}|{}", folder.join(MEGA_MODELS).display(), p), &p, MEGA_MODELS));
        }
    }
    cars.sort_by_key(|c| c.name.to_lowercase());
    wheels.sort_by_key(|c| c.name.to_lowercase());
    let mut seen: HashMap<String, usize> = HashMap::new();
    cars.into_iter()
        .chain(wheels)
        .map(|mut e| {
            let n = seen.entry(e.name.to_lowercase()).or_insert(0);
            *n += 1;
            if *n > 1 {
                e.name = format!("{}_{}", e.name, n);
            }
            e
        })
        .collect()
}

/// A .xpr the Textures tab can show (phase 2): path, where it comes from, its bytes.
pub struct XprSource {
    pub path: String,
    pub source: String,
    #[allow(dead_code)] // the Textures tab preview reads it (phase 2)
    pub data: Arc<dyn Fn() -> Option<Vec<u8>> + Send + Sync>,
}

pub fn open_car(entry: &CarEntry, shared: &SharedCabs) -> Result<(CarModel, Vec<XprSource>)> {
    let Some((archive, inner)) = entry.id.split_once('|') else {
        // loose .carbin: the livery files are looked up next to it
        let file = Path::new(&entry.id);
        let dir = file.parent().unwrap_or(Path::new(".")).to_path_buf();
        let data = std::fs::read(file).map_err(|e| err(e.to_string()))?;
        let read = move |rel: &str| std::fs::read(dir.join(rel)).ok();
        let car = CarModel::new(&entry.name, &entry.id, &data, is_car_model(&entry.id), &read)?;
        return Ok((car, Vec::new()));
    };
    let archive_path = Path::new(archive);
    let folder = archive_path.parent().unwrap_or(Path::new("."));
    let is_mega = file_name(archive).eq_ignore_ascii_case(MEGA_MODELS);
    let cab = if is_mega { shared.get(folder, MEGA_MODELS) } else { Cab::load(archive_path).ok().map(Arc::new) };
    let Some(cab) = cab else { return Err(err(format!("archive not found: {}", archive))) };
    let index: HashMap<String, usize> =
        cab.entries.iter().enumerate().map(|(i, e)| (cab.full_path(e).to_lowercase(), i)).collect();
    let Some(&me) = index.get(&inner.to_lowercase()) else {
        return Err(err(format!("{} is not in {}", inner, archive)));
    };
    let dir = inner.rsplit_once('\\').map_or("", |x| x.0).to_string();
    let near = |rel: &str| {
        let key = if dir.is_empty() { rel.to_lowercase() } else { format!("{}\\{}", dir, rel).to_lowercase() };
        index.get(&key).and_then(|&i| cab.payload(&cab.entries[i]).ok())
    };

    // Textures tab: the .xpr of the car archive, or of the wheel's folder in MegaXPR.ca2.
    let mut tex = Vec::new();
    let arc_name = file_name(archive).to_string();
    if !is_mega {
        for (i, e) in cab.entries.iter().enumerate() {
            if e.path.to_lowercase().ends_with(".xpr") {
                let c = cab.clone();
                tex.push(XprSource { path: cab.full_path(e), source: arc_name.clone(), data: Arc::new(move || c.payload(&c.entries[i]).ok()) });
            }
        }
    }
    if !is_car_model(inner) {
        if let Some(xpr) = shared.get(folder, MEGA_TEXTURES) {
            let wf = format!("{}\\", dir).to_lowercase();
            for (i, e) in xpr.entries.iter().enumerate() {
                let full = xpr.full_path(e);
                let low = full.to_lowercase();
                if low.starts_with(&wf) && !low[wf.len()..].contains('\\') && low.ends_with(".xpr") {
                    let c = xpr.clone();
                    tex.push(XprSource { path: full, source: MEGA_TEXTURES.into(), data: Arc::new(move || c.payload(&c.entries[i]).ok()) });
                }
            }
        }
    }
    let data = cab.payload(&cab.entries[me])?;
    let car = CarModel::new(&entry.name, &format!("{} {}", archive, inner), &data, is_car_model(inner), &near)?;
    Ok((car, tex))
}

#[cfg(test)]
mod tests {
    use super::model_name;

    #[test]
    fn names() {
        assert_eq!(model_name(r"cars\abflugsupra\car.carbin"), "abflugsupra");
        assert_eq!(model_name(r"tires\art\abflugsupra\tire.carbin"), "abflugsupra_tire");
        assert_eq!(model_name(r"tires\art\rotors.carbin"), "rotors");
        assert_eq!(model_name(r"cars\gto\tire.carbin"), "cars_gto_tire");
    }
}
