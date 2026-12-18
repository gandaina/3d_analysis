//! fm1rs - Rust port of fm1.exe (FM1 Xbox decoder CLI).
//! All commands of fm1.exe:
//!   fm1rs cab     list|extract|verify|hashhunt ...   archives
//!   fm1rs obj     <car_x.cab | car.carbin> <out dir> car -> OBJ per LOD + livery PNG + UV check
//!   fm1rs xpr     <file.xpr> <out.png> | <archive> <entry> <out.png> | info ... | check <cabs folder>
//!   fm1rs census  carbin|xpr <cabs folder> [-v]      grammar / layout check on every file of the game
//!   fm1rs xbeptr  <default.xbe> ...                  string pointer tables of the xbe

use fm1rs::cab::{self, Cab, CabError};
use fm1rs::{archives, census, hashhunt, obj, xbeptr, xpr};
use sha2::{Digest, Sha256};
use std::collections::HashSet;
use std::fmt::Write as _;
use std::path::{Path, PathBuf};
use std::process::ExitCode;

fn main() -> ExitCode {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let tool = args.first().map(|s| s.to_lowercase()).unwrap_or_default();
    let rest = args.get(1..).unwrap_or(&[]);
    let code = match tool.as_str() {
        "cab" => cab_main(rest),
        "xpr" => xpr::main(rest),
        "obj" => obj::main(rest),
        "census" => census::main(rest),
        "xbeptr" => xbeptr::main(rest),
        _ => {
            println!("fm1rs cab|obj|xpr|census|xbeptr ...   (see src/main.rs header)");
            1
        }
    };
    ExitCode::from(code)
}

fn cab_main(a: &[String]) -> u8 {
    let r = match (a.len(), a.first().map(String::as_str)) {
        (2, Some("list")) => list(Path::new(&a[1])),
        (3, Some("extract")) => extract(Path::new(&a[1]), Path::new(&a[2])),
        (2, Some("verify")) => verify(Path::new(&a[1])),
        (n, Some("hashhunt")) if n >= 2 => match a.get(2).map_or(Ok(8), |s| s.parse::<usize>()) {
            Ok(records) => hashhunt::run(Path::new(&a[1]), records),
            Err(e) => Err(CabError(format!("records: {}", e))),
        },
        _ => {
            println!("fm1rs cab list <file> | extract <file> <outdir> | verify <folder> | hashhunt <file> [records]");
            return 1;
        }
    };
    r.unwrap_or_else(|e| {
        eprintln!("ERROR: {}", e);
        2
    })
}

fn by_path_offset(c: &Cab) -> Vec<&cab::CabEntry> {
    let mut v: Vec<_> = c.entries.iter().collect();
    v.sort_by_key(|e| e.path_offset);
    v
}

fn list(file: &Path) -> Result<u8, CabError> {
    let c = Cab::load(file)?;
    let ca2 = if c.ca2_chunks > 0 { format!(", ca2 chunks {}", c.ca2_chunks) } else { String::new() };
    println!(
        "version {}, {} entries, base '{}', 0x0C={}, unpacked {}{}",
        c.version, c.count, c.base_path, c.flags0c, c.unpacked_size, ca2
    );
    for e in by_path_offset(&c) {
        println!(
            "{:08X} {:>10} {:>10} {} {:08X} {}",
            e.data_offset,
            e.size,
            e.compressed_size,
            if e.stored() { "S" } else { "z" },
            e.hash,
            c.full_path(e)
        );
    }
    for p in &c.problems {
        println!("PROBLEM: {}", p);
    }
    Ok(if c.problems.is_empty() { 0 } else { 3 })
}

/// Rejects empty parts, ".", "..", ':' and control characters (no writing outside outDir).
fn safe_relative(p: &str) -> Result<PathBuf, CabError> {
    let parts: Vec<&str> = p.split(['\\', '/']).collect();
    let bad = |s: &&str| s.is_empty() || *s == "." || *s == ".." || s.contains(':') || s.chars().any(|ch| (ch as u32) < 32);
    if parts.iter().any(bad) {
        return Err(CabError(format!("unsafe path in archive: {}", p)));
    }
    Ok(parts.iter().collect())
}

fn io(e: std::io::Error) -> CabError {
    CabError(e.to_string())
}

