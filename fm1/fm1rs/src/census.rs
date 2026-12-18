//! Checks the FM1 .carbin grammar and the XPR0 layout on every file inside the game archives,
//! reading them straight from the .cab/.ca2 files (nothing is extracted). Port of fm1census.cs.
//!
//!   fm1rs census carbin <cabs folder> [-v]
//!   fm1rs census xpr    <cabs folder> [-v]

use crate::cab::{ascii, Cab, CabError, Result};
use crate::le::{i32le, u16le, u32le, u8at};
use std::cmp::Ordering;
use std::path::Path;

macro_rules! bail {
    ($($t:tt)*) => { return Err(CabError(format!($($t)*))) };
}

// ---- text helpers that copy .NET behaviour -------------------------------------------------

/// String order of .NET's default comparer (ICU root collation), enough for ASCII:
/// spaces < punctuation (CLDR order) < digits < letters (case-insensitive); ties: lowercase first.
pub fn culture_cmp(a: &str, b: &str) -> Ordering {
    const PUNCT: &str = "_-,;:!?.'\"()[]{}@*/\\&#%`^+<=>|~$";
    let primary = |c: char| -> (u8, u32) {
        if c.is_whitespace() {
            (0, c as u32)
        } else if let Some(i) = PUNCT.find(c) {
            (1, i as u32)
        } else if c.is_ascii_digit() {
            (2, c as u32)
        } else {
            (3, c.to_ascii_lowercase() as u32)
        }
    };
    let pa = a.chars().map(primary);
    let pb = b.chars().map(primary);
    pa.cmp(pb).then_with(|| {
        // tertiary: at the first case difference, lowercase sorts first
        a.chars().zip(b.chars()).map(|(x, y)| y.is_ascii_uppercase().cmp(&x.is_ascii_uppercase())).find(|o| o.is_ne()).unwrap_or(Ordering::Equal).reverse()
    })
}

/// Regex.Replace(msg, "0x[0-9A-F]+|[+-]?\d+", "#"): groups error messages that differ only in numbers.
fn numbers_to_hash(s: &str) -> String {
    let b = s.as_bytes();
    let (mut out, mut i) = (String::new(), 0);
    while i < b.len() {
        let hex = |k: usize| k < b.len() && matches!(b[k], b'0'..=b'9' | b'A'..=b'F');
        if b[i] == b'0' && b.get(i + 1) == Some(&b'x') && hex(i + 2) {
            i += 2;
            while hex(i) {
                i += 1;
            }
            out.push('#');
            continue;
        }
        let sign = matches!(b[i], b'+' | b'-') as usize;
        if b.get(i + sign).is_some_and(u8::is_ascii_digit) {
            i += sign;
            while b.get(i).is_some_and(u8::is_ascii_digit) {
                i += 1;
            }
            out.push('#');
            continue;
        }
        out.push(b[i] as char);
        i += 1;
    }
    out
}

/// "{0:+#;-#}": signed number with an explicit '+'.
fn signed(v: i64) -> String {
    if v > 0 {
        format!("+{}", v)
    } else {
        v.to_string()
    }
}

// ---- tally ----------------------------------------------------------------------------------

/// table -> (key -> count), both in first-seen order like a .NET Dictionary.
#[derive(Default)]
struct Tally(Vec<(String, Vec<(String, u64)>)>);

impl Tally {
    fn add(&mut self, table: &str, key: impl ToString) {
        let k = key.to_string();
        let t = match self.0.iter().position(|(n, _)| n == table) {
            Some(i) => &mut self.0[i].1,
            None => {
                self.0.push((table.to_string(), Vec::new()));
                &mut self.0.last_mut().unwrap().1
            }
        };
        match t.iter_mut().find(|(x, _)| *x == k) {
            Some((_, n)) => *n += 1,
            None => t.push((k, 1)),
        }
    }

    fn print(&self, top: usize) {
        let mut tables: Vec<_> = self.0.iter().collect();
        tables.sort_by(|a, b| culture_cmp(&a.0, &b.0));
        for (name, keys) in tables {
            let mut k = keys.clone();
            k.sort_by(|a, b| b.1.cmp(&a.1)); // stable: ties keep first-seen order
            let shown: Vec<_> = k.iter().take(top).map(|(x, n)| format!("{} x{}", x, n)).collect();
            let more = if keys.len() > top { format!(" ... ({} keys)", keys.len()) } else { String::new() };
            println!("{}: {}{}", name, shown.join(", "), more);
        }
    }
}

// ---- strict chunk reader: [u32 size incl. header][u32 version][name\0][data] -----------------

