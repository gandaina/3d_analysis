# Juiced 2 viewer - notes (2026-12-18)

`j2dec` = decoder library, `j2view` = adapter (`J2Game.cs`, `J2Car.cs`, `J2Look.cs` materials, `J2Piece.cs` shared pieces). Data folder: the installed game.

- Pickers: paint (the car's colours or the 31 of the game), wide body kit, front/rear bumper, skirts, bonnet, roof, boot,
  spoiler, lights, mirrors, wheels (163 + stock), wheel colour (22 + as made), seats (15 + stock), steering wheel (12 + stock),
  lamps (off / lit).
- Axes: X negated, winding reversed, cm to m. Proof: the NISSAN badge and "350Z" read correctly from behind.
- **Tyres** are built as the game does, from its own data (FORMAT.md, "Wheels and tyres"): section from the spline TYRE_PROFILE, size
  per axle from `physics\X.txt`, rim scaled to its real diameter and width.
- **Adapted, not original:** the side wall has the height the size says (the game's is up to 2 cm lower on small rims); the hub is put
  at the tyre's radius, so every wheel stands on the ground; the tread and lettering, a normal map in the game, are drawn into a
  rubber texture. BLANK, the game's empty car, has no wheels in the archives.
- One LOD: the game has no others in these archives.
- Checks: `--ui-check` 0 FAIL; `--export-all`, whole and `parts`, 337 of 337 (91 cars, 246 shared pieces), OBJ + FBX + glb read back, 0 problems.

- 2026-12-19: the .ddt header is 0x2C bytes, not 0x44 (file size minus mips on all 1,623 textures): rims, exhausts and lit lamps
  (DXT3) came out corrupted and DXT1 sheets 12 pixels off.
- 2026-12-19: rims were shown at the one size they are modelled in (about 20 inches on every car), with a donor tyre stretched over them.
- 2026-12-19: panels modelled twice in one mesh, paint outside and lining inside on the same triangles (RX7, Trueno, Megane bonnets, soft
  tops...), showed the lining. The reversed copy is moved 1.5 mm towards its own side (`Sides.cs`), in the window and in the exports.
- 2026-12-19: separate pieces. Seats, steering wheel, needles, doors and mirrors are nodes of the game; each wheel is a group (rim +
  tyre); the rear bench is cut out of the cabin mesh (pieces in the seat material behind the front seat). Head rests in another
  material and the two-seaters' trims stay with the cabin.
- 2026-12-19: `cars\shared.jfs` in the car list, groups "Shared: wheels / seats / steering wheels / brakes" (`J2Piece.cs`, 246 entries): the
  catalogue and what the game ships without listing it, named after its material. Wheels take a tyre size. Left out: blurred rims,
  scraps under 100 triangles.

Open points: occlusion files are not read; vinyls and neon are not applied; pieces the game lists but does not ship are in the
`--shot` report; normal maps are shown in the Textures tab but not used in the 3D view.
