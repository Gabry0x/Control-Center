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
   Salva e mostra solo il tentativo riuscito meglio: gli altri non restano nella cartella.
5. Salva il progetto in `Documenti\Aurora\Circuiti` (`.vlx` e un `.md` con componenti, collegamenti ed esito dei
   controlli) e apre Velxio nel browser: **Importa → scegli il file `.vlx` → Avvia**.

Il simulatore e il modello grande non girano mai insieme: Aurora ferma Velxio prima di ricaricare il modello,
oppure quando dici «chiudi il simulatore».

## Installazione (una volta sola)

Se il simulatore sta su un altro computer, salta questa parte e segui [Velxio su un secondo PC](#velxio-su-un-secondo-pc).

1. Installa [Docker Desktop](https://www.docker.com/products/docker-desktop/) (4.37 o più recente).
2. In PowerShell (scarica alcuni GB; il simulatore è visibile solo dal tuo PC):

```powershell
docker run -d --name velxio -p 127.0.0.1:3080:80 -v velxio-data:/app/data -v velxio-arduino-libs:/root/.arduino15 -v velxio-arduino-user-libs:/root/Arduino -v velxio-ccache:/var/cache/ccache -v velxio-build:/var/lib/velxio-build ghcr.io/davidmonterocrespo24/velxio:master
docker stop velxio
```

## Velxio su un secondo PC

Il simulatore può stare su un altro computer (per esempio un i5 con 8 GB e Ubuntu): così non occupa memoria sul PC di Aurora, che
non deve nemmeno scaricare il modello. I due PC si parlano con [Tailscale](https://tailscale.com/download):
nessuna porta aperta sul router e niente in chiaro in rete. Velxio non ha password, quindi non va mai esposto su
internet (non usare `tailscale funnel`).

### Sul secondo PC (Ubuntu Desktop 24.04)

Su Linux basta Docker Engine: niente Docker Desktop, niente WSL e nessun limite di memoria da impostare. I comandi si
danno nel Terminale.

1. **Docker Engine**, dal [repository ufficiale](https://docs.docker.com/engine/install/ubuntu/):

   ```bash
   sudo apt update
   sudo apt install -y ca-certificates curl
   sudo install -m 0755 -d /etc/apt/keyrings
   sudo curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
   sudo chmod a+r /etc/apt/keyrings/docker.asc
   echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu $(. /etc/os-release && echo "$VERSION_CODENAME") stable" | sudo tee /etc/apt/sources.list.d/docker.list
   sudo apt update
   sudo apt install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin
   ```

2. **Velxio** (scarica alcuni GB). Resta visibile solo da questo PC (`127.0.0.1`) e riparte da solo all'accensione:

   ```bash
   sudo docker run -d --name velxio --restart unless-stopped -p 127.0.0.1:3080:80 -v velxio-data:/app/data -v velxio-arduino-libs:/root/.arduino15 -v velxio-arduino-user-libs:/root/Arduino -v velxio-ccache:/var/cache/ccache -v velxio-build:/var/lib/velxio-build ghcr.io/davidmonterocrespo24/velxio:master
   ```

   Aprendo `http://localhost:3080` deve comparire Velxio.
3. **Tailscale.** Installalo e accedi con lo **stesso account** del PC di Aurora (`tailscale up` stampa un link):

   ```bash
   curl -fsSL https://tailscale.com/install.sh | sh
   sudo tailscale up
   sudo tailscale serve --bg 3080
   ```

   La prima volta `serve` ti dà un link per attivare i certificati HTTPS: aprilo, accetta e ripeti il comando. Il
   comando scrive l'indirizzo, tipo `https://nome-pc.nome-rete.ts.net`: lo vedono solo i tuoi dispositivi Tailscale.
   Il nome del PC e della rete finiscono nel registro pubblico dei certificati: se contengono il tuo nome, cambiali
   prima dal [pannello di Tailscale](https://login.tailscale.com/admin/machines).
4. **Niente sospensione**, altrimenti il simulatore non risponde:

   ```bash
   sudo systemctl mask sleep.target suspend.target hibernate.target hybrid-sleep.target
   ```

   Si annulla con lo stesso comando e `unmask`. Se è un portatile da tenere chiuso, in `/etc/systemd/logind.conf`
   metti `HandleLidSwitch=ignore` e riavvia.

### Sul PC di Aurora

Con Tailscale acceso, apri l'indirizzo del punto 6 nel browser: deve comparire Velxio. Poi scrivilo nel file che
l'agent legge (vale subito, senza riavviare):

```powershell
Set-Content "$env:LOCALAPPDATA\PcControlCenter\velxio.txt" "https://nome-pc.nome-rete.ts.net"
```

Qui Docker non serve più. Per tornare al simulatore locale cancella il file. Spegnere il simulatore si fa sul secondo
PC (`sudo docker stop velxio`).

## Anteprima e modifiche

Quando il circuito è pronto, l'app sul telefono ne apre l'anteprima: lo schema (tutto intero; si ingrandisce e si
trascina con le dita) e, nell'altra scheda, montaggio e lista della spesa. Tocca **Va bene**, oppure scrivi che cosa
cambiare e tocca **Cambia**; si può anche dire ad Aurora, per esempio «usa il pin 12 invece del 13». La versione di
prima resta nella cartella.

## Modificare, ritrovare, montare

- **Modifiche:** «cambia il pin del LED» vale per l'ultimo circuito fatto o aperto; «nel circuito del semaforo…» per uno
  salvato. Il circuito tiene il suo nome.
- **Libreria:** «che circuiti ho?», «apri il circuito della cucina», «rinomina il circuito della cucina in Luce». La
  ricerca guarda il nome e quello che avevi chiesto.
- **Allenatore:** «montiamolo», poi «prossimo passo», «ripeti», «passo precedente», «a che serve R1?».

Valgono per i circuiti creati da questa versione in poi: accanto a ognuno c'è un file `.progetto.json` con la richiesta e
il progetto. Quelli di prima si possono aprire e rinominare.

Sul telefono (Aurora OS → Circuiti) c'è la ricerca, la matita per rinominare e, nel circuito aperto, «Montiamolo»
(un passo alla volta con lo schema sotto) e «Cambia».

## Lo schema

Lo schema elettrico usa i simboli dei libri (resistenze a zigzag, generatori, transistor, operazionali), con i fili ad
angolo retto, i pallini sulle giunzioni e le lettere sui nodi. Sotto, nella pagina del circuito, c'è anche il disegno
«Come si collegano i pezzi», con i componenti come sono fatti, per montarli.

## Elettronica analogica: amplificatori, filtri, oscillatori, alimentatori

Questi circuiti, senza microcontrollore, li simula **ngspice** direttamente, senza Docker. Lo schema è un disegno
`.svg` che si apre nel browser (accanto ci sono la netlist `.cir` e il riepilogo `.md`).

| Famiglia | Cosa c'è | Cosa controlla | Esempio di richiesta |
| --- | --- | --- | --- |
| Amplificatori | NPN e PNP (2N2222, BC547, 2N3904, 2N3055, 2N3906, BC557, 2N2907), JFET, operazionali (LM358, TL072, LM741), altoparlante | guadagno, distorsione, banda | «un amplificatore per un altoparlante da 8 Ω, guadagno 10» |
| Filtri | resistenze, condensatori, induttanze, operazionali | guadagno e frequenze di taglio | «un passa-basso a 1 kHz» |
| Oscillatori e timer | 555, multivibratore, ponte di Wien | frequenza e tempo alto | «un 555 che oscilla a 1 kHz» |
| Alimentatori | trasformatore, ponte, diodi, zener, 7805/7809/7812, LM317, buck, boost, buck-boost | tensione e corrente | «un alimentatore 230 V → 5 V» |
| Potenza e carichi | MOSFET N e P, PWM, motore DC, relè, fotoaccoppiatore, LED, potenziometro | tensione e corrente | «un relè da 5 V pilotato da un transistor» |

Con scheda (Arduino, ESP32, Pico) resta Velxio: logica digitale, sensori, display, servo e motori passo-passo.

**Non ancora coperto:** radio e alte frequenze, SCR e triac, IGBT, quarzi, amplificatori integrati specifici
(per esempio LM386), caricabatterie, trifase e motori brushless, analisi di rumore e temperatura, disegno del
circuito stampato. I modelli dei componenti sono semplificati: la simulazione dice se l'idea funziona, non le
prestazioni esatte del circuito vero.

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

- Il secondo PC è provato solo con un simulatore finto: la configurazione vera (Ubuntu, Tailscale) no.
- Provato con l'interfaccia di Velxio avviata dai sorgenti e Arduino Uno; **non ancora con l'immagine Docker**, né con
  ESP32 e Pico, né con il modello vero sul PC.
- I risultati attesi li scrive il modello a partire dalla tua richiesta: leggi nel `.md` che cosa ha controllato.
- Schede: Arduino Uno, Nano, Mega, ESP32, ESP32-S3, ESP32-C3, Raspberry Pi Pico e Pico W, oppure nessuna.
- Componenti: tutti quelli di Velxio (transistor, mosfet, diodi, regolatori, op-amp, porte logiche, 74HC595, L293D,
  A4988, relè, motori passo-passo, servo, display LCD/OLED/TFT/e-paper, sensori, tastiere…). Velxio non ha il
  motore DC semplice. Il contenuto di OLED, TFT ed e-paper non viene controllato in automatico.
- STM32 e Raspberry Pi Linux in Velxio sono a pagamento e non sono usati.
- Una simulazione riuscita non garantisce il circuito reale.
