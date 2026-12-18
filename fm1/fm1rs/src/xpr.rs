//! FM1 (original Xbox) XPR0 texture -> PNG (top mip; volume slices side by side).
//! Port of fm1xpr.cs. Format notes: fm1_xpr_format.md

use crate::cab::{Cab, CabError, Result};
use crate::le::{u16le, u32le, u64le, u8at};
use std::collections::BTreeMap;
use std::path::Path;

macro_rules! bail {
    ($($t:tt)*) => { return Err(CabError(format!($($t)*))) };
}

pub struct XprTexture<'a> {
    pub format: u32,
    pub levels: u32,
    pub width: usize,
    pub height: usize,
    pub depth: usize,
    #[allow(dead_code)] // kept from the C# (1 = 2D, 3 = volume); depth already covers it
    pub dims: u32,
    pub pitch: usize,
    pub cube: bool,
    pub linear: bool,
    pub data_start: usize,
    d: &'a [u8],
}

impl<'a> XprTexture<'a> {
    pub fn parse(d: &'a [u8]) -> Result<Self> {
        if d.len() < 32 || &d[0..4] != b"XPR0" {
            bail!("not XPR0");
        }
        let (header, common) = (u32le(d, 8)?, u32le(d, 12)?);
        if (common >> 16) & 7 != 4 {
            bail!("first resource is not a texture");
        }
        let (fmt, size) = (u32le(d, 24)?, u32le(d, 28)?);
        let linear = size != 0;
        let dims = (fmt >> 4) & 15;
        let (width, height, pitch) = if linear {
            (
                (size & 0xFFF) as usize + 1,
                ((size >> 12) & 0xFFF) as usize + 1,
                ((size >> 24) as usize + 1) * 64,
            )
        } else {
            (1 << ((fmt >> 20) & 15), 1 << ((fmt >> 24) & 15), 0)
        };
        Ok(XprTexture {
            data_start: header.wrapping_add(u32le(d, 16)?) as usize,
            cube: fmt & 4 != 0,
            dims,
            format: (fmt >> 8) & 0xFF,
            levels: (fmt >> 16) & 15,
            linear,
            width,
            height,
            pitch,
            depth: if dims == 3 { 1 << ((fmt >> 28) & 15) } else { 1 },
            d,
        })
    }

    pub fn describe(&self) -> String {
        format!(
            "format 0x{:02X} {}x{}{} levels {}{}{}",
            self.format,
            self.width,
            self.height,
            if self.depth > 1 { format!("x{}", self.depth) } else { String::new() },
            self.levels,
            if self.linear { format!(" linear pitch {}", self.pitch) } else { " swizzled".into() },
            if self.cube { " cube" } else { "" }
        )
    }

    /// Kind key used by `check`.
    pub fn kind(&self) -> String {
        format!(
            "0x{:02X} {}{}{}",
            self.format,
            if self.linear { "linear" } else { "swizzled" },
            if self.depth > 1 { " volume" } else { "" },
            if self.cube { " cube" } else { "" }
        )
    }

    /// Top mip as ARGB pixels (0xAARRGGBB); volume slices placed side by side (width * depth).
    pub fn decode_top(&self) -> Result<(Vec<u32>, usize, usize)> {
        let (w, h, dep, f) = (self.width, self.height, self.depth, self.format);
        let out_w = w * dep;
        let mut px = vec![0u32; out_w * h];
        if matches!(f, 0x0C | 0x0E | 0x0F) {
            let (bw, bh) = (w.div_ceil(4).max(1), h.div_ceil(4).max(1));
            let bs = if f == 0x0C { 8 } else { 16 };
            let g = dep.min(4);
            let mut block = [0u32; 16];
            for z in 0..dep {
                for by in 0..bh {
                    for bx in 0..bw {
                        // 2D DXT: blocks row by row. Volume DXT: 4x4x4 groups, i.e. for each block position
                        // the (up to) 4 slices of the group follow each other; groups row by row, then by z.
                        let src = self.data_start + ((((z / 4) * bh + by) * bw + bx) * g + z % 4) * bs;
                        dxt_block(self.d, src, f, &mut block)?;
                        for py in 0..4 {
                            for pxi in 0..4 {
                                let (x, y) = (bx * 4 + pxi, by * 4 + py);
                                if x < w && y < h {
                                    px[y * out_w + z * w + x] = block[py * 4 + pxi];
                                }
                            }
                        }
                    }
                }
            }
            return Ok((px, out_w, h));
        }
        let bpp = match f {
            0x00 | 0x13 | 0x19 => 1,
            0x05 | 0x04 | 0x02 | 0x03 | 0x11 => 2,
            _ => 4,
        };
        for z in 0..dep {
            for y in 0..h {
                for x in 0..w {
                    let src = self.data_start
                        + if self.linear { y * self.pitch + x * bpp } else { swizzle(x, y, z, w, h, dep) * bpp };
                    px[y * out_w + z * w + x] = pixel(self.d, src, f)?;
                }
            }
        }
        Ok((px, out_w, h))
    }
}

