# Every program, one by one

([Versione italiana](GIOCHI.md)) What each viewer opens, its options and its limits. How the window and the exports work is in the
[user guide](GUIDE.md) and is the same for all.

[Juiced 2](#juiced-2-j2view) - [Test Drive Unlimited 1 and 2](#test-drive-unlimited-1-and-2-tdu2view) - [PGR 3 and 4](#project-gotham-racing-3-and-4-pgrview) -
[Gran Turismo 5 and 6](#gran-turismo-5-and-6-gtview) - [Blur](#blur-blurview) - [Ferrari Racing Legends](#test-drive-ferrari-racing-legends-ferrariview) -
[Ferrari: The Race Experience](#ferrari-the-race-experience-ferrarips3view) - [Forza Motorsport](#forza-motorsport-fm1view) - [Enthusia](#enthusia-enthview)

## Juiced 2 (`j2view`)

![Juiced 2](img/j2view.jpg)

- **Folder**: the installed PC game (`Juiced2_HIN.exe`, `scripts.jfs`, `cars\`).
- **List**: 91 cars by country, and the groups `Shared: wheels`, `seats`, `steering wheels`, `brakes`: 246 pieces to open on their own.
  "Not in the catalogue" = in the game's files but not in its shop.
- **Options**: *Paint*, *Wide body kit*, bumpers, skirts, bonnet, roof, boot, spoiler, lights, mirrors, exhaust (those the car has), *Wheels* (163),
  *Wheel colour*, *Seats* (15), *Steering wheel* (12), *Lamps* (off / lit). A rim on its own has *Tyre*, with six sizes.
- **Parts**: doors, seats, steering wheel, needles, mirrors, glass; each wheel is a group (rim + tyre), the rear bench is separate.
  `tuning_xray` is the workshop's x-ray view (engine, suspension), off at the start.
- **Tyres** have the size of each axle written in the game (195/55R16 on the MINI), with tread and lettering.
- **Limits**: one level of detail; vinyls and neon are not applied; `BLANK` is an empty car of the game, without wheels.
- **Technical notes**: [formats](../juiced2/FORMAT.md), [viewer](../juiced2/NOTES_PORT.md).

```
j2view --shot "D:\Juiced 2 - Hot Import Nights" MINI mini.png --pick "Seats=5" --pick "Steering wheel=3"
```

## Test Drive Unlimited 1 and 2 (`tdu2view`)

![Test Drive Unlimited 2](img/tdu2view.jpg)

- **Folder**: TDU 2, the one with `bigfile0..2.map` and `.big`; TDU 1, the extracted folder with `EuroZ\Bnk`, or the `<id>.data` folder
  (`Data0000`...) of the Games on Demand package, with no need to extract it. The first opening of TDU 2 builds an index: about a minute.
- **List**: 111 cars (TDU 2), 99 cars and bikes (TDU 1), as `make / model`.
- **Options**: *Rim*, *Paint* (TDU 2: the car's own colours, 38 on the RS6), *Interior* on / off.
- **Detail levels**: high, medium, low (TDU 1 may lack one). Wheels and cabin are in the high one only.
- **Parts**: the node tree of the game. Helper boxes and light reflections on the ground are off at the start.
- **Game textures** tab: every texture of the game (25,984 and 21,904).
- **Limits**: TDU 1 has no paint list (it is in the game's database, not read); on its Audi A3 the panel `PAINT_P` covers the wheels: untick it;
  a few part names show a `?`.
- **Technical notes**: [TDU 1](../tdu2/FORMAT_TDU1.md), [TDU 2](../tdu2/FORMATO_TDU2.md), [viewer](../tdu2/NOTES_PORT.md).

```
tdu2view --shot "D:\TDU2" rs6_avant rs6.png --pick Rim=2 --pick Paint=33
```

## Project Gotham Racing 3 and 4 (`pgrview`)

![Project Gotham Racing](img/pgrview.jpg)

- **Folder**: an extracted game (its `Game\Cars`), a folder of `.pak_hrd` files, or a folder that holds both games: each becomes a group.
  **File > Open file** takes a single `.pak_hrd`.
- **List**: 203 cars (80 from PGR 3, 123 from PGR 4).
- **Options**: *LOD 1* = the low model cleaned (default) or as stored in the game.
- **Detail levels**: high and low.
- **Parts**: named (`body`, `tyre_FL`, `steering_wheel`, `interior`, needles...). Materials too (`body_paint_white_1`): to rename them, edit the
  car's text file in `tools\names` next to the program. `lamp_overlays` are the lit lamps, off at the start.
- **Limits**: Ford GT, Joss Supercar and Ultima GTR are in both games and share one table, so some material names can be wrong.
- **Technical notes**: [format](../pgr/docs/FORMATO_PGR4.md), [viewer](../pgr/NOTES_PORT.md).

```
pgrview --shot "D:\PGR4" Ferrari_288GTO gto.png --lod 1
```

## Gran Turismo 5 and 6 (`gtview`)

![Gran Turismo](img/gtview.jpg)

- **Folder**: the extracted volume `GT5_VOL` or `GT6_VOL` (it holds `car`), or the folder that contains both.
  **File > Open file** takes a single model or texture file.
- **List**: groups `GT5 cars`, `GT6 cars`, `GT5 wheels`, `GT6 wheels`, `GT6 wing parts`. The search also finds the model code (`00010105`).
- **Options**: *Paint colour* (GT6), and one list for each thing the car can change: bonnet, bumpers, wing, muffler, brakes, day / night lamps...
- **Detail levels**: here the LOD list also picks the file: `hq body`, `race body`, `cockpit`, `wheel`, each with its levels. The car's
  **wheels are not on the body**: they are separate models, at the end of the list.
- **Export**: the whole car writes every file and level. For what is on screen only, tick **File > Export the current LOD only**.
- **Parts**: shadows, helpers and shapes the game does not draw are off at the start.
- **Technical notes**: [models](../gt/docs/mdl3.md), [textures](../gt/docs/txs3.md), [database](../gt/docs/specdb.md), [viewer](../gt/NOTES_PORT.md).

```
gtview --shot "D:\GT6_VOL" "MX-5 (NA)" mx5.png --pick "Paint colour=2"
```

## Blur (`blurview`)

![Blur](img/blurview.jpg)

- **Folder**: the extracted Xbox 360 game that holds `cache\root.pak`. **File > Open file** takes a loose `.model`.
- **List**: 81 cars.
- **Options**: none besides the detail level.
- **Detail levels**: up to four. A level that cannot be read is left out and named in the `--shot` report.
- **Parts**: one for each mesh (`E_Tyre_FrontLeft`, `e_window_back`, `rim_frontleft`...).
- **Note**: models and textures are unpacked once into a cache next to the program, so the first opening of a car is slower.
- **Technical notes**: [textures](../blur/docs/TEXTURE_BINDINGS.md), [viewer](../blur/NOTES_PORT.md).

```
blurview --shot "D:\Blur_Extracted" audi_s3_stock s3.png
```

## Test Drive: Ferrari Racing Legends (`ferrariview`)

![Ferrari Racing Legends](img/ferrariview.jpg)

- **Folder**: `PakFiles\Vehicles` of the extracted Xbox 360 game (the `.bff` archives). **File > Open file** takes a single `.bff`.
- **List**: groups `Cars` (52) and `Cockpits` (52, the cabin seen from inside, as separate models).
- **Options**: none besides the detail level.
- **Detail levels**: A (most detail), B, C.
- **Parts**: bodywork, chassis, suspension, steering wheel, and tyre and wheel for each corner (`LF`, `RF`, `LR`, `RR`).
- **Limits**: some cars have the steering wheel on the left where the real one had it on the right: that is the game's model.
- **Technical notes**: [viewer](../ferrari_x360/NOTES_PORT.md).

```
ferrariview --shot "D:\Ferrari\PakFiles\Vehicles" F40 f40.png
```

## Ferrari: The Race Experience (`ferrarips3view`)

![Ferrari: The Race Experience](img/ferrarips3view.jpg)

- **Folder**: `PS3_GAME\USRDIR\FER\PS3\BURN` (`CDFILES.DAT`, `ARCHIVE0.AR`); the extracted game folder above it works too.
- **List**: 34 cars.
- **Options**: none.
- **Detail levels**: only the highest, about 170,000 triangles.
- **Parts**: body, interior, glass; alloy, caliper and disc for each wheel.
- **Limits**: lower levels and upgrade rims are not read yet.
- **Technical notes**: [viewer](../ferrari_ps3/NOTES_PORT.md).

```
ferrarips3view --shot "D:\Ferrari_PS3\PS3_GAME\USRDIR\FER\PS3\BURN" FERRARIF40 f40.png
```

## Forza Motorsport (`fm1view`)

![Forza Motorsport](img/fm1view.jpg)

- **Folder**: `media\cabs` of the extracted Xbox game (`car_*.cab`, `Mega.ca2`, `MegaXPR.ca2`). **File > Open file** takes a `.cab` or a `.carbin`.
- **List**: groups `Cars` (234) and `Wheels` (269).
- **Options**: *Paint* = the colours of the car's liveries.
- **Detail levels**: LOD1 (most detail) to LOD5 (about 100 triangles).
- **Parts**: bumpers, skirts, wings, bonnet, mirrors, glass, steering wheel, driver...
- **Limits**: the **cars have no wheels** (the game keeps the link in a database not decoded yet): open them in the `Wheels` group, with flat
  colours. Every body kit variant shows at once: untick those you do not want.
- **Technical notes**: [archives](../fm1/forza_fm1_cab_reverse_engineering.md), [textures](../fm1/fm1_xpr_format.md), [viewer](../fm1/NOTES_PORT.md).

```
fm1view --shot "D:\FM1\media\cabs" bmwm3gtr42 m3.png
```

## Enthusia (`enthview`)

![Enthusia](img/enthview.jpg)

- **Folder**: the extracted PS2 volume that holds `cars_A` and `cars_B`. **File > Open file** takes a car's `000.pc`.
- **List**: groups `Set A (race models, 4 LODs)` and `Set B (showroom models)`, 211 cars each.
- **Options**: *Paint* = the car's own colours, by name.
- **Detail levels**: four for the race models, two for the showroom ones.
- **Parts**: body, and wheel and caliper for each corner.
- **Technical notes**: [formats](../enthusia/NOTES.md).

```
enthview --shot "D:\ENTHUSIA\vol" "EUNOS ROADSTER" mx5.png --pick Paint=2
```
