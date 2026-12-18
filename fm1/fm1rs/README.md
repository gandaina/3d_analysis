# fm1rs

Rust port of the `fm1` CLI (`..\fm1\*.cs`): Forza Motorsport 1 (original Xbox) archives, textures and car models.
Same commands, same output: every command was diffed against `fm1.exe` on the full game data.

```
fm1rs cab     list <file> | extract <file> <outdir> | verify <folder> | hashhunt <file> [records]
fm1rs obj     <car_x.cab | car.carbin> <out dir>
fm1rs xpr     <file.xpr> <out.png> | <archive> <entry> <out.png> | info ... | check <cabs folder>
fm1rs census  carbin|xpr <cabs folder> [-v]
fm1rs xbeptr  <default.xbe> <string>... | <default.xbe> pairs <raw hex> <count>
```

## Build

```
cargo build --release        -> target\release\fm1rs.exe
cargo test --release         unit tests (does NOT rebuild fm1rs.exe)
cargo run --release --example pngdiff -- <dirA> <dirB>    compare PNG pixels of two folders
```

## Sources

| File | Port of | What |
|---|---|---|
| src/cab.rs | fm1cab.cs (Fm1Cab, Zlib, Ca2) | .cab / .ca2 reader |
| src/main.rs | Cli.cs, Fm1CabTool | command dispatch, cab list/extract/verify |
| src/hashhunt.rs | fm1cab.cs (HashHunt) | record hash brute force |
| src/xpr.rs | fm1xpr.cs | XPR0 texture -> PNG |
| src/model.rs | fm1model.cs | car.carbin / tire.carbin |
| src/obj.rs | fm1obj.cs | carbin -> OBJ per LOD, MTL, livery PNG, UV check |
| src/census.rs | fm1census.cs | grammar / layout check of every carbin and xpr |
| src/xbeptr.rs | xbeptr.cs | string pointer tables in default.xbe |
| src/le.rs | - | bounds-checked reads, .NET float formatting |

## Verification (2026-11-27/28, FM1_Extracted\media\cabs)

- `cab verify`: identical (243 archives, 48,372 entries); `cab extract`: identical SHA-256 manifests.
- `xpr check`: identical (1,823 xpr); one PNG per kind pixel-identical.
- `obj` on all 231 car cabs: 1,389 obj/mtl byte-identical, 231 livery PNG pixel-identical.
  `uvcheck_lod1.png` is drawn with own lines, close to but not pixel-identical with the GDI+ one.
- `census carbin|xpr [-v]`: identical.
- `xbeptr` (arrays and pairs) and `cab hashhunt`: identical; hash algorithms checked against published values.

## Matching .NET on purpose

- OBJ numbers: `float.ToString("0.######")` = 7 significant digits first, then 6 decimals; `-0` kept.
- OBJ line ends are mixed like the C#: `\r\n` from AppendLine (`g`, `usemtl`), `\n` elsewhere.
- census table order = .NET culture string order (space < punctuation < digits < letters, case-insensitive).
- The C# prints numbers with the current culture (decimal comma on an Italian Windows); fm1rs always prints `.`.

License: GPL-3.0-or-later, like the C# tools. No game data.
