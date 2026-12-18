# Juiced 2 viewer - notes (2026-12-18)

`j2dec` = decoder library, `j2view` = adapter (`J2Game.cs`, `J2Car.cs`). Data folder: the installed game.

- Pickers: paint (the car's colours or the 31 of the game), wide body kit, front/rear bumper, skirts, bonnet, roof, boot,
  spoiler, lights, mirrors, wheels (163 + stock), wheel colour (22 + as made), lamps (off / lit).
- Axes: X negated, winding reversed, cm to m. Proof: the NISSAN badge and "350Z" read correctly from behind.
- **Adapted, not original:** the game builds the tyres at run time from the wheel and ground height. The viewer fits the
  tyre of one complete wheel of the game (mesh 0x2E3868AA) to each rim: bead on the rim, tread on the ground.
- One LOD: the game has no others in these archives.
- Checks: `--ui-check` 0 FAIL; `--export-all` 91 of 91 cars, OBJ + FBX + glb read back, 0 problems.

- 2026-12-19: the .ddt header is 0x2C bytes, not 0x44 (file size minus mips on all 1,623 textures): rims, exhausts and lit lamps
  (DXT3) came out corrupted and DXT1 sheets 12 pixels off.

Open points: occlusion files are not read; vinyls and neon are not applied; pieces the game lists but does not ship are in the
`--shot` report; normal maps are shown in the Textures tab but not used in the 3D view.
