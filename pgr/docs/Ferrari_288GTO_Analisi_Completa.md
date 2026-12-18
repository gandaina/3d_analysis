# Ferrari 288 GTO --- analisi del file `Ferrari_288GTO.pak_hrd`

> **Stato:** rapporto di lavoro, aggiornato al 20 ottobre 2026\
> **Obiettivo:** documentare tutte le scoperte fatte finora durante
> l'estrazione e l'analisi delle risorse della Ferrari 288 GTO.\
> **Nota importante:** le classificazioni dei blocchi sono ipotesi
> basate su struttura e contenuto; dove non è stata verificata una
> decodifica completa, il rapporto lo dichiara esplicitamente.

------------------------------------------------------------------------

## 1. Riepilogo

È stato esaminato il file `Ferrari_288GTO.pak_hrd` e sono stati
individuati **181 blocchi decompressi**. Il contenuto non è composto
soltanto da texture: i blocchi sembrano appartenere a più famiglie di
risorse, tra cui possibili buffer geometrici, indici e dati grafici.

L'estrazione iniziale ha generato **30 immagini PNG candidate**. Queste
anteprime sono utili per riconoscere le risorse che sembrano texture, ma
non dimostrano che tutte le texture siano state recuperate
correttamente.

Restano due elementi attesi ma non ancora identificati in modo
convincente:

-   il **logo Ferrari**;
-   la **texture della strumentazione/cruscotto**.

La loro assenza dalle anteprime è un segnale che l'estrazione o la
decodifica potrebbe essere incompleta, oppure che queste risorse si
trovino in un atlas, in blocchi non ancora classificati o in un archivio
condiviso esterno al file esaminato.

## 2. File e artefatti prodotti

### File di origine

-   `Ferrari_288GTO.pak_hrd`

### Dati estratti

-   `pgr4_zlib_dump/Ferrari_288GTO/manifest.json` --- inventario dei
    blocchi decompressi e relativi metadati.
-   `pgr4_zlib_dump/Ferrari_288GTO/` --- payload decompressi e header
    estratti per i blocchi.
-   `pgr4_texture_preview/` --- anteprime PNG candidate generate durante
    il primo passaggio.

### Report e pacchetti di lavoro

-   `Ferrari_288GTO_all_decoded_candidates.jpg` --- contact sheet delle
    anteprime candidate.
-   `Ferrari_288GTO_all_texture_candidates.zip` --- pacchetto del primo
    passaggio: PNG candidate, dati grezzi selezionati, header,
    inventario CSV e README.
-   `Ferrari_288GTO_deep_scan_bundle.zip` --- pacchetto della scansione
    approfondita: payload e header di tutti i 181 blocchi, anteprime,
    inventario CSV e note.
-   `Ferrari_288GTO_deep_scan/all_181_blocks.csv` --- inventario
    tabellare di tutti i blocchi.
-   `Ferrari_288GTO_deep_scan/findings.md` --- appunti della scansione
    approfondita.

I nomi e i percorsi qui sopra sono quelli degli artefatti generati
durante l'analisi; il contenuto effettivo dei pacchetti va mantenuto
insieme al file sorgente per consentire verifiche e nuove decodifiche.

## 3. Metodo seguito finora

1.  Individuazione e decompressione dei blocchi contenuti nel file.
2.  Generazione di un manifest con indice, header, dimensione
    decompressa e offset.
3.  Raggruppamento preliminare in base al campo di tipo letto come
    `uint16` little-endian all'offset 18 dell'header.
4.  Selezione dei blocchi potenzialmente texture-like (tipi 4, 7 e 10).
5.  Tentativi di interpretazione e decodifica di alcuni payload come
    immagini.
6.  Esportazione delle anteprime in PNG e generazione di un contact
    sheet.
7.  Scansione più ampia dei 181 blocchi per non perdere risorse non
    riconosciute dal primo passaggio.

Questa procedura ha permesso di produrre un inventario ampio e
conservare i dati grezzi, ma non ha ancora stabilito definitivamente la
struttura completa del formato.

## 4. Inventario dei tipi di blocco

Il campo di tipo interpretato nell'header ha prodotto questa
distribuzione:

  -----------------------------------------------------------------------
              Tipo rilevato         Numero di blocchi Interpretazione
                                                      preliminare
  ------------------------- ------------------------- -------------------
                        `0`                        69 Possibili index
                                                      buffer o dati di
                                                      indici

                        `6`                        62 Possibili vertex
                                                      buffer o dati
                                                      geometrici
                                                      strutturati

                        `7`                        19 Candidati texture;
                                                      alcune decodifiche
                                                      tentate come DXT5

                        `4`                        13 Candidati texture;
                                                      alcune decodifiche
                                                      tentate come DXT1

                       `22`                        13 Famiglia non
                                                      identificata;
                                                      possibile contenuto
                                                      strutturato legato
                                                      alla geometria o ad
                                                      altre risorse

                       `10`                         5 Candidati
                                                      grafici/texture,
                                                      formato non risolto

                 **Totale**                   **181** 
  -----------------------------------------------------------------------

