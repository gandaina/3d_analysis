//! FM1 (original Xbox) car.carbin / tire.carbin model. Port of fm1model.cs.
//! Grammar: Fm1_Fm2\fm1_vs_fm2_carbin.md section 4 (503/503 game files parse to the last byte).

use crate::cab::{CabError, Result};
use crate::le::{bytes, f32le, i16le, i32le, u16le, u8at};

/// Turn10's material enum, read from default.xbe (name/value pairs at raw 0x50E650). The same names,
/// prefixed with Day/Night, are the sections of media\cars\GlobalMaterialSettings.xml (Mega.ca2).
const MATERIALS: [&str; 36] = [
    "None", "Body", "Window", "TailLights", "HeadLights", "ReverseLights", "BlackGlass", "Chrome", "Tire", "Black",
    "Tire2", "Rim", "InnerRim", "BlurredRim", "Interior", "Frame", "RedGlass", "RimChrome", "Matte", "CarbonFiber",
    "Plastic", "RubberTrim", "InnerRimChrome", "BlurredRimChrome", "NamePlate", "Badge", "Number", "Misc",
    "HeadlightGlass", "WhiteTailLights", "TailLightsOn", "Reflectors", "Grille1", "Grille2", "Misc2", "Plastic2",
];

pub fn material_name(m: i32) -> String {
    match usize::try_from(m).ok().and_then(|i| MATERIALS.get(i)) {
        Some(n) => n.to_string(),
        None => format!("Material{}", m),
    }
}

/// See-through materials (drawn after the opaque ones, alpha blended).
#[allow(dead_code)] // used by the viewer in C#; kept for the port
pub fn material_transparent(m: i32) -> bool {
    matches!(m, 2 | 6 | 16 | 28)
}

#[allow(dead_code)] // fields kept 1:1 with the C# model; obj uses only some of them
pub struct Subpart {
    pub version: i32,
    pub lod: i32,
    pub material: i32,
    pub prim: i32,
    pub block16: Option<[u8; 16]>, // None on Subpart v1
    pub strip: Vec<u32>,
}

#[allow(dead_code)]
pub struct Part {
    pub name: Option<String>, // Part v1 stores no name
    pub version: i32,
    pub head: [u8; 4], // 4 bytes after the chunk name
    pub count: usize,
    pub pos: Vec<f32>, // per vertex: 3 (FM1 axes, front +Z)
    pub nrm: Vec<f32>, // per vertex: 3
    pub uv: Vec<f32>,  // per vertex: 2
    pub light: Vec<u8>, // per vertex: 2 bytes (probable baked light)
    pub damage_pos: Option<Vec<f32>>,
    pub damage_nrm: Option<Vec<f32>>,
    pub pivot: Option<Vec<f32>>, // the 22 floats
    pub attributes: Vec<f32>,
    pub subparts: Vec<Subpart>,
}

#[allow(dead_code)]
pub struct Car {
    pub version: i32,
    pub attribs_head: [i32; 2],
    pub attribs: Vec<f32>,        // 12 floats = 4 wheel centres (m, FM1 axes)
    pub driver: Option<Vec<f32>>, // 15 floats, None on Car v1/v2
    pub parts: Vec<Part>,
    pub tail: Vec<(String, Vec<f32>)>, // Flare, Line
}

