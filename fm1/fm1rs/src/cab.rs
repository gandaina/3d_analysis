//! FM1 CAB / CA2 archives. Port of fm1cab.cs (Fm1Cab, Zlib, Ca2).
//! Format: forza_fm1_cab_reverse_engineering.md

use flate2::{Decompress, FlushDecompress, Status};
use std::collections::{HashMap, HashSet};
use std::fmt;

pub const MAGIC: u32 = 0xC0C0_AAAA;
pub const RECORD_TABLE: usize = 0x132;
pub const RECORD_SIZE: usize = 24;
pub const BASE_PATH_OFFSET: usize = 0x32;
pub const BASE_PATH_SIZE: usize = 0x100;

/// Errors that stop parsing (the C# InvalidDataException).
#[derive(Debug)]
pub struct CabError(pub String);

impl fmt::Display for CabError {
    fn fmt(&self, f: &mut fmt::Formatter) -> fmt::Result {
        f.write_str(&self.0)
    }
}
impl std::error::Error for CabError {}

macro_rules! bail {
    ($($t:tt)*) => { return Err(CabError(format!($($t)*))) };
}

pub type Result<T> = std::result::Result<T, CabError>;

#[derive(Debug, Clone)]
pub struct CabEntry {
    pub index: usize,
    pub data_offset: u32,
    pub compressed_size: u32,
    pub size: u32,
    pub path_offset: u32,
    pub field5: u32,
    pub hash: u32,
    pub path: String,
}

impl CabEntry {
    pub fn stored(&self) -> bool {
        self.compressed_size == self.size
    }
}

pub struct Cab {
    pub data: Vec<u8>,
    pub version: u32,
    pub count: u32,
    pub flags0c: u32,
    pub file_size: u32,
    pub unpacked_size: u32,
    pub path_table_size: u32,
    pub path_table_size2: u32,
    pub flag30: u16,
    pub base_path: String,
    pub path_table_start: usize,
    pub entries: Vec<CabEntry>,
    /// Rule violations found while parsing (not fatal).
    pub problems: Vec<String>,
    /// 0 for a plain .cab
    pub ca2_chunks: usize,
}

fn u32le(d: &[u8], o: usize) -> u32 {
    u32::from_le_bytes([d[o], d[o + 1], d[o + 2], d[o + 3]])
}

pub fn ascii(b: &[u8]) -> String {
    // Encoding.ASCII maps bytes > 0x7F to '?'
    b.iter().map(|&c| if c < 0x80 { c as char } else { '?' }).collect()
}

impl Cab {
    pub fn load(file: &std::path::Path) -> Result<Cab> {
        let mut d = std::fs::read(file).map_err(|e| CabError(e.to_string()))?;
        let mut chunks = 0;
        if d.len() > 2 && d[0] == 0x78 {
            let (all, n) = ca2_inflate(&d)?;
            d = all;
            chunks = n;
        }
        let mut cab = Cab::parse(d)?;
        cab.ca2_chunks = chunks;
        Ok(cab)
    }

