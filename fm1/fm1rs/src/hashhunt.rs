//! Brute-force search for the CAB record hash (field 6): many string hashes x path spellings x
//! encodings. Port of HashHunt in fm1cab.cs.
//!
//!   fm1rs cab hashhunt <file> [records]     (default 8 records)

use crate::cab::{Cab, Result};
use std::path::Path;

const M: u32 = 0xFFFF_FFFF;

/// CRC-32 table, reflected (LSB first) or MSB first.
const fn crc_table(poly: u32, msb: bool) -> [u32; 256] {
    let mut t = [0u32; 256];
    let mut i = 0;
    while i < 256 {
        let mut c = if msb { (i as u32) << 24 } else { i as u32 };
        let mut k = 0;
        while k < 8 {
            c = if msb {
                if c & 0x8000_0000 != 0 { (c << 1) ^ poly } else { c << 1 }
            } else if c & 1 != 0 {
                (c >> 1) ^ poly
            } else {
                c >> 1
            };
            k += 1;
        }
        t[i] = c;
        i += 1;
    }
    t
}

// Built at compile time.
static T_R: [u32; 256] = crc_table(0xEDB8_8320, false);
static T_M: [u32; 256] = crc_table(0x04C1_1DB7, true);

fn adler32(s: &[u8]) -> u32 {
    let (mut a, mut b) = (1u32, 0u32);
    for &x in s {
        a = (a + x as u32) % 65521;
        b = (b + a) % 65521;
    }
    (b << 16) | a
}

/// Every (algorithm name, hash) of a byte string, in the C# order.
fn algos(s: &[u8]) -> Vec<(String, u32)> {
    let mut out = Vec::with_capacity(80);
    for mul in [31u32, 33, 37, 101, 131, 65599, 0x0100_0193] {
        for init in [0u32, 5381, 0x811C_9DC5] {
            let (mut h, mut hx, mut ha) = (init, init, init);
            for &b in s {
                let b = b as u32;
                h = h.wrapping_mul(mul).wrapping_add(b);
                hx = hx.wrapping_mul(mul) ^ b;
                ha = (ha ^ b).wrapping_mul(mul);
            }
            let k = format!("mul{}_i{:X}", mul, init);
            out.push((format!("{}_add", k), h));
            out.push((format!("{}_xor", k), hx));
            out.push((format!("{}_xorfirst", k), ha));
        }
    }
    let (mut sd, mut oa, mut elf, mut rot, mut rot7) = (0u32, 0u32, 0u32, 0u32, 0u32);
    for &b in s {
        let b = b as u32;
        sd = b.wrapping_add(sd << 6).wrapping_add(sd << 16).wrapping_sub(sd);
        oa = oa.wrapping_add(b);
        oa = oa.wrapping_add(oa << 10);
        oa ^= oa >> 6;
        elf = (elf << 4).wrapping_add(b);
        let g = elf & 0xF000_0000;
        if g != 0 {
            elf ^= g >> 24;
        }
        elf &= !g;
        rot = rot.rotate_left(5) ^ b;
        rot7 = rot7.rotate_left(7).wrapping_add(b);
    }
    oa = oa.wrapping_add(oa << 3);
    oa ^= oa >> 11;
    oa = oa.wrapping_add(oa << 15);
    out.push(("sdbm".into(), sd));
    out.push(("oaat".into(), oa));
    out.push(("elf".into(), elf));
    out.push(("rot5xor".into(), rot));
    out.push(("rot7add".into(), rot7));
    for init in [0u32, M] {
        let (mut r, mut m) = (init, init);
        for &b in s {
            r = T_R[((r ^ b as u32) & 0xFF) as usize] ^ (r >> 8);
            m = (m << 8) ^ T_M[(((m >> 24) ^ b as u32) & 0xFF) as usize];
        }
        let i = init & 1;
        out.push((format!("crcR_i{}", i), r));
        out.push((format!("crcR_i{}_x", i), r ^ M));
        out.push((format!("crcM_i{}", i), m));
        out.push((format!("crcM_i{}_x", i), m ^ M));
    }
    out.push(("adler".into(), adler32(s)));
    out
}

