# Guida all'uso

([English version](GUIDE.md)) Come aprire un'auto, modificarla ed esportarla. La finestra è uguale per tutti i giochi; l'elenco completo di
menu e comandi è in [STANDARD.md](../STANDARD.md) (in inglese).

![La finestra](img/tdu2view.jpg)

## 1. Per iniziare

1. Scarica l'[ultima versione](https://github.com/gandaina/3d_analysis/releases/latest) e scompattala. Servono Windows 10/11 x64 e il
   [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0).
2. Avvia l'`.exe` nella cartella del tuo gioco.
3. **File > Open game folder** e scegli la cartella indicata qui sotto. Il programma se la ricorda, e la legge soltanto.

| Gioco | Programma | Cartella da scegliere |
|---|---|---|
| Juiced 2 (PC) | `j2view` | il gioco installato, con `Juiced2_HIN.exe`, `scripts.jfs` e `cars\` |
| Test Drive Unlimited | `tdu2view` | la cartella estratta con `EuroZ\Bnk`, o la cartella `<id>.data` del pacchetto Games on Demand |
| Test Drive Unlimited 2 | `tdu2view` | la cartella con `bigfile0..2.map` e `.big` |
| PGR 3 / 4 | `pgrview` | il gioco estratto, o una cartella di file `.pak_hrd` |
| Gran Turismo 5 / 6 | `gtview` | `GT5_VOL` o `GT6_VOL` estratti, o la cartella che li contiene entrambi |
| Blur | `blurview` | il gioco estratto che contiene `cache\root.pak` |
| Test Drive: Ferrari Racing Legends | `ferrariview` | `PakFiles\Vehicles` del gioco estratto |
| Ferrari: The Race Experience | `ferrarips3view` | `PS3_GAME\USRDIR\FER\PS3\BURN` (`CDFILES.DAT`, `ARCHIVE0.AR`) |
| Forza Motorsport | `fm1view` | `media\cabs` del gioco estratto |
| Enthusia | `enthview` | il volume estratto che contiene `cars_A` e `cars_B` |

"Estratto" vuol dire che i file devono già essere fuori dall'immagine del disco o dal volume del gioco: i viewer non lo fanno.

## 2. Aprire e guardare

- **Trovare un'auto**: scrivi nella casella di ricerca e fai doppio clic sul nome. Il menu sopra la lista sceglie un gruppo.
- **Muoversi**: tasto sinistro ruota, tasto destro sposta, rotella per lo zoom. `F` inquadra tutto, `S` il pezzo selezionato.
- **Modificarla**: i menu a sinistra (vernice, cerchi, kit...) sono le opzioni del gioco, quindi cambiano da un gioco all'altro.
- **Nascondere un pezzo**: togli la spunta nell'albero. Quello che non è spuntato non viene nemmeno esportato.
- **Barra**: `Wire` reticolo, `Tex` texture, `Alpha` trasparenze, `Refl` riflessi, `Smooth` ombreggiatura morbida, `AA` bordi morbidi.

## 3. Esportare

| Vuoi | Fai così | Ottieni, in `<cartella>\<auto>\` |
|---|---|---|
| l'auto intera | `OBJ`, `FBX` o `glb` nella barra | `obj\`, `fbx\` o `gltf\` |
| un pezzo solo | tasto destro sul pezzo nell'albero > **Export this part** | `parts\obj`, `parts\fbx` o `parts\gltf` |
| ogni pezzo in un file suo | **Parts > Every part** | come sopra, un file per pezzo, più `parts.txt` |
| le texture | **File > Export the car's textures** | `textures\*.png` |
| tutte le auto | **All cars** (premilo di nuovo per fermare) | una cartella per auto ed `export_all.txt` |

**Quale formato**: glb ha tutto in un file (Blender, motori di gioco, web); FBX ha le texture accanto; OBJ è il più semplice e segue le
regole di ZModeler 2. Unità in metri, asse Y in alto.

**I pezzi separati** stanno sulla loro origine, quando il gioco la dà: la ruota sul mozzo, il volante dritto sul piantone, la porta sulla
cerniera. Altrimenti l'origine è al centro della base. `parts.txt` dice dove va ogni pezzo nell'auto (posizione, quaternione).

Dopo ogni esportazione il programma rilegge i file e li confronta con il modello. La barra in basso dice `OK` o che cosa non va.

## 4. Il tuo gioco

Opzioni, gruppi, pezzi e limiti noti cambiano da un gioco all'altro: **[tutti i programmi, uno per uno](GIOCHI.md)**. Leggi il tuo prima di chiederti
perché un'auto è senza ruote (Forza e Gran Turismo le tengono a parte) o dove sono i sedili (in Juiced 2 stanno nei gruppi *Shared*).

## 5. Senza finestra

```
j2view --shot "D:\Juiced 2 - Hot Import Nights" MINI mini.png --pick "Seats=5" --pick "Steering wheel=3"
j2view --export-all "D:\Juiced 2 - Hot Import Nights" D:\out glb MINI
j2view --export-all "D:\Juiced 2 - Hot Import Nights" D:\out parts "steering"
```

L'ultima parola filtra per nome. `--shot` scrive anche un `.txt` con tutti i pezzi, i materiali e le texture.

## Se qualcosa non va

| Cosa vedi | Motivo |
|---|---|
| un messaggio che comincia con "No ..." all'apertura | non è la cartella della tabella, o il gioco non è estratto |
| il programma non parte | manca il .NET 9 **Desktop** Runtime (x64) |
| sembra mancare un pezzo | guarda se è spuntato: luci rotte, parti a raggi X e simili all'inizio sono spente |
| l'aspetto è diverso dal gioco | la vista 3D è uno studio neutro, non usa gli shader del gioco |

Per il resto apri una [segnalazione](https://github.com/gandaina/3d_analysis/issues) con gioco, auto, opzioni scelte e una foto.
