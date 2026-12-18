//! Test helper: compares the pixels of PNG pairs (the encoders differ, the bytes do not matter).
//!   cargo run --release --example pngdiff -- <dirA> <dirB>
//! Every *.png in dirA is compared with the same name in dirB, as RGBA 8-bit.

use std::path::Path;

fn rgba(p: &Path) -> Result<(u32, u32, Vec<u8>), String> {
    let f = std::fs::File::open(p).map_err(|e| format!("{}: {}", p.display(), e))?;
    let mut dec = png::Decoder::new(std::io::BufReader::new(f));
    dec.set_transformations(png::Transformations::EXPAND | png::Transformations::STRIP_16);
    let mut r = dec.read_info().map_err(|e| e.to_string())?;
    let mut buf = vec![0; r.output_buffer_size()];
    let info = r.next_frame(&mut buf).map_err(|e| e.to_string())?;
    buf.truncate(info.buffer_size());
    let px = match info.color_type {
        png::ColorType::Rgba => buf,
        png::ColorType::Rgb => buf.chunks(3).flat_map(|c| [c[0], c[1], c[2], 255]).collect(),
        png::ColorType::GrayscaleAlpha => buf.chunks(2).flat_map(|c| [c[0], c[0], c[0], c[1]]).collect(),
        png::ColorType::Grayscale => buf.iter().flat_map(|&g| [g, g, g, 255]).collect(),
        t => return Err(format!("color type {:?}", t)),
    };
    Ok((info.width, info.height, px))
}

fn main() {
    let a: Vec<String> = std::env::args().skip(1).collect();
    let (da, db) = (Path::new(&a[0]), Path::new(&a[1]));
    let (mut same, mut diff) = (0, 0);
    let mut names: Vec<_> = std::fs::read_dir(da).unwrap().filter_map(|e| e.ok()).map(|e| e.file_name()).collect();
    names.sort();
    for n in names.iter().filter(|n| n.to_string_lossy().ends_with(".png")) {
        match (rgba(&da.join(n)), rgba(&db.join(n))) {
            (Ok(x), Ok(y)) if x == y => same += 1,
            (Ok(x), Ok(y)) => {
                diff += 1;
                let bad = x.2.chunks(4).zip(y.2.chunks(4)).filter(|(p, q)| p != q).count();
                println!("DIFF {:?}: {}x{} vs {}x{}, {} pixels differ", n, x.0, x.1, y.0, y.1, bad);
            }
            (x, y) => {
                diff += 1;
                println!("ERR {:?}: {:?} / {:?}", n, x.err(), y.err());
            }
        }
    }
    println!("{} identical, {} different", same, diff);
}