    pub fn parse(d: Vec<u8>) -> Result<Cab> {
        if d.len() < RECORD_TABLE || u32le(&d, 0) != MAGIC {
            bail!("not an FM1 CAB (magic)");
        }
        let base_field = &d[BASE_PATH_OFFSET..BASE_PATH_OFFSET + BASE_PATH_SIZE];
        let base_len = base_field.iter().position(|&b| b == 0).unwrap_or(BASE_PATH_SIZE);
        let mut c = Cab {
            version: u32le(&d, 4),
            count: u32le(&d, 8),
            flags0c: u32le(&d, 0x0C),
            file_size: u32le(&d, 0x10),
            unpacked_size: u32le(&d, 0x14),
            path_table_size: u32le(&d, 0x18),
            path_table_size2: u32le(&d, 0x1C),
            flag30: u16::from_le_bytes([d[0x30], d[0x31]]),
            base_path: ascii(&base_field[..base_len]),
            path_table_start: 0,
            entries: Vec::new(),
            problems: Vec::new(),
            ca2_chunks: 0,
            data: Vec::new(),
        };
        let count = c.count as usize;
        if count == 0 || RECORD_TABLE as u64 + count as u64 * RECORD_SIZE as u64 > d.len() as u64 {
            bail!("record table out of file");
        }
        c.path_table_start = RECORD_TABLE + count * RECORD_SIZE;
        if c.path_table_start as u64 + c.path_table_size as u64 > d.len() as u64 {
            bail!("path table out of file");
        }

        // Header rules
        let p = &mut c.problems;
        if c.version != 15 {
            p.push(format!("version {}", c.version));
        }
        if c.file_size as usize != d.len() {
            p.push(format!("0x10 file size {} != {}", c.file_size, d.len()));
        }
        if c.path_table_size != c.path_table_size2 {
            p.push("0x18 != 0x1C".into());
        }
        if c.flag30 != 1 {
            p.push(format!("0x30 = {}", c.flag30));
        }
        if d[0x20..0x30].iter().any(|&b| b != 0) {
            p.push("0x20-0x2F not zero".into());
        }
        if d[BASE_PATH_OFFSET + base_len..RECORD_TABLE].iter().any(|&b| b != 0) {
            p.push("base path field not zero-padded".into());
        }

        // Path table: NUL-terminated ASCII, as many as records, filling exactly PathTableSize
        let mut paths: HashMap<u32, String> = HashMap::new();
        let mut table_order: Vec<u32> = Vec::with_capacity(count);
        let start = c.path_table_start;
        let end = start + c.path_table_size as usize;
        let mut pos = start;
        for i in 0..count {
            let e = match d[pos..end].iter().position(|&b| b == 0) {
                Some(k) => pos + k,
                None => bail!("path table ends early at entry {}", i),
            };
            let rel = (pos - start) as u32;
            paths.insert(rel, ascii(&d[pos..e]));
            table_order.push(rel);
            pos = e + 1;
        }
        if pos != end {
            c.problems.push(format!(
                "path table size: strings end at +{}, header says {}",
                pos - start,
                c.path_table_size
            ));
        }

        let mut unpacked = end as u64;
        let mut used: HashSet<u32> = HashSet::new();
        for i in 0..count {
            let r = RECORD_TABLE + i * RECORD_SIZE;
            let mut en = CabEntry {
                index: i,
                data_offset: u32le(&d, r),
                compressed_size: u32le(&d, r + 4),
                size: u32le(&d, r + 8),
                path_offset: u32le(&d, r + 12),
                field5: u32le(&d, r + 16),
                hash: u32le(&d, r + 20),
                path: String::new(),
            };
            let Some(path) = paths.get(&en.path_offset) else {
                bail!("record {} path offset 0x{:X} is not a path start", i, en.path_offset);
            };
            if !used.insert(en.path_offset) {
                c.problems.push(format!("path referenced twice: {}", path));
            }
            en.path = path.clone();
            if en.data_offset as u64 + en.compressed_size as u64 > d.len() as u64 {
                bail!("record {} payload out of file", i);
            }
            if en.field5 != 0 {
                c.problems.push(format!("record {} field5 = {}", i, en.field5));
            }
            if i > 0 && en.hash <= c.entries[i - 1].hash {
                c.problems.push(format!("records not sorted by strictly increasing hash at {}", i));
            }
            unpacked += en.size as u64;
            c.entries.push(en);
        }
        if c.unpacked_size as u64 != unpacked {
            c.problems.push(format!("0x14 unpacked size {} != {}", c.unpacked_size, unpacked));
        }

        // Payloads: stored back to back in path-table order, from the path table end to EOF
        // (empty files: size 0, stored, same offset as the next payload)
        let mut by_offset: Vec<&CabEntry> = c.entries.iter().collect();
        by_offset.sort_by_key(|x| (x.data_offset, x.path_offset));
        let mut at = end as i64;
        let (mut order, mut gaps) = (0, 0);
        for (i, b) in by_offset.iter().enumerate() {
            if b.data_offset as i64 != at {
                if gaps < 3 {
                    let diff = b.data_offset as i64 - at;
                    c.problems.push(format!(
                        "payload of record {} ({}) at 0x{:X}, previous ends at 0x{:X} ({}{} bytes)",
                        b.index, b.path, b.data_offset, at, if diff > 0 { "+" } else { "" }, diff
                    ));
                }
                gaps += 1;
            }
            if b.path_offset != table_order[i] {
                order += 1;
            }
            at = at.max(b.data_offset as i64 + b.compressed_size as i64);
        }
        if gaps > 3 {
            c.problems.push(format!("{} payload gaps/overlaps in all", gaps));
        }
        if order > 0 {
            c.problems.push(format!("{} payloads out of path-table order", order));
        }
        if at != d.len() as i64 {
            c.problems.push(format!("payloads end at 0x{:X}, file ends at 0x{:X}", at, d.len()));
        }
        c.data = d;
        Ok(c)
    }

