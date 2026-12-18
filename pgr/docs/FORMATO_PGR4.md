# PGR4: formato dei file auto (verificato)

Aggiornato il 20/10/2026. Gioco: `F:\Xenia\Games\PGR4_Extracted` (sola lettura).
Strumento: `tools\pgr4` (C#, .NET 9). Build: `dotnet build -c Release -o bin` dentro `tools\pgr4`.

Questo documento sostituisce le ipotesi di `Ferrari_288GTO_Analisi_Completa.md`. Quel file resta com'era.

## Stato

| Cosa | Stato | Verifica |
|---|---|---|
| Container `.pak_hrd` (stream zlib) | risolto | 123/123 file, tutti gli stream classificati |
| Texture auto | risolto | 5050 texture, 0 anomalie, controllo visivo |
| `cartextures.pak` (strumenti HUD) | risolto in parte | 1 texture renderizzata (Alfa SZ), directory PAK non letta |
| Geometria (VB, IB, draw call, LOD) | risolto | 123/123 auto, 0 draw irrisolti, 0 triangoli fuori range; render di 288 GTO, R8, Stingray, K1200R |
| Scala in metri | ipotesi forte | solo 288 GTO (bbox + passo 2,459 m contro 2,45 m reali) |
| Normali | risolto | DEC3N, allineamento con le facce 0,95-1,00 su ogni VB della 288 GTO |
| UV | risolto (uv0) | cerchione e cruscotto sovrapposti alla texture (`uvplot`) |
| Export OBJ (pezzi, normali, UV) | fatto | 288 GTO, R8; aperto in ZModeler dall'utente (versione senza normali/UV) |
| Colore vertice, uv1 | da fare | |
| Materiali (draw -> texture) | da fare | |
| Nodi / trasformazioni / nomi parti | da fare | |

## 1. Container `.pak_hrd`

- Tutto **big-endian**. Il file inizia con `ENDI` + `SCNE`.
- Header della scena (~4-25 KB) senza stringhe: materiali, bounding box, draw call.
- Poi gli stream: `u32 BE lunghezza compressa` + zlib (`78 DA`). Tra uno stream e l'altro c'è l'header della risorsa.

## 2. Texture

Header di 47 byte prima della lunghezza compressa:

```
u8 1 | u32 w | u32 h | u32 w | u32 h | u16 formato | u32 mip | u32 0 | u32 0x80000000 | u32 1 | u32 size | u32 0 | u32 size
```

- Formato: `4` = DXT1, `7` = DXT5, `10` = DXN/ATI2 (normal map, X e Y; Z ricostruita).
- I dati sono **Xbox 360 tiled** (XGAddress2DTiledOffset) con swap a 16 bit. Il livello 0 sta all'inizio.
- La dimensione decompressa include le mip: ogni livello è allineato a 32x32 blocchi, più un mip tail. Esempi: 128x128 DXT5 = 4 x 16 KB, 256x256 DXT5 = 64 KB + 4 x 16 KB.
- I 7 blocchi "anomali" del rapporto precedente erano letti con 1 byte di sfasamento. Sono le texture grandi: 256x256, 256x128, 512x512.
- Il **logo Ferrari** e la **strumentazione** ci sono: blocco 28 (cruscotto 512x512, giorno), blocco 33 (versione illuminata), blocco 3 (loghi Ferrari, Brembo, OZ), blocco 36 (pannello interruttori).

Comando: `pgr4 tex <file.pak_hrd> <cartella>`.

## 3. `cartextures.pak`

- Archivio con magic `PAK`, con una directory di file `.bpr` per auto: `<auto>.bpr`, `_day`, `_night`.
- Ogni file è un container `BZR2` con un nome (es. `AlfaRomeo_SZ_Day`) e uno zlib annidato.
- Il contenuto sono gli **strumenti dell'HUD** (contagiri e tachimetro). Esempio: 608x256 ARGB 32 bit, tiled.
- Da fare: leggere la directory e i campi dimensione/formato dell'header BZR2 (`02 60` = 608, `01 00` = 256).

## 4. Geometria

### Gruppi

Un gruppo è formato da N vertex buffer seguiti da un index buffer.

Header del **primo VB**: `... 00 08 00 05 | u32 N (numero di VB del gruppo)`. Poi, per ogni VB:

```
u32 count | u32 nElem | nElem x (u16 tipo, u16 usage, u16 indice) | u32 count | u32 0 | u32 size
```

| Usage | Significato | Tipo | Byte |
|---|---|---|---|
| 1 | posizione | 7 | 8 (short x, y, z + short w) |
| 2 | normale (x3: normale, tangente, binormale) | 0x16 | 4 |
| 3 | UV (1 o 2 set) | 6 | 4 |
| 4 | colore | 1 | 4 |

- **Normale (0x16)**: u32 BE, DEC3N 10:10:10 con segno, X nei bit bassi (`x = bit 0-9, y = 10-19, z = 20-29`, /511). Le normali indicano il verso opposto all'ordine delle strip: nell'OBJ l'avvolgimento è invertito.
- **UV (6)**: due short con segno, **320 = 1.0** (0..320 = texture intera, 3200 = ripetuta 10 volte). V cresce verso il basso, quindi nell'OBJ `v = 1 - v`. Il secondo set (uv1, valori 64..450) sembra un atlante lightmap/AO: non è esportato.
- **`w` della posizione** varia dentro lo stesso VB (fino a 114 valori): non è l'id del pezzo. I pezzi sono i **gruppi**.
- Lo stride è la somma dei tipi: 20, 24, 28, 32, oppure 68 (7 posizioni: probabilmente morph o danni).
- Posizioni: short con segno. Asse x = laterale (simmetrico), y = alto, z = avanti. Origine y al centro ruota.
- `w` è costante per gruppo (3, 7, 54, 68, 164…): forse l'id della parte o del nodo. Da verificare.

**Index buffer**: header di 40 byte (`3F800000 0 0 0 3F800000 0 0 | u32 count | u32 0 | u32 size`). Indici u16, **triangle strip** con restart `FFFF`. Gli indici sono in ordine di primo uso.

### Draw call (nell'header della scena)

Record a lunghezza variabile, consecutivi, uno per draw:

```
u32 n (1 o 2) | n x (u32 start, u16 count) | u16 k | u32 ? | 8 byte
```

- **Range A** = LOD dettagliato. **Range B** = LOD basso, che usa gli stessi vertici. Tutti i range B vengono dopo tutti i range A nello stesso IB. Un record con n=1 non ha LOD B. La Stingray li ha tutti così.
- `k` sceglie il VB del gruppo. Non è un formato globale. Lo strumento lo risolve con vincoli: ogni `k` va a un solo VB, e vince il VB con `count == indice massimo + 1`.
- Un run di record parte da start A = 0, e la fine del run corrisponde alla lunghezza dell'IB. I run sono nello stesso ordine dei gruppi.

### Scala per auto (21/10, verificata su 123/123 auto: `pgr4 bboxscale`)

**La scala NON è globale.** Ogni auto ha nell'header i 6 float della bounding box dell'intera auto (min xyz, max xyz, in metri). Le posizioni in short sono `valore * scala` con origine nell'origine del gioco (errore di offset 0,000 m); `scala = (max - min) / estensione dei vertici LOD0`, uguale su x, y e z (rapporto 1,000). Lo strumento cerca nell'header la box più grande compatibile (`Geo.DetectScale`); trovata su tutte le 123 auto. Esempi: 288 GTO 6,772e-5, Mini 4,955e-5, K1200R 3,686e-5 (le moto hanno circa la metà delle auto). Passi risultanti: Mini 2,035 m (reale 2,03), Gallardo 2,560 (2,56), Enzo 2,636 (2,65), 599 2,766 (2,75), Ford GT 2,700 (2,71), K1200R 1,597 (1,57). La vecchia costante (solo 288 GTO) è sbagliata per le altre auto: gli export fatti prima del 21/10 sera hanno scale errate.

### Bounding box e scala (note iniziali, solo 288 GTO)

- 288 GTO, header `0x1290`: min (-1.004, -0.321, -2.055), max (1.004, 0.940, 2.117), in metri.
- Scala: **1 unità = 1.00443 / 14832 = 6.772e-5 m**, uguale su x e y. Il passo viene 36311 unità = 2.459 m (reale 2.45 m).
- Sull'asse z la bbox è più larga della mesh. Da capire.

Comandi:

| Comando | Cosa fa |
|---|---|
| `pgr4 obj <file> <cartella>` | `<auto>_LOD0.obj` (range A) e `_LOD1.obj` (range B) + `.mtl`: un oggetto `part_NN` per gruppo, un `usemtl mat_XXXXXXXX` per draw (nome dal campo `?` del record, da confermare), metri, normali, UV |
| `pgr4 uvplot <file> <gruppo> <texture> <png>` | wireframe UV di un gruppo sopra una texture |
| `pgr4 geo <file> <cartella>` | render PNG di A e B (gli OBJ di prova senza UV non servono più) |
| `pgr4 geocheck <cartella Cars>` | controllo su tutte le auto |
| `pgr4 draws <file>` | tabella dei draw con indice min/max |

## 4b. Materiali, slot texture, tipo di parte (21/10, verificato su 123/123 auto con `matcheck`)

- **Tabella materiali** a `0x6A`, `n` record da 42 byte (n = u32 a `0x66` = u32 a `0x1C`): `u16 0x96 | u16 A | u32 B | u32 C | u32 flags | u16 0 | 4 x u32 colore | u32 D | u32 tipo`.
  A, B, C sono **slot texture** (0 = nessuna). B punta sempre a una DXN (normal map), A e C mai (0 eccezioni su 123 auto). Tipo 9 = A texture rotta, C intatta. Il colore 1 (ARGB) è il colore base.
- **Slot**: prima della prima texture c'è `u32 numero slot`, poi ogni slot è un byte 0 (vuoto) oppure l'header da 47 byte + zlib. Lo slot 0 è sempre vuoto. Slot -> indice texture = ordine degli stream texture (`Mat.Slots`).
- **Dopo ogni run di draw**: `u32 1 | u32 n | n x (u32 0, u32 materiale, u32 flag, u32 0, u32 0) | u32 nodo | u16 tipo parte | ...`. Il materiale del draw i è la tabella[materiale]. Sostituisce l'ipotesi "extra = id materiale" (era sbagliata).
- **Tipo parte** (u16 dopo il nodo): stesso id per le stesse parti su auto diverse. Nomi in `PartNames.cs`, dedotti da posizione/dimensioni/materiali (288 GTO e C4): 01-04 gomma, 05-08 cerchio, 09-0C disco sfocato, 0D-10 canale cerchio, 15-18 disco freno, 19-1C pinza, 1D-27 fanali accesi, 39-3C fari, 41-42 targa, 53 volante, 58/59 cofani, 5A/5B paraurti, 65/67 strumenti, 85-89/6F-70 lancette, 95/96 parabrezza/lunotto, 9D/9E specchi, 9F/A0 finestrini, A1 retrovisore, A3/A4 tergicristalli, C9-E0 fanali, 00 carrozzeria/interno.
- **Nomi dei materiali**: il gioco non ne ha. L'export li costruisce come `<parte dominante>_<classe>_<texNN | colore>` (+ `_1`, `_2` se restano doppioni). Parte dominante = quella con più indici che usa il materiale. Classe dal campo tipo (dedotta dall'uso su 123 auto, `mattypes`): 1 paint (bianco, tinta dal colore auto: corpo/specchi/cofani), 2 base, 3 flat, 4 glass, 6 decal (alpha: lancette, etichette), 7 decal2, 8 metal, 9 lamp, 10 lamp_lit, 11 disc, 12 trim, 13 disc2. `texNN` = indice della texture principale (file PNG `<auto>_NN_...`), altrimenti nome del colore base. Il numero del materiale originale resta nel commento `# game material N` del .mtl. Le classi 2, 3, 7, 8, 12 sono incerte.
- **Etichetta texture** (euristica sul contenuto, `TexTag`): `weave` (dettaglio fine regolare: carbonio, rete, tessuto), `plain`, `dark`, `colour`, `grad` (sfumata), `alpha` (per lo più trasparente), `normal`; `tex` (nessuna) non compare. Verificata a occhio solo su pochi casi (tex32 della C4 è davvero una trama).
- **Tabella di rinomina**: `PGR4DEV\names\<auto>.txt`, creata al primo export con una riga per materiale: `nome_auto = nome_nuovo   # m<id>`. Modifica la parte dopo `=`; il commento `# m<id>` resta e ha la precedenza sul nome. L'export successivo la applica (nomi doppi ricevono `_2`). Comandi: `pgr4 obj <file> <cartella>` (una auto), `pgr4 objall <cartella Cars> <cartella out>` (tutte, 123/123 senza errori).
- **Mano**: i dati sono sinistrorsi (+x = sinistra dell'auto, -z = davanti). L'OBJ nega x (e le normali x): destrorso, avvolgimento della strip invariato.
- Non verificato: lato L/R dei nomi (x>0 = L del gioco), significato di flags/D/colori 2-4, ordine di blending.

## 5. Altri strumenti di studio

| Comando | Cosa fa |
|---|---|
| `scan` | elenco degli stream |
| `gaps` | header grezzi fra gli stream |
| `census` | censimento delle texture |
| `dump` | tutti gli stream decompressi |
| `inflate` | zlib a un offset dato |
| `raw` | render di dati GPU grezzi |
| `verts` | primi vertici di uno stream |
| `ib` | indici di uno stream |
| `ibscan` | analisi dell'ordine degli indici |
| `find` | ricerca di valori nell'header |
| `floats` | ricerca di float nell'header |
| `words` | dump dell'header in u32, float e short |

## Prossimi passi proposti

1. Fatto il 20/10: UV, normali, pezzi separati.
2. Materiali: dove il draw record o l'header collega una texture a un draw.
3. Verificare la scala su 2-3 auto con passo noto.
4. Header della scena: nodi, trasformazioni, `w` per parte, ruote, porte.
5. `cartextures.pak`: leggere directory e BZR2, ed esportare tutti gli strumenti.

## FBX export + viewer (2026-10-25)

- `tools\pgr4 fbx <car.pak_hrd> <outDir> [lod0|lod1|all]` writes `<outDir>\<car>.fbx` and `<outDir>\textures\*.tga` (all textures, RGBA 32 bit);
  `fbxall <carsDir> <outRoot>` every car (PGR4 123/123, PGR3 80/80 OK, out_fbx\); `tga <car> <dir>` textures only; `fbxcheck` / `fbxtree <fbx> [depth]` read a file back.
- Scene: `<car> > LOD0 | LOD1 > [wheel_FL.. | lamp_overlays >] part > part__material (mesh)`. Same part and material names as the OBJ export (names\ tables apply),
  same axes (x negated, metres, Y up), UV v up. The game has no hierarchy: the wheel_XX / lamp_overlays nodes are only a grouping of ours.
- Material = colour 1 or main colour texture (Texture record, relative path `textures\x.tga`). Writer shared with gt_dev: `tools\shared` (FbxFile, FbxBuilder, Tga).
- Viewer `tools\pgr4view` (WinForms + Direct3D 11, built like gt_dev's GTViewer): car list of the game folder, tree with check boxes, 3D view, textures tab,
  File > Export FBX / textures TGA / OBJ / all cars. `pgr4view --shot <car> <out.png> [--lod N --yaw D --pitch D --flat --wire --fbx <dir>]` renders off screen;
  `--ui-check <car> <report.txt>` checks the window off screen. Build: `dotnet build -c Release -o bin` in the tool folder.