### Quanto sono affidabili queste classificazioni?

-   **Conteggi:** sono quelli ottenuti dal campo interpretato
    nell'header e sono riproducibili dal manifest.
-   **Tipo 0:** in diversi payload si vedono sequenze di valori a 16 bit
    simili a indici, ad esempio progressioni `0000 0001 0002 0003`
    seguite da valori come `FFFF`. È compatibile con dati di indici, ma
    non è ancora una prova per ogni blocco.
-   **Tipo 6:** i payload presentano struttura e header ricorrenti,
    compatibili con buffer geometrici; la semantica esatta dei campi non
    è stata confermata.
-   **Tipo 22:** la famiglia è ancora ignota; non va esclusa come
    possibile contenitore di dati rilevanti.
-   **Tipi 4, 7 e 10:** sono stati scelti come candidati texture in base
    agli indizi disponibili, non perché il formato sia stato
    completamente documentato.

## 5. Texture candidate e formati tentati

Sono state generate **30 anteprime PNG candidate**. Tra i nomi prodotti
ci sono file del tipo:

-   `Ferrari_288GTO_0000_128x128_type7_DXT5.png`

Le ipotesi di decodifica utilizzate finora sono:

-   **Tipo 4 → DXT1:** ipotesi di lavoro.
-   **Tipo 7 → DXT5:** ipotesi di lavoro.
-   **Tipo 10 → non risolto:** il formato e la disposizione dei dati non
    sono stati determinati.

Queste associazioni non devono essere considerate specifiche definitive
del formato. Un'immagine apparentemente corrotta può dipendere da un
formato di compressione sbagliato, da dimensioni interpretate male, da
tiling/swizzling, da mipmap o da un header letto con offset o endianess
errati.

### Perché le 30 anteprime non sono necessariamente tutte le texture

Il primo passaggio ha usato una selezione di tipi e interpretazioni
candidate. Una texture può non comparire perché:

-   appartiene a un tipo di blocco non ancora riconosciuto;
-   è salvata in forma tiled/swizzled o con una disposizione specifica
    della GPU;
-   il formato o la dimensione sono interpretati in modo errato;
-   è una mipmap, una parte di atlas o un frammento;
-   il materiale usa una risorsa condivisa esterna al pacchetto della
    singola vettura;
-   i dati sono incorporati in una struttura più grande anziché in un
    blocco texture autonomo.

## 6. Sette blocchi texture-like con dimensioni anomale

Sette blocchi dei tipi 4/7/10 hanno prodotto valori di larghezza/altezza
apparentemente impossibili, se interpretati direttamente come interi
little-endian. **Non sono stati scartati**: vanno considerati casi
prioritari per l'analisi degli header.

  -----------------------------------------------------------------------------
      Indice blocco              Tipo Dimensioni interpretate        Dimensione
                                                                    decompressa
  ----------------- ----------------- ----------------------- -----------------
                  3                 7   `16777216 × 16777216`      131.072 byte

                 28                 7   `33554432 × 33554432`      393.216 byte

                 32                 7          `0 × 16777344`       81.920 byte

                 33                 7   `33554432 × 33554432`      393.216 byte

                 34                 7          `0 × 16777344`       81.920 byte

                 35                10          `16777344 × 0`       81.920 byte

                 36                 4   `16777216 × 16777216`       65.536 byte
  -----------------------------------------------------------------------------

Questi valori non sono dimensioni valide per immagini normali. Le
spiegazioni possibili includono:

1.  offset errato per la lettura dei campi;
2.  endianess o larghezza del campo diversa da quella ipotizzata;
3.  campi che non rappresentano direttamente larghezza e altezza;
4.  header di un tipo differente o variante del formato;
5.  dati di più livelli o superfici impacchettati in un singolo payload.

Le dimensioni riportate sono quindi **valori interpretati**, non
dimensioni reali accertate. La priorità è confrontare gli header
completi di questi sette blocchi con quelli delle texture che si
decodificano correttamente e analizzare i byte circostanti nel file
sorgente.

## 7. Logo Ferrari e strumentazione assenti

L'assenza di una texture chiaramente riconoscibile per il logo Ferrari e
di una texture per il quadro strumenti è il principale indizio che il
recupero non sia ancora completo.

### Possibili spiegazioni da verificare

-   **Texture atlas:** il logo o la strumentazione potrebbero essere una
    piccola regione di una texture più grande.
-   **Formato non riconosciuto:** potrebbero trovarsi in un blocco di
    tipo 10, 22 o in un'altra famiglia non classificata.
