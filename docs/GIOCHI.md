# Tutti i programmi, uno per uno

([English version](GAMES.md)) Che cosa apre ogni viewer, le sue opzioni e i suoi limiti. Come funzionano la finestra e le esportazioni è
nella [guida all'uso](GUIDA.md) ed è uguale per tutti.

[Juiced 2](#juiced-2-j2view) - [Test Drive Unlimited 1 e 2](#test-drive-unlimited-1-e-2-tdu2view) - [PGR 3 e 4](#project-gotham-racing-3-e-4-pgrview) -
[Gran Turismo 5 e 6](#gran-turismo-5-e-6-gtview) - [Blur](#blur-blurview) - [Ferrari Racing Legends](#test-drive-ferrari-racing-legends-ferrariview) -
[Ferrari: The Race Experience](#ferrari-the-race-experience-ferrarips3view) - [Forza Motorsport](#forza-motorsport-fm1view) - [Enthusia](#enthusia-enthview)

## Juiced 2 (`j2view`)

![Juiced 2](img/j2view.jpg)

- **Cartella**: il gioco PC installato (`Juiced2_HIN.exe`, `scripts.jfs`, `cars\`).
- **Lista**: 91 auto divise per paese, e i gruppi `Shared: wheels` (cerchi), `seats` (sedili), `steering wheels` (volanti), `brakes` (freni): 246
  pezzi da aprire da soli. "Not in the catalogue" = presente nei file del gioco ma non nel suo negozio.
- **Opzioni**: *Paint* (vernice), *Wide body kit* (kit largo), paraurti, minigonne, cofano, tetto, baule, alettone, luci, specchi, scarico (quelli che
  l'auto ha), *Wheels* (163 cerchi), *Wheel colour*, *Seats* (15), *Steering wheel* (12), *Lamps* (luci spente / accese). Un cerchio da solo ha *Tyre*, con sei misure.
- **Pezzi**: porte, sedili, volante, lancette, specchi, vetri; ogni ruota è un gruppo (cerchio + gomma), il divano posteriore è separato.
  `tuning_xray` è la vista a raggi X dell'officina (motore, sospensioni), all'inizio spenta.
- **Le gomme** hanno la misura di ogni asse scritta nel gioco (195/55R16 sulla MINI), con battistrada e scritte.
- **Limiti**: un solo livello di dettaglio; vinili e neon non vengono applicati; `BLANK` è un'auto vuota del gioco, senza ruote.
- **Note tecniche**: [formati](../juiced2/FORMAT.md), [viewer](../juiced2/NOTES_PORT.md).

```
j2view --shot "D:\Juiced 2 - Hot Import Nights" MINI mini.png --pick "Seats=5" --pick "Steering wheel=3"
```

## Test Drive Unlimited 1 e 2 (`tdu2view`)

![Test Drive Unlimited 2](img/tdu2view.jpg)

- **Cartella**: per TDU 2 quella con `bigfile0..2.map` e `.big`; per TDU 1 la cartella estratta con `EuroZ\Bnk`, oppure la cartella `<id>.data`
  (`Data0000`...) del pacchetto Games on Demand, senza estrarla. La prima apertura di TDU 2 crea un indice: circa un minuto.
- **Lista**: 111 auto (TDU 2), 99 auto e moto (TDU 1), come `marca / modello`.
- **Opzioni**: *Rim* (cerchi), *Paint* (TDU 2: i colori dell'auto, 38 sulla RS6), *Interior* (interni sì / no).
- **Livelli di dettaglio**: alto, medio, basso (in TDU 1 può mancarne uno). Ruote e abitacolo sono solo in quello alto.
- **Pezzi**: l'albero dei nodi del gioco. Volumi di servizio e riflessi di luce a terra all'inizio sono spenti.
- **Scheda Game textures**: tutte le texture del gioco (25.984 e 21.904).
- **Limiti**: TDU 1 non ha la lista delle vernici (sta nel database del gioco, non letto); sulla sua Audi A3 il pannello `PAINT_P` copre le ruote: togli
  la spunta; pochi nomi di pezzi mostrano un `?`.
- **Note tecniche**: [TDU 1](../tdu2/FORMAT_TDU1.md), [TDU 2](../tdu2/FORMATO_TDU2.md), [viewer](../tdu2/NOTES_PORT.md).

```
tdu2view --shot "D:\TDU2" rs6_avant rs6.png --pick Rim=2 --pick Paint=33
```

## Project Gotham Racing 3 e 4 (`pgrview`)

![Project Gotham Racing](img/pgrview.jpg)

- **Cartella**: un gioco estratto (la sua `Game\Cars`), una cartella di file `.pak_hrd`, o una cartella che contiene entrambi i giochi: ognuno diventa
  un gruppo. **File > Open file** apre un singolo `.pak_hrd`.
- **Lista**: 203 auto (80 di PGR 3, 123 di PGR 4).
- **Opzioni**: *LOD 1* = il modello basso ripulito (predefinito) o com'è nel gioco.
- **Livelli di dettaglio**: alto e basso.
- **Pezzi**: con un nome (`body`, `tyre_FL`, `steering_wheel`, `interior`, lancette...). Anche i materiali (`body_paint_white_1`): per rinominarli modifica il
  file di testo dell'auto in `tools\names`, accanto al programma. `lamp_overlays` sono le luci accese, all'inizio spente.
- **Limiti**: Ford GT, Joss Supercar e Ultima GTR sono in entrambi i giochi e condividono la tabella, quindi qualche nome di materiale può essere sbagliato.
- **Note tecniche**: [formato](../pgr/docs/FORMATO_PGR4.md), [viewer](../pgr/NOTES_PORT.md).

```
pgrview --shot "D:\PGR4" Ferrari_288GTO gto.png --lod 1
```

## Gran Turismo 5 e 6 (`gtview`)

![Gran Turismo](img/gtview.jpg)

- **Cartella**: il volume estratto `GT5_VOL` o `GT6_VOL` (contiene `car`), o la cartella che li contiene entrambi.
  **File > Open file** apre un singolo file di modello o di texture.
- **Lista**: gruppi `GT5 cars`, `GT6 cars`, `GT5 wheels`, `GT6 wheels`, `GT6 wing parts`. La ricerca trova anche il codice del modello (`00010105`).
- **Opzioni**: *Paint colour* (GT6), e un menu per ogni cosa che l'auto può cambiare: cofano, paraurti, alettone, scarico, freni, luci giorno / notte...
- **Livelli di dettaglio**: qui il menu LOD sceglie anche il file: `hq body`, `race body`, `cockpit`, `wheel`, ognuno con i suoi livelli. Le **ruote non
  sono montate sull'auto**: sono modelli separati, in fondo al menu.
- **Esportazione**: l'auto intera scrive tutti i file e tutti i livelli. Per avere solo quello che vedi, spunta **File > Export the current LOD only**.
- **Pezzi**: ombre, oggetti di servizio e forme che il gioco non disegna all'inizio sono spenti.
- **Note tecniche**: [modelli](../gt/docs/mdl3.md), [texture](../gt/docs/txs3.md), [database](../gt/docs/specdb.md), [viewer](../gt/NOTES_PORT.md).

```
gtview --shot "D:\GT6_VOL" "MX-5 (NA)" mx5.png --pick "Paint colour=2"
```

## Blur (`blurview`)

![Blur](img/blurview.jpg)

- **Cartella**: il gioco Xbox 360 estratto che contiene `cache\root.pak`. **File > Open file** apre un `.model` singolo.
- **Lista**: 81 auto.
- **Opzioni**: nessuna, a parte il livello di dettaglio.
- **Livelli di dettaglio**: fino a quattro. Un livello che non si riesce a leggere viene saltato e segnalato nel rapporto di `--shot`.
- **Pezzi**: uno per ogni mesh (`E_Tyre_FrontLeft`, `e_window_back`, `rim_frontleft`...).
- **Nota**: modelli e texture vengono scompattati una volta sola in una cache accanto al programma, quindi la prima apertura di un'auto è più lenta.
- **Note tecniche**: [texture](../blur/docs/TEXTURE_BINDINGS.md), [viewer](../blur/NOTES_PORT.md).

```
blurview --shot "D:\Blur_Extracted" audi_s3_stock s3.png
```

## Test Drive: Ferrari Racing Legends (`ferrariview`)

![Ferrari Racing Legends](img/ferrariview.jpg)

- **Cartella**: `PakFiles\Vehicles` del gioco Xbox 360 estratto (gli archivi `.bff`). **File > Open file** apre un singolo `.bff`.
- **Lista**: gruppi `Cars` (52) e `Cockpits` (52, gli abitacoli visti da dentro, come modelli separati).
- **Opzioni**: nessuna, a parte il livello di dettaglio.
- **Livelli di dettaglio**: A (il più dettagliato), B, C.
- **Pezzi**: carrozzeria, telaio, sospensioni, volante, e gomma e cerchio per ogni angolo (`LF`, `RF`, `LR`, `RR`).
- **Limiti**: alcune auto hanno il volante a sinistra dove quella vera lo aveva a destra: è il modello del gioco.
- **Note tecniche**: [viewer](../ferrari_x360/NOTES_PORT.md).

```
ferrariview --shot "D:\Ferrari\PakFiles\Vehicles" F40 f40.png
```

## Ferrari: The Race Experience (`ferrarips3view`)

![Ferrari: The Race Experience](img/ferrarips3view.jpg)

- **Cartella**: `PS3_GAME\USRDIR\FER\PS3\BURN` (`CDFILES.DAT`, `ARCHIVE0.AR`); va bene anche la cartella del gioco estratto che la contiene.
- **Lista**: 34 auto.
- **Opzioni**: nessuna.
- **Livelli di dettaglio**: solo il più alto, circa 170.000 triangoli.
- **Pezzi**: carrozzeria, interni, vetri; cerchio, pinza e disco per ogni ruota.
- **Limiti**: i livelli più bassi e i cerchi delle elaborazioni non vengono ancora letti.
- **Note tecniche**: [viewer](../ferrari_ps3/NOTES_PORT.md).

```
ferrarips3view --shot "D:\Ferrari_PS3\PS3_GAME\USRDIR\FER\PS3\BURN" FERRARIF40 f40.png
```

## Forza Motorsport (`fm1view`)

![Forza Motorsport](img/fm1view.jpg)

- **Cartella**: `media\cabs` del gioco Xbox estratto (`car_*.cab`, `Mega.ca2`, `MegaXPR.ca2`). **File > Open file** apre un `.cab` o un `.carbin`.
- **Lista**: gruppi `Cars` (234) e `Wheels` (269 ruote).
- **Opzioni**: *Paint* = i colori delle livree dell'auto.
- **Livelli di dettaglio**: da LOD1 (il più dettagliato) a LOD5 (circa 100 triangoli).
- **Pezzi**: paraurti, minigonne, alettoni, cofano, specchi, vetri, volante, pilota...
- **Limiti**: le **auto sono senza ruote** (il gioco tiene il collegamento in un database non ancora decifrato): si aprono nel gruppo `Wheels`, a colori
  uniformi. Si vedono insieme tutte le varianti dei kit: togli la spunta a quelle che non vuoi.
- **Note tecniche**: [archivi](../fm1/forza_fm1_cab_reverse_engineering.md), [texture](../fm1/fm1_xpr_format.md), [viewer](../fm1/NOTES_PORT.md).

```
fm1view --shot "D:\FM1\media\cabs" bmwm3gtr42 m3.png
```

## Enthusia (`enthview`)

![Enthusia](img/enthview.jpg)

- **Cartella**: il volume PS2 estratto che contiene `cars_A` e `cars_B`. **File > Open file** apre il file `000.pc` di un'auto.
- **Lista**: gruppi `Set A (race models, 4 LODs)` (modelli da gara) e `Set B (showroom models)` (modelli da esposizione), 211 auto ciascuno.
- **Opzioni**: *Paint* = i colori dell'auto, con il loro nome.
- **Livelli di dettaglio**: quattro per i modelli da gara, due per quelli da esposizione.
- **Pezzi**: carrozzeria, e ruota e pinza per ogni angolo.
- **Note tecniche**: [formati](../enthusia/NOTES.md).

```
enthview --shot "D:\ENTHUSIA\vol" "EUNOS ROADSTER" mx5.png --pick Paint=2
```