/// Morton address on the NV2A: bits of x, y (and z) interleaved in that order while each axis still has bits.
pub fn swizzle(x: usize, y: usize, z: usize, w: usize, h: usize, d: usize) -> usize {
    let (mut addr, mut bit) = (0, 0);
    let mut i = 1;
    while i < w || i < h || i < d {
        for (v, n) in [(x, w), (y, h), (z, d)] {
            if i < n {
                if v & i != 0 {
                    addr |= 1 << bit;
                }
                bit += 1;
            }
        }
        i <<= 1;
    }
    addr
}

fn pixel(d: &[u8], o: usize, f: u32) -> Result<u32> {
    Ok(match f {
        0x06 | 0x12 => u32le(d, o)?, // A8R8G8B8 (BGRA in memory)
        0x07 | 0x1E => u32le(d, o)? | 0xFF00_0000,
        0x3A | 0x3F => {
            let v = u32le(d, o)?;
            (v & 0xFF00_FF00) | ((v >> 16) & 0xFF) | ((v & 0xFF) << 16)
        }
        0x00 | 0x13 => {
            let l = u8at(d, o)? as u32;
            0xFF00_0000 | l << 16 | l << 8 | l
        }
        0x19 => (u8at(d, o)? as u32) << 24 | 0xFF_FFFF,
        0x05 | 0x11 => rgb565(u16le(d, o)?) | 0xFF00_0000,
        _ => bail!("format 0x{:02X}", f),
    })
}

fn rgb565(c: u16) -> u32 {
    let c = c as u32;
    let (r, g, b) = ((c >> 11) & 31, (c >> 5) & 63, c & 31);
    (r << 3 | r >> 2) << 16 | (g << 2 | g >> 4) << 8 | (b << 3 | b >> 2)
}

fn mix(a: u32, b: u32, wa: u32, wb: u32, div: u32) -> u32 {
    let ch = |s: u32| (((a >> s) & 255) * wa + ((b >> s) & 255) * wb) / div;
    ch(16) << 16 | ch(8) << 8 | ch(0)
}

/// One 4x4 DXT1 (0x0C), DXT3 (0x0E) or DXT5 (0x0F) block.
fn dxt_block(d: &[u8], o: usize, f: u32, out: &mut [u32; 16]) -> Result<()> {
    let co = if f == 0x0C { o } else { o + 8 };
    let (c0, c1) = (u16le(d, co)?, u16le(d, co + 2)?);
    let bits = u32le(d, co + 4)?;
    let (p0, p1) = (rgb565(c0), rgb565(c1));
    let mut pal = [p0, p1, 0, 0];
    let mut pal_a = [255u32; 4];
    if c0 > c1 || f != 0x0C {
        pal[2] = mix(p0, p1, 2, 1, 3);
        pal[3] = mix(p0, p1, 1, 2, 3);
    } else {
        pal[2] = mix(p0, p1, 1, 1, 2);
        pal_a[3] = 0;
    }
    let mut alpha = [0u32; 16];
    if f == 0x0E {
        let ab = u64le(d, o)?;
        for (i, a) in alpha.iter_mut().enumerate() {
            *a = ((ab >> (4 * i)) & 15) as u32 * 17;
        }
    } else if f == 0x0F {
        let (a0, a1) = (u8at(d, o)? as u32, u8at(d, o + 1)? as u32);
        let mut ab: u64 = 0;
        for i in 0..6 {
            ab |= (u8at(d, o + 2 + i)? as u64) << (8 * i);
        }
        let mut ap = [a0, a1, 0, 0, 0, 0, 0, 0];
        if a0 > a1 {
            for i in 1..7 {
                ap[i + 1] = ((7 - i as u32) * a0 + i as u32 * a1) / 7;
            }
        } else {
            for i in 1..5 {
                ap[i + 1] = ((5 - i as u32) * a0 + i as u32 * a1) / 5;
            }
            ap[6] = 0;
            ap[7] = 255;
        }
        for (i, a) in alpha.iter_mut().enumerate() {
            *a = ap[((ab >> (3 * i)) & 7) as usize];
        }
    }
    for i in 0..16 {
        let idx = ((bits >> (2 * i)) & 3) as usize;
        let a = if f == 0x0C { pal_a[idx] } else { alpha[i] };
        out[i] = a << 24 | pal[idx];
    }
    Ok(())
}

