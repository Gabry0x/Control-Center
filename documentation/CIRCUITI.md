# Circuiti: Aurora progetta, Velxio simula

Chiedi ad Aurora, per esempio: «progettami un circuito con Arduino Uno: un LED che lampeggia ogni secondo».

1. Il modello **sul PC** (Qwen4 in Strata o quello di Ollama, lo stesso dei documenti) scrive componenti, fili e programma:
   non consuma token online. (Il modello online riceve solo la tua richiesta, per capire che vuoi un circuito.)
2. Aurora controlla i collegamenti (pin inesistenti, componenti scollegati, cortocircuiti, LED senza resistenza).
3. Scarica il modello dalla memoria, avvia il simulatore [Velxio](https://github.com/davidmonterocrespo24/velxio)
   (AGPL) in Docker e compila il programma. Se non compila, fa una correzione.
4. **Avvia la simulazione** in un Edge (o Chrome) nascosto e confronta i risultati con quelli attesi: LED che
   lampeggiano, testo sul monitor seriale o sul display LCD, angolo dei servo, movimento dei motori passo-passo,
   tensioni e correnti sui voltmetri e amperometri, anche tenendo premuto un pulsante. Se qualcosa non torna, o il
   simulatore segnala troppa corrente, il modello corregge (fino a tre tentativi).
5. Salva il progetto in `Documenti\Aurora\Circuiti` (`.vlx` e un `.md` con componenti, collegamenti ed esito dei
   controlli) e apre Velxio nel browser: **Importa → scegli il file `.vlx` → Avvia**.

Il simulatore e il modello grande non girano mai insieme: Aurora ferma Velxio prima di ricaricare il modello,
oppure quando dici «chiudi il simulatore».

## Installazione (una volta sola)

1. Installa [Docker Desktop](https://www.docker.com/products/docker-desktop/) (4.37 o più recente).
2. In PowerShell (scarica alcuni GB; il simulatore è visibile solo dal tuo PC):

```powershell
docker run -d --name velxio -p 127.0.0.1:3080:80 -v velxio-data:/app/data -v velxio-arduino-libs:/root/.arduino15 -v velxio-arduino-user-libs:/root/Arduino -v velxio-ccache:/var/cache/ccache -v velxio-build:/var/lib/velxio-build ghcr.io/davidmonterocrespo24/velxio:master
docker stop velxio
```

## Trasformatori, alimentatori e convertitori DC-DC

Velxio non li ha: questi circuiti li simula **ngspice** direttamente, senza Docker, e lo schema è un disegno
`.svg` che si apre nel browser (accanto ci sono la netlist `.cir` e il riepilogo `.md`). Esempio: «progettami un
alimentatore 230 V → 5 V con trasformatore e ponte».

Installa ngspice una volta: scarica il pacchetto Windows a 64 bit da
[ngspice.sourceforge.io](https://ngspice.sourceforge.io/download.html) ed estrai la cartella `Spice64` in `C:\`.

- I moduli buck, boost e buck-boost sono modelli semplificati (tensione, corrente massima e rendimento), senza ripple.
  Per vedere il ripple si compone il convertitore con mosfet, diodo, induttanza, condensatore e onda PWM.
- **La tensione di rete (230 V) è pericolosa**: qui si simula soltanto. Il circuito vero va fatto controllare da un
  elettricista.

## Lista della spesa e montaggio

Con ogni circuito Aurora salva e apre una pagina `… montaggio.html`: cosa comprare (con il codice colori delle
resistenze), dove infilare ogni gamba sulla breadboard e quali ponticelli mettere, con le caselle da spuntare.
Per le tensioni pericolose c'è solo la lista.

## Sul telefono

Nell'app, **Aurora OS → Circuiti**: l'elenco dei circuiti fatti sul PC. Toccandone uno vedi il risultato della
simulazione, lo schema (si ingrandisce con due dita), la lista della spesa e i passi da spuntare mentre monti.
Il PC deve essere collegato.

## Caricare il programma sulla scheda

«Carica il programma sulla scheda»: Aurora chiede conferma, poi usa lo strumento ufficiale
[arduino-cli](https://arduino.github.io/arduino-cli/latest/installation/) per caricare lo sketch dell'ultimo circuito
sulla scheda collegata via USB. Installalo una volta, poi in PowerShell:

```powershell
arduino-cli core update-index
arduino-cli core install arduino:avr
```

Per ESP32 (`esp32:esp32`) e Pico (`rp2040:rp2040`) si aggiunge prima l'indirizzo del loro pacchetto, come spiegano
[Espressif](https://docs.espressif.com/projects/arduino-esp32/en/latest/installing.html) e
[arduino-pico](https://arduino-pico.readthedocs.io/en/latest/install.html).

## Limiti

- Provato con l'interfaccia di Velxio avviata dai sorgenti e Arduino Uno; **non ancora con l'immagine Docker**, né con
  ESP32 e Pico, né con il modello vero sul PC.
- I risultati attesi li scrive il modello a partire dalla tua richiesta: leggi nel `.md` che cosa ha controllato.
- Schede: Arduino Uno, Nano, Mega, ESP32, ESP32-S3, ESP32-C3, Raspberry Pi Pico e Pico W, oppure nessuna.
- Componenti: tutti quelli di Velxio (transistor, mosfet, diodi, regolatori, op-amp, porte logiche, 74HC595, L293D,
  A4988, relè, motori passo-passo, servo, display LCD/OLED/TFT/e-paper, sensori, tastiere…). Velxio non ha il
  motore DC semplice. Il contenuto di OLED, TFT ed e-paper non viene controllato in automatico.
- STM32 e Raspberry Pi Linux in Velxio sono a pagamento e non sono usati.
- Una simulazione riuscita non garantisce il circuito reale.