struct Reader<'a> {
    d: &'a [u8],
    p: usize,
}

impl Reader<'_> {
    fn i32(&mut self) -> Result<i32> {
        let v = i32le(self.d, self.p)?;
        self.p += 4;
        Ok(v)
    }

    /// Name at chunk start `at` (+8): up to 40 characters, stops at NUL or the end.
    fn peek_name(&self, at: usize) -> String {
        let s = self.d.get(at + 8..).unwrap_or(&[]);
        let n = s.iter().take(40).take_while(|&&b| b != 0).count();
        ascii(&s[..n])
    }

    /// Opens a chunk, checks its name (None = any), returns (end, version, name).
    fn open(&mut self, expect: Option<&str>, t: &mut Tally) -> Result<(usize, i32, String)> {
        let start = self.p;
        if self.p + 9 > self.d.len() {
            bail!("chunk header past end at 0x{:X}", self.p);
        }
        let size = self.i32()?;
        let ver = self.i32()?;
        let name = self.peek_name(start);
        self.p = start + 8 + name.len() + 1;
        if (size as i64) < (self.p - start) as i64 || start as i64 + size as i64 > self.d.len() as i64 {
            bail!("0x{:X} {}: bad size {}", start, name, size);
        }
        if let Some(x) = expect {
            if name != x {
                bail!("0x{:X}: expected {}, found '{}'", start, x, name);
            }
        }
        t.add("chunk versions", format!("{} v{}", name, ver));
        Ok((start + size as usize, ver, name))
    }

    fn close(&self, end: usize, what: &str) -> Result<()> {
        if self.p != end {
            bail!("{}: parsed to 0x{:X}, chunk ends at 0x{:X} ({} bytes)", what, self.p, end, signed(end as i64 - self.p as i64));
        }
        Ok(())
    }
}

// ---- command --------------------------------------------------------------------------------

pub fn main(a: &[String]) -> u8 {
    if a.len() < 2 {
        println!("fm1rs census carbin|xpr <cabs folder> [-v]");
        return 1;
    }
    run(a).unwrap_or_else(|e| {
        eprintln!("ERROR: {}", e);
        2
    })
}

fn run(a: &[String]) -> Result<u8> {
    let verbose = a.len() > 2 && a[2] == "-v";
    let xpr = a[0] == "xpr";
    let ext = if xpr { ".xpr" } else { ".carbin" };
    let mut t = Tally::default();
    let (mut files, mut bad) = (0, 0);
    let mut bad_by_error: Vec<(String, Vec<String>)> = Vec::new();
    for arc in crate::archives(Path::new(&a[1]))? {
        let cab = Cab::load(&arc)?;
        let mut entries: Vec<_> = cab.entries.iter().filter(|e| e.path.to_ascii_lowercase().ends_with(ext)).collect();
        entries.sort_by_key(|e| e.path_offset);
        for e in entries {
            files += 1;
            let at = format!("{}:{}", arc.file_name().unwrap().to_string_lossy(), cab.full_path(e));
            let d = cab.payload(e)?;
            let r = if xpr { check_xpr(&d, &mut t, &at, verbose) } else { check_carbin(&d, &mut t, &at, verbose) };
            if let Err(x) = r {
                bad += 1;
                let key = numbers_to_hash(&x.0);
                let line = format!("{}  ({})", at, x.0);
                match bad_by_error.iter_mut().find(|(k, _)| *k == key) {
                    Some((_, l)) => l.push(line),
                    None => bad_by_error.push((key, vec![line])),
                }
            }
        }
    }
    println!("{} {} files, {} failed", files, ext, bad);
    bad_by_error.sort_by(|a, b| b.1.len().cmp(&a.1.len()));
    for (k, l) in &bad_by_error {
        println!("  {} x {}", l.len(), k);
        for w in l.iter().take(3) {
            println!("      {}", w);
        }
    }
    println!();
    t.print(if verbose { 60 } else { 14 });
    Ok(if bad == 0 { 0 } else { 3 })
}

// ---- carbin ---------------------------------------------------------------------------------