/// Writes ARGB pixels as an RGBA PNG.
pub fn save_png(file: &Path, px: &[u32], w: usize, h: usize) -> Result<()> {
    let io = |e: std::io::Error| CabError(e.to_string());
    let f = std::fs::File::create(file).map_err(io)?;
    let mut enc = png::Encoder::new(std::io::BufWriter::new(f), w as u32, h as u32);
    enc.set_color(png::ColorType::Rgba);
    enc.set_depth(png::BitDepth::Eight);
    let rgba: Vec<u8> = px.iter().flat_map(|&v| [(v >> 16) as u8, (v >> 8) as u8, v as u8, (v >> 24) as u8]).collect();
    let pe = |e: png::EncodingError| CabError(e.to_string());
    enc.write_header().map_err(pe)?.write_image_data(&rgba).map_err(pe)
}

// ---- command line -------------------------------------------------------------------------

pub fn main(a: &[String]) -> u8 {
    let r = (|| -> Result<u8> {
        if a.len() == 2 && a[0] == "check" {
            return check_all(Path::new(&a[1]));
        }
        if a.len() >= 2 && a[0] == "info" {
            let d = load(&a[1..])?;
            println!("{}", XprTexture::parse(&d)?.describe());
            return Ok(0);
        }
        if a.len() == 2 || a.len() == 3 {
            let d = load(&a[..a.len() - 1])?;
            let t = XprTexture::parse(&d)?;
            let (px, w, h) = t.decode_top()?;
            let out = &a[a.len() - 1];
            save_png(Path::new(out), &px, w, h)?;
            println!("{} -> {} ({}x{})", t.describe(), out, w, h);
            return Ok(0);
        }
        println!("fm1rs xpr <file.xpr> <out.png> | xpr <archive> <entry> <out.png> | xpr info ... | xpr check <folder>");
        Ok(1)
    })();
    r.unwrap_or_else(|e| {
        eprintln!("ERROR: {}", e);
        2
    })
}

/// A loose .xpr file, or <archive> <entry path> (full path, case-insensitive).
fn load(args: &[String]) -> Result<Vec<u8>> {
    if args.len() == 1 {
        return std::fs::read(&args[0]).map_err(|e| CabError(e.to_string()));
    }
    let cab = Cab::load(Path::new(&args[0]))?;
    match cab.entries.iter().find(|x| cab.full_path(x).eq_ignore_ascii_case(&args[1])) {
        Some(e) => cab.payload(e),
        None => bail!("{} not in {}", args[1], args[0]),
    }
}

/// Decodes every .xpr of every archive in memory; lists the kinds and any failure,
/// plus one example path per kind.
fn check_all(folder: &Path) -> Result<u8> {
    let (mut n, mut bad) = (0, 0);
    let mut kinds: BTreeMap<String, (u32, String)> = BTreeMap::new(); // kind -> (count, first example)
    for arc in crate::archives(folder)? {
        let cab = Cab::load(&arc)?;
        let arc_name = arc.file_name().unwrap().to_string_lossy().into_owned();
        for e in cab.entries.iter().filter(|x| x.path.to_ascii_lowercase().ends_with(".xpr")) {
            n += 1;
            let at = format!("{} {}", arc_name, cab.full_path(e));
            let r = cab.payload(e).and_then(|d| {
                let t = XprTexture::parse(&d)?;
                t.decode_top()?;
                Ok(t.kind())
            });
            match r {
                Ok(k) => kinds.entry(k).or_insert((0, at)).0 += 1,
                Err(x) => {
                    bad += 1;
                    println!("FAIL {}: {}", at, x);
                }
            }
        }
    }
    println!("{} xpr decoded, {} failed", n, bad);
    for (k, (c, ex)) in &kinds {
        println!("  {:<26} x{:<5} e.g. {}", k, c, ex);
    }
    Ok(if bad == 0 { 0 } else { 3 })
}