/// Read cursor over the carbin bytes.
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

    fn cstr_at(&self, o: usize) -> Result<String> {
        match self.d.get(o..).and_then(|s| s.iter().position(|&b| b == 0)) {
            Some(n) => Ok(String::from_utf8_lossy(&self.d[o..o + n]).into_owned()),
            None => Err(CabError(format!("0x{:X}: unterminated name", o))),
        }
    }

    /// Chunk header: size (from its start), version, NUL-terminated name. Returns (end, version, name).
    fn open(&mut self, expect: Option<&str>) -> Result<(usize, i32, String)> {
        let start = self.p;
        let size = self.i32()?;
        let ver = self.i32()?;
        let name = self.cstr_at(self.p)?;
        self.p += name.len() + 1;
        if let Some(x) = expect {
            if name != x {
                return Err(CabError(format!("0x{:X}: expected {}, found {}", start, x, name)));
            }
        }
        let end = (start as i64 + size as i64).max(0) as usize;
        Ok((end, ver, name))
    }

    fn peek(&self) -> Result<String> {
        self.cstr_at(self.p + 8)
    }

    /// The floats up to `end`, then jumps to `end`.
    fn floats(&mut self, end: usize) -> Result<Vec<f32>> {
        let n = end.saturating_sub(self.p) / 4;
        let f = (0..n).map(|i| f32le(self.d, self.p + i * 4)).collect::<Result<_>>()?;
        self.p = end;
        Ok(f)
    }

    fn part(&mut self) -> Result<Part> {
        let (pend, version, _) = self.open(Some("Part"))?;
        let head = bytes::<4>(self.d, self.p)?;
        self.p += 4;
        let mut name = None;
        if version >= 2 {
            let n = self.i32()? as usize;
            let b = self.d.get(self.p..self.p + n).ok_or_else(|| CabError("part name past the end".into()))?;
            name = Some(String::from_utf8_lossy(b).into_owned());
            self.p += n;
        }

        let (ve, _, _) = self.open(Some("Verts"))?;
        let vc = self.i32()? as usize;
        let (mut pos, mut nrm) = (Vec::with_capacity(vc * 3), Vec::with_capacity(vc * 3));
        let (mut uv, mut light) = (Vec::with_capacity(vc * 2), Vec::with_capacity(vc * 2));
        for v in 0..vc {
            let o = self.p + v * 20;
            for k in 0..3 {
                pos.push(i16le(self.d, o + k * 2)? as f32 / 6553.6);
            }
            for k in 0..3 {
                nrm.push(i16le(self.d, o + 6 + k * 2)? as f32 / 32767.0);
            }
            light.push(u8at(self.d, o + 12)?);
            light.push(u8at(self.d, o + 13)?);
            uv.push(i16le(self.d, o + 16)? as f32 / 32768.0); // signed (verified)
            uv.push(i16le(self.d, o + 18)? as f32 / 32768.0);
        }
        self.p = ve;

        let (de, _, _) = self.open(Some("Damage"))?;
        let dc = self.i32()?;
        let (mut damage_pos, mut damage_nrm) = (None, None);
        if dc > 0 {
            let dc = dc as usize;
            let (mut dp, mut dn) = (Vec::with_capacity(dc * 3), Vec::with_capacity(dc * 3));
            for v in 0..dc {
                for k in 0..3 {
                    dp.push(i16le(self.d, self.p + v * 12 + k * 2)? as f32 / 6553.6);
                }
                for k in 0..3 {
                    dn.push(i16le(self.d, self.p + v * 12 + 6 + k * 2)? as f32 / 32767.0);
                }
            }
            damage_pos = Some(dp);
            damage_nrm = Some(dn);
        }
        self.p = de;

        let (pe, _, _) = self.open(Some("Pivots"))?;
        let pivot = if self.i32()? != 0 {
            Some(self.floats(pe)?)
        } else {
            self.p = pe;
            None
        };
        let (ae, _, _) = self.open(Some("Attributes"))?;
        let attributes = self.floats(ae)?;

        let subs = self.i32()?;
        let mut subparts = Vec::new();
        for _ in 0..subs.max(0) {
            let (se, version, _) = self.open(Some("Subpart"))?;
            let (lod, material, prim) = (self.i32()?, self.i32()?, self.i32()?);
            let ic = self.i32()?.max(0) as usize;
            let mut block16 = None;
            if version >= 2 {
                block16 = Some(bytes::<16>(self.d, self.p)?);
                self.p += 16;
            }
            let strip = (0..ic).map(|k| u16le(self.d, self.p + k * 2).map(u32::from)).collect::<Result<_>>()?;
            subparts.push(Subpart { version, lod, material, prim, block16, strip });
            self.p = se;
        }
        if self.p != pend {
            return Err(CabError(format!("part {} not fully read", name.as_deref().unwrap_or(""))));
        }
        Ok(Part {
            name,
            version,
            head,
            count: vc,
            pos,
            nrm,
            uv,
            light,
            damage_pos,
            damage_nrm,
            pivot,
            attributes,
            subparts,
        })
    }
}

impl Car {
    pub fn parse(d: &[u8]) -> Result<Car> {
        let mut r = Reader { d, p: 0 };
        let (end, version, _) = r.open(Some("Car"))?;
        let (e, _, _) = r.open(Some("Attribs"))?;
        let attribs_head = [r.i32()?, r.i32()?];
        let attribs = r.floats(e)?;
        let driver = if r.peek()? == "Driver" {
            let (e, _, _) = r.open(Some("Driver"))?;
            Some(r.floats(e)?)
        } else {
            None
        };
        let n = r.i32()?;
        let parts = (0..n.max(0)).map(|_| r.part()).collect::<Result<Vec<_>>>()?;
        let mut tail = Vec::new();
        while r.p < end {
            let (e, _, name) = r.open(None)?;
            tail.push((name, r.floats(e)?));
        }
        Ok(Car { version, attribs_head, attribs, driver, parts, tail })
    }
}

/// Strip -> triangles. No restart markers; degenerate triangles join the strips.
/// flip = false: even triangles (a, b, c), odd (b, a, c). After negating z (OBJ / viewer) these are
/// counter-clockwise seen from the stored normals on 99.9% of the Supra's LOD1 triangles.
pub fn triangles(s: &[u32], flip: bool) -> impl Iterator<Item = [usize; 3]> + '_ {
    s.windows(3).enumerate().filter_map(move |(i, w)| {
        let (a, b, c) = (w[0], w[1], w[2]);
        if a == b || b == c || a == c || a == 0xFFFF || b == 0xFFFF || c == 0xFFFF {
            return None;
        }
        let odd = i & 1 != 0;
        let (a, b, c) = (a as usize, b as usize, c as usize);
        Some(if odd ^ flip { [b, a, c] } else { [a, b, c] })
    })
}