fn check_carbin(d: &[u8], t: &mut Tally, at: &str, verbose: bool) -> Result<()> {
    let mut r = Reader { d, p: 0 };
    let root = r.peek_name(0);
    t.add("root chunk", &root);
    if root != "Car" {
        return generic_tree(&mut r, t, 0, d.len(), 0);
    }
    let (end, _, _) = r.open(Some("Car"), t)?;
    if end != d.len() {
        bail!("Car size != file size");
    }
    let (e2, ver, _) = r.open(Some("Attribs"), t)?;
    let (one, two) = (r.i32()?, r.i32()?);
    t.add(&format!("Attribs v{} u32 u32 / floats", ver), format!("{} {} / {}", one, two, (e2 as i64 - r.p as i64) / 4));
    r.p = e2;
    let car_ver = i32le(d, 4)?;
    let has_driver = r.peek_name(r.p) == "Driver";
    t.add("Car version / Driver chunk", format!("v{}{}", car_ver, if has_driver { " Driver" } else { " none" }));
    if has_driver {
        let (e2, _, _) = r.open(Some("Driver"), t)?;
        t.add("Driver floats", (e2 as i64 - r.p as i64) / 4);
        r.p = e2;
    }
    let parts = r.i32()?;
    t.add("part count (bucket 10)", parts / 10 * 10);
    for _ in 0..parts.max(0) {
        let (pend, ver, _) = r.open(Some("Part"), t)?;
        t.add("part head byte0", u8at(d, r.p)?);
        r.p += 4;
        let mut pname = String::from("(no name)");
        t.add("Car/Part version", format!("Car v{} Part v{}", car_ver, ver));
        if ver >= 2 {
            let nlen = r.i32()?;
            if nlen <= 0 || nlen > 64 {
                bail!("part name length {}", nlen);
            }
            let n = nlen as usize;
            pname = ascii(d.get(r.p..r.p + n).ok_or_else(|| CabError("part name past the end".into()))?);
            r.p += n;
        }
        let (ve, _, _) = r.open(Some("Verts"), t)?;
        let vc = r.i32()?;
        if vc < 0 || r.p as i64 + vc as i64 * 20 != ve as i64 {
            bail!("Verts: {} vertices, {} bytes (not 20 each)", vc, ve as i64 - r.p as i64);
        }
        r.p = ve;
        let (de, _, _) = r.open(Some("Damage"), t)?;
        let dc = r.i32()?;
        if dc != 0 && dc != vc {
            bail!("Damage count {} != vertex count {}", dc, vc);
        }
        if r.p as i64 + dc as i64 * 12 != de as i64 {
            bail!("Damage records not 12 bytes");
        }
        t.add("damage", if dc == 0 { "none" } else { "per vertex" });
        r.p = de;
        let (pe, _, _) = r.open(Some("Pivots"), t)?;
        let pv = r.i32()?;
        t.add("pivots flag / floats", format!("{} / {}", pv, (pe as i64 - r.p as i64) / 4));
        r.p = pe;
        let (ae, _, _) = r.open(Some("Attributes"), t)?;
        t.add("Attributes floats", (ae as i64 - r.p as i64) / 4);
        r.p = ae;
        let subs = r.i32()?;
        for _ in 0..subs.max(0) {
            let (se, ver, _) = r.open(Some("Subpart"), t)?;
            let (lod, mat, prim, ic) = (r.i32()?, r.i32()?, r.i32()?, r.i32()?);
            t.add("Subpart version / 16-byte block", format!("v{}{}", ver, if ver >= 2 { " yes" } else { " no" }));
            if ver >= 2 {
                r.p += 16;
            }
            if r.p as i64 + ic as i64 * 2 != se as i64 {
                bail!("Subpart: {} indices, {} bytes left", ic, se as i64 - r.p as i64);
            }
            let (mut max, mut restart) = (-1i32, false);
            for k in 0..ic.max(0) as usize {
                let ix = u16le(d, r.p + k * 2)? as i32;
                if ix == 0xFFFF {
                    restart = true;
                } else if ix > max {
                    max = ix;
                }
            }
            if max >= vc {
                bail!("{}: index {} >= vertex count {}", pname, max, vc);
            }
            t.add("subpart prim", prim);
            t.add("subpart lod", lod);
            t.add("subpart material", mat);
            if restart {
                t.add("subpart with 0xFFFF", "yes");
            }
            r.p = se;
        }
        r.close(pend, &format!("Part {}", pname))?;
        // Regex "_LOD\d$": the LOD suffix, split from the base name
        let b = pname.as_bytes();
        let has_suffix = b.len() >= 5 && pname.ends_with(|c: char| c.is_ascii_digit()) && &b[b.len() - 5..b.len() - 1] == b"_LOD";
        let base = if has_suffix { &pname[..pname.len() - 5] } else { &pname[..] };
        t.add("part names", base);
        t.add("part _LODn suffix", if has_suffix { &pname[pname.len() - 5..] } else { "(none)" });
    }
    while r.p < end {
        let (ce, _, name) = r.open(None, t)?;
        t.add("tail chunks", name);
        r.p = ce;
    }
    r.close(end, "Car")?;
    if verbose {
        println!("OK {} parts {}", at, parts);
    }
    Ok(())
}

