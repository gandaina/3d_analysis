//! Bounds-checked little-endian reads: a bad offset becomes an error, not a crash.

use crate::cab::{CabError, Result};

pub fn bytes<const N: usize>(d: &[u8], o: usize) -> Result<[u8; N]> {
    match o.checked_add(N).and_then(|e| d.get(o..e)) {
        Some(s) => Ok(s.try_into().unwrap()),
        None => Err(CabError(format!("read of {} bytes at 0x{:X} is past the end (0x{:X})", N, o, d.len()))),
    }
}
pub fn u8at(d: &[u8], o: usize) -> Result<u8> {
    Ok(bytes::<1>(d, o)?[0])
}
pub fn u16le(d: &[u8], o: usize) -> Result<u16> {
    Ok(u16::from_le_bytes(bytes(d, o)?))
}
pub fn i16le(d: &[u8], o: usize) -> Result<i16> {
    Ok(i16::from_le_bytes(bytes(d, o)?))
}
pub fn u32le(d: &[u8], o: usize) -> Result<u32> {
    Ok(u32::from_le_bytes(bytes(d, o)?))
}
pub fn i32le(d: &[u8], o: usize) -> Result<i32> {
    Ok(i32::from_le_bytes(bytes(d, o)?))
}
pub fn u64le(d: &[u8], o: usize) -> Result<u64> {
    Ok(u64::from_le_bytes(bytes(d, o)?))
}
pub fn f32le(d: &[u8], o: usize) -> Result<f32> {
    Ok(f32::from_le_bytes(bytes(d, o)?))
}

/// .NET `float.ToString("0.###…")` (InvariantCulture): the float is first rounded to 7 significant
/// digits (SinglePrecisionCustomFormat), then that decimal string to `decimals` places, half away from
/// zero. `keep_zeros`: "0.000" style (fixed decimals) instead of "0.###" (trailing zeros dropped).
/// A negative value keeps its sign even when it rounds to zero (.NET Core 3.0+ prints "-0").
pub fn net_float(f: f32, decimals: usize, keep_zeros: bool) -> String {
    let neg = f.is_sign_negative();
    // digits d1..d7 and exponent e: value = d1.d2…d7 × 10^e
    let (mut digits, mut e): (Vec<u8>, i32) = if f == 0.0 {
        (vec![0], 0)
    } else {
        let s = format!("{:.6e}", (f as f64).abs());
        let (m, x) = s.split_once('e').unwrap();
        (m.bytes().filter(|c| c.is_ascii_digit()).map(|c| c - b'0').collect(), x.parse().unwrap())
    };
    // digits kept = integer digits (e + 1) + decimals
    let keep = e + 1 + decimals as i32;
    if keep < 0 {
        digits = vec![0];
        e = 0;
    } else if (keep as usize) < digits.len() {
        let k = keep as usize;
        let up = digits[k] >= 5;
        digits.truncate(k);
        if up {
            let mut i = k;
            loop {
                if i == 0 {
                    digits.insert(0, 1);
                    e += 1;
                    break;
                }
                i -= 1;
                if digits[i] == 9 {
                    digits[i] = 0;
                } else {
                    digits[i] += 1;
                    break;
                }
            }
        }
        if digits.is_empty() {
            digits = vec![0];
            e = 0;
        }
    }
    // place the digits: index i has weight 10^(e - i)
    let digit = |pow: i32| -> u8 {
        let i = e - pow;
        if i >= 0 && (i as usize) < digits.len() {
            digits[i as usize]
        } else {
            0
        }
    };
    let mut s = String::new();
    if neg {
        s.push('-');
    }
    for pow in (0..=e.max(0)).rev() {
        s.push((b'0' + digit(pow)) as char);
    }
    let mut frac: String = (1..=decimals as i32).map(|k| (b'0' + digit(-k)) as char).collect();
    if !keep_zeros {
        while frac.ends_with('0') {
            frac.pop();
        }
    }
    if !frac.is_empty() {
        s.push('.');
        s.push_str(&frac);
    }
    s
}

#[cfg(test)]
mod tests {
    use super::net_float;

    #[test]
    fn like_dotnet() {
        assert_eq!(net_float(0.0, 6, false), "0");
        assert_eq!(net_float(-0.0, 6, false), "-0");
        assert_eq!(net_float(1.5, 6, false), "1.5");
        assert_eq!(net_float(0.1234567, 6, false), "0.123457");
        assert_eq!(net_float(123.456, 6, false), "123.456");
        assert_eq!(net_float(0.9999999, 6, false), "1");
        assert_eq!(net_float(0.25, 3, true), "0.250");
    }
}