-   **Decodifica errata:** potrebbero essere presenti ma apparire
    illeggibili per via di DXT/format, swizzle, tiling, mipmap o
    dimensioni errate.
-   **Materiali e geometria separati:** la mesh potrebbe riferirsi a
    texture tramite indici o descrittori in altri blocchi.
-   **Risorse condivise:** il logo o alcuni elementi del cruscotto
    potrebbero essere caricati da un archivio comune del gioco, anziché
    dal pacchetto della singola vettura.
-   **Texture generate o composte:** una parte dell'aspetto della
    strumentazione potrebbe dipendere da più texture o da
    materiali/shader, non da una singola immagine facilmente
    identificabile.

Al momento non c'è evidenza sufficiente per stabilire quale spiegazione
sia quella corretta.

## 8. Cosa manca per una decodifica completa

Il lavoro svolto finora è soprattutto **estrazione, inventario e
classificazione preliminare**. Restano da completare:

-   conferma della struttura dell'header;
-   conferma del significato del campo tipo;
-   conferma dei campi per larghezza, altezza, formato e mipmap;
-   riconoscimento di tiling/swizzling e di eventuali layout specifici
    della GPU;
-   decodifica alternativa dei sette blocchi anomali;
-   analisi dei blocchi di tipo 10 e 22;
-   correlazione tra mesh, materiali e riferimenti alle texture;
-   ricerca di archivi comuni o di ulteriori pacchetti da cui vengono
    caricate risorse condivise;
-   verifica visiva di ogni texture candidate, non solo dei file che
    risultano subito decodificabili.

## 9. Prossimi passi consigliati

### Priorità 1 --- capire i sette header anomali

Confrontare i byte degli header dei blocchi 3, 28, 32, 33, 34, 35 e 36
con quelli di texture candidate decodificate. Provare offset e
interpretazioni alternative senza modificare i payload originali.

### Priorità 2 --- decodifiche alternative

Per i payload candidati, provare formati e layout alternativi e
confrontare le immagini risultanti. Le prove dovrebbero includere almeno
la verifica delle dimensioni attese dal numero di byte, il trattamento
dei mipmap e possibili disposizioni tiled/swizzled.

### Priorità 3 --- ispezionare i tipi 10 e 22

Non limitarsi ai tipi 4 e 7. Estrarre stringhe, pattern ripetuti,
riferimenti e possibili descrittori nei blocchi di tipo 10 e 22,
mantenendo i file grezzi per poter ripetere l'analisi.

### Priorità 4 --- correlare geometria e materiali

Esaminare i blocchi che sembrano index/vertex buffer e cercare strutture
che possano descrivere submesh, materiali, nomi o indici delle risorse.
Questo potrebbe chiarire quali texture sono realmente associate alla
carrozzeria, all'abitacolo e al cruscotto.

### Priorità 5 --- cercare risorse condivise

Se logo e strumentazione non emergono dal pacchetto, analizzare gli
archivi globali/comuni del gioco e confrontare i riferimenti usati da
altre vetture. Non concludere che una texture manchi dal gioco solo
perché non è presente nelle anteprime di questo pacchetto.

## 10. Conclusioni

-   Sono stati inventariati **181 blocchi decompressi**.
-   La distribuzione dei tipi suggerisce che il file contenga una
    combinazione di dati geometrici e grafici.
-   Sono state prodotte **30 anteprime PNG candidate**, ma la copertura
    delle texture non è dimostrata completa.
-   Le associazioni tipo 4/DXT1 e tipo 7/DXT5 sono ipotesi operative.
-   **Sette blocchi** hanno dimensioni interpretate impossibili e
    meritano un'analisi mirata.
-   Il logo Ferrari e la strumentazione non sono stati identificati con
    certezza.
-   Tutti i payload e gli header sono stati conservati nel pacchetto di
    scansione approfondita, così da poter ripetere le prove senza
    ripartire da zero.

**Conclusione operativa:** non considerare conclusa l'estrazione delle
texture. La prossima fase dovrebbe partire dai sette header anomali e
dai blocchi di tipo 10/22, per poi collegare i riferimenti dei materiali
alle risorse e verificare l'eventuale dipendenza da archivi condivisi.

------------------------------------------------------------------------

## Appendice A --- Pacchetto di riferimento

Il pacchetto `Ferrari_288GTO_deep_scan_bundle.zip` contiene l'inventario
completo e i dati grezzi estratti per i 181 blocchi, insieme alle
anteprime e alle note. Conservare una copia insieme a
`Ferrari_288GTO.pak_hrd`.

## Appendice B --- Convenzioni del rapporto

-   **Osservato:** valore o artefatto direttamente presente nei dati
    estratti.
-   **Ipotesi:** interpretazione plausibile ma non ancora dimostrata.
-   **Da verificare:** test necessario per confermare o confutare
    l'ipotesi.