/// Non-car carbins: open the root chunk, record its name and version, check it fills the file.
fn generic_tree(r: &mut Reader, t: &mut Tally, start: usize, end: usize, depth: usize) -> Result<()> {
    r.p = start;
    let (ce, ver, name) = r.open(None, t)?;
    t.add("non-Car chunk", format!("{}{} v{}", ".".repeat(depth), name, ver));
    r.p = ce;
    if ce != end && depth == 0 {
        bail!("root size {} != file size {}", ce, end);
    }
    Ok(())
}

// ---- xpr ------------------------------------------------------------------------------------

fn format_name(f: u32) -> Option<&'static str> {
    Some(match f {
        0x00 => "L8",
        0x01 => "AL8",
        0x02 => "A1R5G5B5",
        0x03 => "X1R5G5B5",
        0x04 => "A4R4G4B4",
        0x05 => "R5G6B5",
        0x06 => "A8R8G8B8",
        0x07 => "X8R8G8B8",
        0x0B => "P8",
        0x0C => "DXT1",
        0x0E => "DXT3",
        0x0F => "DXT5",
        0x10 => "LIN_A1R5G5B5",
        0x11 => "LIN_R5G6B5",
        0x12 => "LIN_A8R8G8B8",
        0x13 => "LIN_L8",
        0x19 => "A8",
        0x1A => "A8L8",
        0x1E => "LIN_X8R8G8B8",
        0x1D => "LIN_A4R4G4B4",
        0x3A => "A8B8G8R8",
        0x3F => "LIN_A8B8G8R8",
        0x40 => "LIN_A8",
        0x20 => "LIN_A8L8",
        _ => return None,
    })
}

/// Bits per pixel, None for an unknown format.
fn bpp(f: u32) -> Option<i64> {
    Some(match f {
        0x0C => 4,
        0x0E | 0x0F => 8,
        0x00 | 0x01 | 0x0B | 0x13 | 0x19 | 0x40 => 8,
        0x02 | 0x03 | 0x04 | 0x05 | 0x10 | 0x11 | 0x1A | 0x1D | 0x20 => 16,
        0x06 | 0x07 | 0x12 | 0x1E | 0x3A | 0x3F => 32,
        _ => return None,
    })
}

fn level_bytes(f: u32, w: i64, h: i64, bpp: i64) -> i64 {
    if matches!(f, 0x0C | 0x0E | 0x0F) {
        ((w + 3) / 4).max(1) * ((h + 3) / 4).max(1) * if f == 0x0C { 8 } else { 16 }
    } else {
        w * h * bpp / 8
    }
}

struct Res {
    data: u32,
    bytes: Option<i64>, // None: size not checked
    label: String,
}