    pub fn full_path(&self, e: &CabEntry) -> String {
        format!("{}{}", self.base_path, e.path)
    }

    pub fn payload(&self, e: &CabEntry) -> Result<Vec<u8>> {
        let off = e.data_offset as usize;
        if e.stored() {
            return Ok(self.data[off..off + e.size as usize].to_vec());
        }
        let (out, consumed) = zlib_inflate(&self.data[off..off + e.compressed_size as usize], Some(e.size as usize))
            .map_err(|m| CabError(format!("{} at 0x{:X}", m.0, off)))?;
        // CAB entry: the Adler-32 trailer must be the last 4 bytes
        if consumed != e.compressed_size as usize {
            bail!("Adler-32 trailer not found / not at stream end");
        }
        Ok(out)
    }
}

/// Inflates one zlib stream (2-byte header, deflate, big-endian Adler-32; miniz checks the Adler).
/// Returns the data and the exact number of input bytes the stream used.
pub fn zlib_inflate(d: &[u8], expected: Option<usize>) -> Result<(Vec<u8>, usize)> {
    if d.len() < 6 || (d[0] & 0x0F) != 8 || ((d[0] as u32) << 8 | d[1] as u32) % 31 != 0 || (d[1] & 0x20) != 0 {
        bail!("bad zlib header");
    }
    let mut z = Decompress::new(true);
    let mut out: Vec<u8> = Vec::with_capacity(expected.unwrap_or(1 << 16));
    loop {
        if out.len() == out.capacity() {
            out.reserve(out.capacity().max(1 << 16));
        }
        let before_in = z.total_in();
        let before_out = z.total_out();
        let status = z
            .decompress_vec(&d[z.total_in() as usize..], &mut out, FlushDecompress::None)
            .map_err(|e| CabError(format!("inflate: {}", e)))?;
        match status {
            Status::StreamEnd => break,
            _ if z.total_in() == before_in && z.total_out() == before_out && out.len() < out.capacity() => {
                bail!("zlib stream truncated")
            }
            _ => {}
        }
    }
    if let Some(n) = expected {
        if out.len() != n {
            bail!("inflated {} bytes, expected {}", out.len(), n);
        }
    }
    Ok((out, z.total_in() as usize))
}

pub const CA2_CHUNK_SIZE: usize = 0x40_0000;
pub const CA2_ALIGN: usize = 0x800;

/// .ca2 = a whole CAB split into 4 MiB pieces, each a zlib stream starting on a 2048-byte
/// boundary, zero padding between streams and at the end.
pub fn ca2_inflate(d: &[u8]) -> Result<(Vec<u8>, usize)> {
    let mut all = Vec::new();
    let mut pos = 0;
    let mut chunks = 0;
    while pos < d.len() && d[pos] != 0 {
        if pos % CA2_ALIGN != 0 {
            bail!("ca2 chunk not 2048-aligned at 0x{:X}", pos);
        }
        let (part, used) = zlib_inflate(&d[pos..], None).map_err(|m| CabError(format!("{} at 0x{:X}", m.0, pos)))?;
        // The stream end is known exactly: check the zero padding up to the next boundary.
        let e = pos + used;
        let b = e.div_ceil(CA2_ALIGN) * CA2_ALIGN;
        let pad_ok = d[e..b.min(d.len())].iter().all(|&x| x == 0);
        if !pad_ok || !(b >= d.len() || d[b] == 0x78 || d[b] == 0) {
            bail!("ca2 chunk end not found at 0x{:X}", pos);
        }
        pos = b.min(d.len());
        if part.len() != CA2_CHUNK_SIZE && pos < d.len() && d[pos] != 0 {
            bail!("ca2 chunk {} is {} bytes but is not the last", chunks, part.len());
        }
        all.extend_from_slice(&part);
        chunks += 1;
    }
    if let Some(i) = d[pos..].iter().position(|&x| x != 0) {
        bail!("ca2 non-zero data after last chunk at 0x{:X}", pos + i);
    }
    Ok((all, chunks))
}
