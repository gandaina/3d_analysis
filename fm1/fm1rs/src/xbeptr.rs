//! Finds arrays of pointers to strings in an original Xbox .xbe and prints them in pointer order.
//! Port of xbeptr.cs.
//!
//!   fm1rs xbeptr <default.xbe> <string> [string...]   arrays that contain a pointer to any of these strings
//!   fm1rs xbeptr <default.xbe> pairs <raw hex> <count> (string pointer, u32) entries, 8 bytes each

use crate::cab::{CabError, Result};
use crate::le::u32le;
use std::collections::HashSet;

struct Section {
    va: u32,
    vsize: u32,
    raw: u32,
    raw_size: u32,
}

struct Xbe {
    d: Vec<u8>,
    base: u32,
    sections: Vec<Section>,
}

impl Xbe {
    fn u32(&self, o: i64) -> Result<u32> {
        match usize::try_from(o) {
            Ok(o) => u32le(&self.d, o),
            Err(_) => Err(CabError(format!("negative offset {}", o))),
        }
    }

    /// Virtual address -> file offset; the u32 sums wrap like the C# uint arithmetic.
    fn va_to_raw(&self, va: u32) -> Result<Option<i64>> {
        for s in &self.sections {
            if va >= s.va && va < s.va.wrapping_add(s.vsize.min(s.raw_size)) {
                return Ok(Some(s.raw as i64 + (va - s.va) as i64));
            }
        }
        if va >= self.base && va < self.base.wrapping_add(self.u32(0x108)?) {
            return Ok(Some((va - self.base) as i64)); // headers
        }
        Ok(None)
    }

    fn raw_to_va(&self, raw: i64) -> u32 {
        self.sections
            .iter()
            .find(|s| raw >= s.raw as i64 && raw < s.raw.wrapping_add(s.raw_size) as i64)
            .map_or(0, |s| (s.va as i64 + (raw - s.raw as i64)) as u32)
    }

    /// The printable ASCII string (2..80 chars, NUL-terminated) at a virtual address, if any.
    fn str_at(&self, va: u32) -> Result<Option<String>> {
        let Some(r) = self.va_to_raw(va)? else { return Ok(None) };
        let (d, r) = (&self.d, r as usize);
        let n = d.get(r..).unwrap_or(&[]).iter().take(80).take_while(|&&b| (0x20..0x7F).contains(&b)).count();
        if n < 2 || r + n >= d.len() || d[r + n] != 0 {
            return Ok(None);
        }
        Ok(Some(String::from_utf8_lossy(&d[r..r + n]).into_owned()))
    }
}

pub fn main(a: &[String]) -> u8 {
    if a.is_empty() {
        println!("fm1rs xbeptr <default.xbe> <string>... | <default.xbe> pairs <raw hex> <count>");
        return 1;
    }
    run(a).unwrap_or_else(|e| {
        eprintln!("ERROR: {}", e);
        2
    })
}

fn run(a: &[String]) -> Result<u8> {
    let d = std::fs::read(&a[0]).map_err(|e| CabError(e.to_string()))?;
    if d.len() < 4 || &d[0..4] != b"XBEH" {
        println!("not an XBE");
        return Ok(1);
    }
    let mut x = Xbe { base: u32le(&d, 0x104)?, d, sections: Vec::new() };
    let (count, hdrs) = (x.u32(0x11C)?, x.u32(0x120)?);
    for i in 0..count {
        let o = hdrs.wrapping_sub(x.base).wrapping_add(i.wrapping_mul(56)) as i64;
        let s = Section { va: x.u32(o + 4)?, vsize: x.u32(o + 8)?, raw: x.u32(o + 12)?, raw_size: x.u32(o + 16)? };
        x.sections.push(s);
    }

    if a.len() == 4 && a[1] == "pairs" {
        let mut o = i64::from_str_radix(&a[2], 16).map_err(|e| CabError(format!("{}: {}", a[2], e)))?;
        let n: i32 = a[3].parse().map_err(|e| CabError(format!("{}: {}", a[3], e)))?;
        for i in 0..n {
            let p = x.u32(o)?;
            let s = x.str_at(p)?.unwrap_or_else(|| format!("(0x{:X})", p));
            println!("  raw 0x{:X} [{:>3}] value {:<6} {}", o, i, x.u32(o + 4)?, s);
            o += 8;
        }
        return Ok(0);
    }

    let wanted: HashSet<&str> = a[1..].iter().map(String::as_str).collect();
    let mut done: HashSet<i64> = HashSet::new();
    let len = x.d.len() as i64;
    let mut o = 0i64;
    while o + 4 <= len {
        let hit = x.str_at(x.u32(o)?)?.is_some_and(|s| wanted.contains(s.as_str()));
        if hit && !done.contains(&o) {
            // grow the run of string pointers both ways
            let (mut start, mut end) = (o, o);
            while start - 4 >= 0 && x.str_at(x.u32(start - 4)?)?.is_some() {
                start -= 4;
            }
            while end + 8 <= len && x.str_at(x.u32(end + 4)?)?.is_some() {
                end += 4;
            }
            done.extend((start..=end).step_by(4));
            println!("array at raw 0x{:X} (va 0x{:08X}), {} entries:", start, x.raw_to_va(start), (end - start) / 4 + 1);
            for k in (start..=end).step_by(4) {
                println!("  [{:>3}] {}", (k - start) / 4, x.str_at(x.u32(k)?)?.unwrap_or_default());
            }
        }
        o += 4;
    }
    Ok(0)
}