fn extract(file: &Path, out_dir: &Path) -> Result<u8, CabError> {
    let c = Cab::load(file)?;
    let mut csv = String::from("index,hash,stored,compressed,size,sha256,path\r\n");
    let mut seen = HashSet::new();
    let mut total: u64 = 0;
    for e in by_path_offset(&c) {
        let rel = safe_relative(&c.full_path(e))?;
        let rel_s = rel.to_string_lossy().into_owned();
        if !seen.insert(rel_s.to_lowercase()) {
            return Err(CabError(format!("duplicate path {}", rel_s)));
        }
        let p = c.payload(e)?;
        let dest = out_dir.join(&rel);
        std::fs::create_dir_all(dest.parent().unwrap()).map_err(io)?;
        std::fs::write(&dest, &p).map_err(io)?;
        total += p.len() as u64;
        let sha: String = Sha256::digest(&p).iter().map(|b| format!("{:02x}", b)).collect();
        let _ = write!(
            csv,
            "{},{:08X},{},{},{},{},{}\r\n",
            e.index, e.hash, e.stored() as u8, e.compressed_size, e.size, sha, rel_s
        );
    }
    let name = file.file_name().unwrap().to_string_lossy();
    std::fs::write(out_dir.join(format!("{}.manifest.csv", name)), csv).map_err(io)?;
    println!("OK: {} files, {} bytes -> {}", c.count, total, out_dir.display());
    for p in &c.problems {
        println!("PROBLEM: {}", p);
    }
    Ok(0)
}

/// Path.GetExtension: from the last '.' of the last path part, "" if none or if '.' is last.
fn extension(p: &str) -> &str {
    let name = p.rsplit(['\\', '/']).next().unwrap_or(p);
    match name.rfind('.') {
        Some(i) if i + 1 < name.len() => &name[i..],
        _ => "",
    }
}

/// Counter that keeps first-seen order (like a .NET Dictionary), with an optional case-folded key.
struct Tally(Vec<(String, u64)>, bool);
impl Tally {
    fn add(&mut self, k: &str) {
        let fold = self.1;
        match self.0.iter_mut().find(|(x, _)| if fold { x.eq_ignore_ascii_case(k) } else { x == k }) {
            Some((_, n)) => *n += 1,
            None => self.0.push((k.to_string(), 1)),
        }
    }
}

fn verify(folder: &Path) -> Result<u8, CabError> {
    let files = archives(folder)?;

    let (mut bad, mut entries, mut stored, mut zlibbed) = (0, 0u64, 0u64, 0u64);
    let mut f0c = Tally(Vec::new(), false);
    let mut ext = Tally(Vec::new(), true);
    let mut bases = Vec::new();
    for f in &files {
        let fname = f.file_name().unwrap().to_string_lossy().into_owned();
        let mut problems: Vec<String> = Vec::new();
        match Cab::load(f) {
            Ok(c) => {
                problems.extend(c.problems.iter().cloned());
                for e in &c.entries {
                    if let Err(x) = c.payload(e) {
                        problems.push(format!("record {} {}: {}", e.index, e.path, x));
                    }
                    if e.stored() {
                        stored += 1
                    } else {
                        zlibbed += 1
                    }
                    ext.add(extension(&e.path));
                }
                entries += c.count as u64;
                let all = if c.entries.iter().all(|e| e.stored()) { " (all stored)" } else { "" };
                f0c.add(&format!("0x0C={}{}", c.flags0c, all));
                if !c.base_path.is_empty() {
                    bases.push(format!("{}='{}'", fname, c.base_path));
                }
            }
            Err(x) => problems.push(format!("FATAL {}", x)),
        }
        if !problems.is_empty() {
            bad += 1;
            let first: Vec<_> = problems.iter().take(4).cloned().collect();
            println!("{}: {}", fname, first.join(" | "));
        }
    }
    println!();
    println!(
        "{} archives, {} with problems; {} entries: {} zlib, {} stored",
        files.len(),
        bad,
        entries,
        zlibbed,
        stored
    );
    let j = |t: &Tally| t.0.iter().map(|(k, v)| format!("{} x{}", k, v)).collect::<Vec<_>>().join(", ");
    println!("header 0x0C: {}", j(&f0c));
    println!("base paths: {}", bases.join(", "));
    let mut ev = ext.0.clone();
    ev.sort_by(|a, b| b.1.cmp(&a.1)); // stable, like OrderByDescending
    let es: Vec<_> = ev.iter().map(|(k, v)| format!("{} {}", if k.is_empty() { "(none)" } else { k }, v)).collect();
    println!("extensions: {}", es.join(", "));
    Ok(if bad == 0 { 0 } else { 3 })
}