/// (label, string) for every prefix x (path | file name) x (as is | lower | upper) x ('\' | '/').
fn spellings(base_path: &str, p: &str) -> Vec<(String, String)> {
    let name = &p[p.rfind('\\').map_or(0, |i| i + 1)..];
    let mut prefixes: Vec<&str> = Vec::new();
    for pre in ["", base_path, "d:\\media\\", "media\\", "d:\\media\\cabs\\", "d:\\", "\\", "game:\\media\\"] {
        if !prefixes.contains(&pre) {
            prefixes.push(pre); // Distinct(), first occurrence kept
        }
    }
    let mut out = Vec::new();
    for pre in prefixes {
        for full in [format!("{}{}", pre, p), format!("{}{}", pre, name)] {
            for cs in [full.clone(), full.to_lowercase(), full.to_uppercase()] {
                out.push((format!("[{}]", pre), cs.clone()));
                out.push((format!("[{}]/", pre), cs.replace('\\', "/")));
            }
        }
    }
    out
}

/// The three encodings the C# tries, with their .NET WebName.
fn encode(s: &str, enc: usize) -> (Vec<u8>, &'static str) {
    match enc {
        0 => (s.chars().map(|c| if c.is_ascii() { c as u8 } else { b'?' }).collect(), "us-ascii"),
        1 => (s.encode_utf16().flat_map(u16::to_le_bytes).collect(), "utf-16"),
        _ => (s.encode_utf16().flat_map(u16::to_be_bytes).collect(), "utf-16BE"),
    }
}

pub fn run(file: &Path, records: usize) -> Result<u8> {
    let c = Cab::load(file)?;
    let mut hits: Vec<(String, u32)> = Vec::new(); // first-seen order, like the C# Dictionary
    for e in c.entries.iter().take(records) {
        for (label, sp) in spellings(&c.base_path, &e.path) {
            let case = if sp == sp.to_lowercase() {
                " lower"
            } else if sp == sp.to_uppercase() {
                " upper"
            } else {
                ""
            };
            for enc in 0..3 {
                for with_nul in [false, true] {
                    let text = if with_nul { format!("{}\0", sp) } else { sp.clone() };
                    let (s, web) = encode(&text, enc);
                    for (al, v) in algos(&s) {
                        let sw = v.swap_bytes();
                        if v != e.hash && sw != e.hash {
                            continue;
                        }
                        let k = format!(
                            "{} {}{}{}{}{}",
                            label,
                            web,
                            if with_nul { "+nul " } else { " " },
                            al,
                            if v == e.hash { "" } else { " bswap" },
                            case
                        );
                        match hits.iter_mut().find(|(x, _)| *x == k) {
                            Some((_, n)) => *n += 1,
                            None => hits.push((k, 1)),
                        }
                    }
                }
            }
        }
    }
    hits.sort_by(|a, b| b.1.cmp(&a.1)); // stable
    for (k, n) in &hits {
        println!("{}/{} {}", n, records, k);
    }
    if hits.is_empty() {
        println!("no hit on {} records", records);
    }
    Ok(0)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn get(s: &[u8], name: &str) -> u32 {
        algos(s).into_iter().find(|(k, _)| k == name).unwrap_or_else(|| panic!("no algo {}", name)).1
    }

    /// Published check values: the algorithms must be the textbook ones.
    #[test]
    fn known_values() {
        let s = b"123456789";
        assert_eq!(get(s, "crcR_i1_x"), 0xCBF4_3926); // CRC-32 (zip)
        assert_eq!(get(s, "crcM_i1"), 0x0376_E6E7); // CRC-32/MPEG-2
        assert_eq!(get(s, "crcM_i1_x"), 0xFC89_1918); // CRC-32/BZIP2
        assert_eq!(get(b"a", "mul16777619_i811C9DC5_xorfirst"), 0xE40C_292C); // FNV-1a
        assert_eq!(get(b"a", "mul33_i1505_add"), 5381 * 33 + 97); // djb2
        assert_eq!(adler32(b"Wikipedia"), 0x11E6_0398);
        assert_eq!(algos(s).len(), 7 * 3 * 3 + 5 + 8 + 1);
    }

    #[test]
    fn spellings_and_encodings() {
        let sp = spellings("", "cars\\x\\car.carbin");
        // "" and base path "" collapse: 7 prefixes x 2 x 3 x 2
        assert_eq!(sp.len(), 7 * 2 * 3 * 2);
        assert_eq!(sp[1], ("[]/".to_string(), "cars/x/car.carbin".to_string()));
        assert_eq!(encode("A\0", 1).0, vec![0x41, 0, 0, 0]);
        assert_eq!(encode("A", 2).0, vec![0, 0x41]);
    }
}