fn check_xpr(d: &[u8], t: &mut Tally, at: &str, verbose: bool) -> Result<()> {
    if d.len() < 12 || &d[0..4] != b"XPR0" {
        bail!("magic {}", ascii(&d[..d.len().min(4)]));
    }
    let (total, header) = (u32le(d, 4)?, u32le(d, 8)?);
    if total as usize != d.len() {
        bail!("total size {} != file {}", total, d.len());
    }
    if header > total || header < 12 {
        bail!("header size {}", header);
    }
    t.add("header size % 2048", header % 2048);
    let (mut p, mut n) = (12usize, 0);
    let mut res: Vec<Res> = Vec::new();
    loop {
        if p + 4 > header as usize {
            bail!("no 0xFFFFFFFF terminator before header end");
        }
        let common = u32le(d, p)?;
        if common == 0xFFFF_FFFF {
            break;
        }
        let ty = (common >> 16) & 7;
        t.add(
            "resource type",
            match ty {
                4 => "texture".to_string(),
                0 => "vertexbuffer".into(),
                1 => "indexbuffer".into(),
                3 => "palette".into(),
                _ => ty.to_string(),
            },
        );
        let data = u32le(d, p + 4)?;
        if ty != 4 {
            res.push(Res { data, bytes: None, label: format!("type{}", ty) });
            p += 12;
            n += 1;
            continue;
        }
        let (fmt, size) = (u32le(d, p + 12)?, u32le(d, p + 16)?);
        p += 20;
        n += 1;
        let cube = fmt & 4 != 0;
        let (dims, f, levels) = ((fmt >> 4) & 15, (fmt >> 8) & 0xFF, ((fmt >> 16) & 15) as i64);
        let (lw, lh, ld) = ((fmt >> 20) & 15, (fmt >> 24) & 15, (fmt >> 28) & 15);
        let (w, h): (i64, i64) = if size != 0 {
            t.add("explicit size word (linear)", format_name(f).map(String::from).unwrap_or(format!("{:02X}", f)));
            ((size & 0xFFF) as i64 + 1, ((size >> 12) & 0xFFF) as i64 + 1)
        } else {
            (1 << lw, 1 << lh)
        };
        let depth: i64 = if dims == 3 { 1 << ld } else { 1 };
        let fname = format_name(f).map(String::from).unwrap_or(format!("0x{:02X}", f));
        t.add("format", &fname);
        t.add(
            "dimensions/cube/depth",
            format!("{}{}{}", dims, if cube { " cube" } else { "" }, if depth > 1 { format!(" depth {}", depth) } else { String::new() }),
        );
        t.add("size", format!("{}x{}", w, h));
        t.add("levels", levels);
        let Some(bp) = bpp(f) else {
            res.push(Res { data, bytes: None, label: fname });
            continue;
        };
        if size != 0 {
            // Linear texture: size word = width-1 (bits 0-11), height-1 (12-23), pitch/64-1 (24-31)
            let pitch = ((size >> 24) as i64 + 1) * 64;
            let row = w * bp / 8;
            if pitch < row {
                bail!("pitch {} < row bytes {}", pitch, row);
            }
            t.add("linear pitch", if pitch == (row + 63) / 64 * 64 { "row bytes rounded up to 64" } else { "other" });
            if levels != 1 {
                t.add("linear with mips", levels);
            }
            res.push(Res { data, bytes: Some(pitch * h), label: format!("{} {}x{} pitch {}", fname, w, h, pitch) });
            continue;
        }
        let mut bytes: i64 = 0;
        for l in 0..levels.max(1) {
            bytes += level_bytes(f, (w >> l).max(1), (h >> l).max(1), bp) * (depth >> l).max(1);
        }
        if cube {
            bytes = (bytes + 127) / 128 * 128 * 6; // cube faces are 128-byte aligned (probable)
        }
        let dd = if depth > 1 { format!("x{}", depth) } else { String::new() };
        res.push(Res { data, bytes: Some(bytes), label: format!("{} {}x{}{} L{}", fname, w, h, dd, levels) });
    }
    t.add("resources per file", n);

    // Each resource's data must fit before the next one (or the end); measure the slack.
    let mut sorted: Vec<&Res> = res.iter().collect();
    sorted.sort_by_key(|r| r.data); // stable, like OrderBy
    let data_len = total as i64 - header as i64;
    for (i, r) in sorted.iter().enumerate() {
        let last = i + 1 == sorted.len();
        let next = if last { data_len } else { sorted[i + 1].data as i64 };
        let room = next - r.data as i64;
        let Some(need) = r.bytes else { continue };
        if room < need {
            bail!("{}: needs {} bytes, {} available", r.label, need, room);
        }
        let slack = room - need;
        let k = if slack == 0 {
            "0"
        } else if !last {
            if slack < 128 {
                "<next:<128"
            } else if slack < 4096 {
                "<next:<4K"
            } else {
                "<next:>=4K"
            }
        } else if slack < 2048 {
            "<end:<2K"
        } else {
            "<end:>=2K"
        };
        t.add("slack after texture data", k);
        if verbose && slack >= 2048 {
            println!("slack {} {} {}", slack, at, r.label);
        }
    }
    if verbose {
        println!("OK {}: {}", at, res.iter().map(|r| r.label.as_str()).collect::<Vec<_>>().join(" | "));
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn regex_like() {
        assert_eq!(numbers_to_hash("0x1A2 Part: bad size -12"), "# Part: bad size #");
        assert_eq!(numbers_to_hash("index 7 >= vertex count 6, (+3 bytes)"), "index # >= vertex count #, (# bytes)");
        assert_eq!(numbers_to_hash("0xg"), "#xg");
    }

    #[test]
    fn culture_order() {
        assert_eq!(culture_cmp("part _LODn suffix", "part count (bucket 10)"), Ordering::Less);
        assert_eq!(culture_cmp("Car version / Driver chunk", "Car/Part version"), Ordering::Less);
        assert_eq!(culture_cmp("Car/Part version", "chunk versions"), Ordering::Less);
        assert_eq!(culture_cmp("resource type", "resources per file"), Ordering::Less);
    }
}
