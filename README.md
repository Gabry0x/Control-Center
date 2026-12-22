<div align="center">

# PC Control Center

**Controlla, monitora e automatizza il tuo PC Windows dal telefono o dal tablet Android.**

Dashboard a widget · mixer SteelSeries Sonar · Spotify · casa smart · assistente Aurora con Gemini ·
aggiornamenti automatici · tutto in rete locale, senza cloud obbligatorio.

![Android 8+](https://img.shields.io/badge/Android-8.0%2B-3DDC84?logo=android&logoColor=white)
![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4?logo=windows&logoColor=white)
![Kotlin](https://img.shields.io/badge/Kotlin-Jetpack%20Compose-7F52FF?logo=kotlin&logoColor=white)
![.NET 8](https://img.shields.io/badge/.NET-8-512BD4?logo=dotnet&logoColor=white)
![Licenza MIT](https://img.shields.io/badge/licenza-MIT-informational)

<img src="docs/images/home-hero.png" alt="Home su tablet: mappa in rilievo, orologio, widget di Aurora, CPU, GPU e RAM" width="100%">

<sub>Immagini ricostruite dalle anteprime di Claude Design della UI, con dati di esempio.</sub>

</div>

---

## Indice

- [Cos'è](#cosè)
- [Funzioni](#funzioni)
  - [Home modulare a widget](#home-modulare-a-widget)
  - [Stile e mappa del paese](#stile-e-mappa-del-paese)
  - [Audio: Sonar, mixer ed equalizzatore](#audio-sonar-mixer-ed-equalizzatore)
  - [Spotify, app, sistema e hardware](#spotify-app-sistema-e-hardware)
  - [Casa smart e sincronizzazione account](#casa-smart-e-sincronizzazione-account)
  - [Aurora, l'assistente con Gemini](#aurora-lassistente-con-gemini)
  - [Aurora OS: comandi, ambienti, file, documenti, memoria, progetti](#aurora-os-comandi-ambienti-file-documenti-memoria-progetti)
  - [Pulsanti, macro, plugin e AI](#pulsanti-macro-plugin-e-ai)
  - [Aggiornamenti automatici](#aggiornamenti-automatici)
- [Installazione](#installazione)
- [Configurazione](#configurazione)
- [Sicurezza e privacy](#sicurezza-e-privacy)
- [Come funziona](#come-funziona)
- [Sviluppo e build locale](#sviluppo-e-build-locale)
- [Rilasci e firma dell'APK](#rilasci-e-firma-dellapk)
- [Struttura del repository](#struttura-del-repository)
- [Stato e limiti noti](#stato-e-limiti-noti)
- [Documentazione](#documentazione)

## Cos'è

PC Control Center è composto da due parti che parlano tra loro **solo in rete locale**:

| | Cosa fa | Tecnologia |
|---|---|---|
| **Agent Windows** | Gira in background sul PC con un'icona nella tray. Esegue le azioni (avviare app, volume, Sonar, Spotify, luci…) e legge sensori e stato. | .NET 8, Minimal API + WebSocket, TLS self-signed |
| **App Android** | Telefono o tablet diventa un pannello di controllo: dashboard a widget, pulsanti, macro, casa smart, Aurora. | Kotlin, Jetpack Compose, Material 3 |

Il collegamento si fa una volta sola con un **QR code** mostrato dal PC. Da quel momento l'app parla con l'agent
via HTTPS con certificato pinnato.

## Funzioni

### Home modulare a widget

La Home dell'app è una griglia che costruisci tu: aggiungi, sposti, ridimensioni e rimuovi i widget, e il layout si
adatta da solo alla larghezza dello schermo (4, 6, 8 o 12 colonne, con un layout salvato per ogni dimensione).

<img src="docs/images/home-widgets.png" alt="Tutti i widget della Home su tablet, griglia da 12 colonne" width="100%">

<sub>Tutti i widget della Home su tablet (griglia da 12 colonne). In <i>Personalizza</i> ogni widget ha la maniglia per
trascinarlo, le impostazioni, la rimozione e i bordi per ridimensionarlo; <i>Aggiungi widget</i> apre la libreria.</sub>

Widget disponibili:

| Categoria | Widget |
|---|---|
| Sistema | CPU, GPU, RAM, Disco, Archiviazione, Temperatura CPU/GPU, Temperature PC e Ventole (LibreHardwareMonitor), Rete (download/upload), Info sistema, Processi più pesanti, Applicazioni attive |
| Controllo | Controlli rapidi (blocca, sospendi, riavvia, spegni), Scorciatoie (app, audio, sistema, macro) |
| Audio e musica | Spotify, SteelSeries Sonar, Equalizzatore (APO) |
| Casa | Casa smart (luci e prese), Telecomando (tasti Broadlink IR/RF) |
| Luogo e ora | Mappa in rilievo 3D, Orologio |
| Assistente | Aurora (Gemini, voce sul telefono) |

I widget non scorrono al loro interno: se il contenuto non entra, il widget viene impaginato più largo e
rimpicciolito (fino al 55%) mantenendo le proporzioni. Alcuni widget hanno opzioni, come il grafico *sparkline*
per CPU, GPU e RAM.

### Stile e mappa del paese

Tema scuro con la stessa luce di Aurora su ogni scheda (bordo colorato, velo di luce lento, icona e titolo in Chakra
Petch), indicatori ad arco per CPU, GPU e RAM, barra a gradiente per le temperature, barra in alto con orologio e
**meteo** (Open-Meteo, gratis e senza account) ed effetti animati disattivabili.

<p align="center"><img src="docs/images/map-3d.png" alt="Widget mappa: il paese in rilievo 3D con lo spillo sulla posizione" width="70%"></p>

La **mappa in rilievo 3D** mostra il paese in cui ti trovi come un blocco inclinato, con la sua sagoma vera (dati
Natural Earth inclusi nell'app, funziona offline) e uno spillo sulla tua posizione:

- posizione approssimata dal telefono (rete, *fused* o GPS a bassa precisione), salvata per 30 minuti;
- senza permesso o senza segnale stima il paese da rete mobile, SIM o fuso orario (*Paese stimato*);
- puoi anche scegliere il paese a mano e tornare all'automatico quando vuoi.

### Audio: Sonar, mixer ed equalizzatore

- **SteelSeries Sonar**: volume e mute di Master, Gioco, Chat, Media, Aux e Microfono, preset EQ per canale. Ogni
  canale ha un **VU meter a LED** con picco trattenuto e un *wave meter* con i livelli reali letti da Windows (circa
  12 volte al secondo, solo mentre il widget è a schermo; nessun audio viene catturato).
- **Volume di Windows**: master, per dispositivo e per applicazione; cambio del dispositivo predefinito.
- **Equalizzatore a 10 bande** tramite [Equalizer APO](https://sourceforge.net/projects/equalizerapo/), con preset.

### Spotify, app, sistema e hardware

- **Spotify**: brano, artista, copertina, avanzamento, play/pausa, avanti/indietro, shuffle, repeat e volume, senza
  account sviluppatore (usa i controlli multimediali di Windows).
- **Applicazioni**: avvia, chiudi e riavvia app per nome (Steam, Discord, Chrome, VS Code, OBS… e tutto ciò che è nel
  menu Start), con alias personalizzati.
- **Sistema**: blocca, sospendi, disconnetti, riavvia, spegni (le azioni critiche chiedono sempre conferma).
- **Hardware**: utilizzo e temperature di CPU/GPU, RAM, dischi, rete. Per le temperature serve
  [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) avviato; se un dato non c'è,
  l'app dice perché invece di inventare valori.
- **Web, file e Git**: apri siti e cartelle, stato/commit/branch/push di un repository (push solo se abilitato e con
  conferma).
- **WhatsApp**: invio di messaggi ai contatti della tua rubrica in *Moduli → WhatsApp* (chiede sempre conferma).

### Casa smart e sincronizzazione account

Il PC comanda luci, prese e telecomandi **in rete locale**, aprendo una connessione solo quando serve (nessun polling).

| Marca | Cosa puoi fare | Cosa serve |
|---|---|---|
| **Smart Life / Tuya** | accensione, luminosità, colore, bianchi; prese | collegare l'account con lo *User Code* e un QR (le local key si leggono da sole) |
| **TP-Link Tapo** | prese P1xx, lampadine e strisce L5xx/L9xx: accensione, luminosità, colore, bianco 2500-6500 K | account TP-Link (lo stesso dell'app Tapo) |
| **Magic Home / Surplife** | accensione, colore, luminosità, bianco caldo/freddo (solo modelli Wi-Fi) | niente, vengono trovate in rete |
| **Broadlink** (RM mini 3, RM pro, RM4) | telecomandi IR e RF: impara i tasti e inviali | dispositivo non bloccato nell'app Broadlink |

**Tocca *Aggiungi dispositivi*** e scegli l'app che usi (o "Non lo so: cerca tutto"): una procedura guidata collega
l'account o cerca in rete, poi il PC aggiunge i dispositivi con i nomi che hanno nelle app originali. *Aggiorna* rilegge
account e rete quando ne compri uno nuovo o cambia un indirizzo. Le azioni funzionano da pulsanti, macro, widget e AI
(“spegni tutte le luci”, per nome o per stanza). Password e token restano sul PC, cifrati con DPAPI.

Si gestisce da **Impostazioni → Casa smart**; nella Home ci sono i widget *Casa smart* e *Telecomando*.

### Aurora, l'assistente con Gemini

Aurora è l'assistente che esegue le azioni sul PC e ti risponde a voce. Chiedile di aprire app, cercare sul web,
gestire musica e volume, scrivere su WhatsApp o comandare la casa smart.

<img src="docs/images/aurora-states.png" alt="Schermata di Aurora sul telefono: in attesa, ti ascolto, sto elaborando, sto parlando" width="100%">

<sub>La sua aura gira e reagisce alla voce, con un colore per ogni stato: in attesa, ti ascolto, sto elaborando, sto parlando.</sub>

<table>
<tr>
<td width="50%" valign="top"><img src="docs/images/aurora-tablet.png" alt="Aurora su tablet: aura a sinistra, risposta a destra"></td>
<td width="50%" valign="top"><img src="docs/images/aurora-widget.png" alt="Widget di Aurora nella Home, su telefono e tablet"></td>
</tr>
<tr>
<td align="center"><sub>Su tablet e finestre larghe l'aura sta a sinistra e la conversazione a destra</sub></td>
<td align="center"><sub>Il widget di Aurora nella Home: il microfono parla subito, i suggerimenti mandano la richiesta</sub></td>
</tr>
</table>

- **"Aurora, svegliati"**: il telefono aspetta la frase e poi ascolta la richiesta, anche con l'app in background
  (notifica fissa "Aurora ti ascolta", con il tasto Disattiva). Puoi dire tutto insieme: "Aurora svegliati, accendi
  la luce". Quando Aurora ti fa una domanda, ascolta da sola la risposta. L'attesa usa **solo il riconoscimento vocale sul telefono**:
  quello che dici prima di "svegliati" non va a nessun server e non viene salvato (serve l'italiano offline, vedi il
  CHANGELOG 2.11.0).
- L'AI è l'**API ufficiale Gemini** con una **chiave gratuita** di Google AI Studio
  ([aistudio.google.com/apikey](https://aistudio.google.com/apikey)), da inserire in *Impostazioni → Aurora → Cervello* (anche dall'ingranaggio di Aurora).
  Modello predefinito `gemini-flash-latest`, con modelli di riserva quando finisce il limite gratuito.
- **Riserva** quando Gemini è esaurito: OpenAI con la tua chiave, oppure
  [FreeLLMAPI](https://github.com/tashfeenahmed/freellmapi) installato sul PC. FreeLLMAPI può anche essere il motore
  principale, come qualsiasi endpoint compatibile OpenAI (LM Studio, Ollama, OpenRouter…).
- **Leggero sul PC**: nessun modello vocale o AI caricato nell'agent. Riconoscimento vocale e voce sono quelli del
  telefono.
- Le azioni rischiose chiedono conferma e ogni azione finisce nel registro con origine `ai`.
- Widget *Aurora* nella Home e gruppo *Aurora* nelle Impostazioni.
- **Gmail e Google Calendar** senza schermate dedicate: colleghi l'account in *Impostazioni → Account e collegamenti → Google* e poi
  chiedi ad Aurora "leggimi le email di oggi", "cosa mi ha scritto il professore?", "cosa ho domani?", "quando sono
  libero questa settimana?". Il client OAuth è il tuo (Google Cloud Console): guida in
  [documentation/GOOGLE.md](documentation/GOOGLE.md).

- **ChatGPT come primo modello** con il tuo abbonamento (anche Free o Go): Aurora chiede prima a ChatGPT, poi a
  Gemini e poi a FreeLLMAPI quando il piano arriva al limite; con dati sensibili chiede conferma prima di cambiare
  servizio. Login dall'app, nel browser del PC: guida in [documentation/CHATGPT.md](documentation/CHATGPT.md).
  Usa lo stesso accesso di Codex, che non è un'integrazione ufficiale per altre app: OpenAI potrebbe bloccarlo.

> [!WARNING]
> I proxy che trasformano l'abbonamento Google AI Pro in una API (login di Gemini CLI) non sono supportati: i termini
> di Gemini CLI lo vietano e l'account rischia la sospensione. Usa la chiave gratuita di AI Studio.

**Annulla e schermo.** Dicendo «annulla» Aurora rimette com'era l'ultima cosa che ha fatto (volume, luci, prese,
finestre, app, promemoria, file). Con «cos'è questo errore?» guarda il monitor in uso e risponde con il modello sul PC;
«…chiedilo a Gemini» manda la foto a Gemini solo dopo il tuo sì. Serve un modello che legge le immagini
(Gemma 3 4B o Qwen4, vedi [Aurora OS](documentation/AURORA-OS.md)).

### Aurora OS: comandi, ambienti, file, documenti, memoria, progetti

Una scheda dell'app con sei moduli, che si usano anche parlando con Aurora
([guida passo passo all'installazione](documentation/AURORA-OS.md)):

<img src="docs/images/aurora-os-1.png" alt="Aurora OS: i sei moduli, Ambienti, ricerca file e analisi di un documento" width="100%">
<img src="docs/images/aurora-os-2.png" alt="Aurora OS: memoria, progetti, foto per significato e attivazione di un ambiente" width="100%">

<sub>In ordine: la scheda Aurora OS, Ambienti, File, Documenti, Memoria, Progetti, foto per significato e il risultato
vero di un ambiente, passo per passo. Dati di esempio.</sub>

- **Comandi**: «apri Discord e Spotify», «chiudi tutto quello che riguarda il gaming»: il comando diventa un piano di
  azioni vere, mostrato prima di partire. Sul PC anche con **Ctrl+Alt+Spazio**.
- **Ambienti**: un tocco (o «attiva l'ambiente Lavoro») apre le app giuste e mette le finestre sul loro monitor.
- **File**: ricerca nelle sole cartelle autorizzate, per nome, contenuto e, con EmbeddingGemma 2 locale, per
  significato; rinomina, sposta, copia e Cestino spenti finché non li accendi, sempre con conferma.
- **Documenti**: riassunti, dati, scadenze e domande su PDF, Word, Excel con Gemma 3 4B (o Qwen4 35B Compact con Strata) sul PC; l'AI online solo se lo
  chiedi, una volta per volta. Crea anche documenti Word, PDF e Markdown.
- **Memoria**: le note di Aurora (su Drive se vuoi) per area, con collegamenti e revisione di quello che ha imparato.
- **Progetti**: attività, scadenze e priorità; Aurora chiede sempre prima di cambiare, propone le attività trovate in
  un documento e ricorda le scadenze nel buongiorno.

### Pulsanti, macro, plugin e AI

- **Pulsanti e macro senza programmare**: ogni pulsante è un'azione descritta in JSON; le macro concatenano più
  azioni con pause.
- **Plugin con permessi**: i moduli dichiarano le azioni che offrono e i permessi che usano; i plugin dichiarativi
  combinano azioni esistenti senza eseguire codice di terzi.
- **Assistente AI nell'app** (*Impostazioni → Aurora → Cervello → avanzate → Chat AI dell'app*): OpenAI, Anthropic, Gemini o Ollama locale. Modalità disabilitato,
  solo analisi, conferma ogni modifica, esecuzione delle sole azioni sicure. Può anche creare sezioni, pulsanti e
  macro per te, con anteprima.

### Aggiornamenti automatici

L'agent controlla le **release GitHub** all'avvio e ogni 6 ore e scarica installer e APK in
`%LOCALAPPDATA%\PcControlCenter\updates`.

- **Agent**: notifica nella tray → clic → conferma amministratore; l'agent si riavvia da solo e le impostazioni
  restano.
- **App**: all'avvio, se il PC ha una versione più nuova, chiede di aggiornare e scarica l'APK direttamente dal PC
  (Android chiede di confermare l'installazione). Anche da *Impostazioni → Aggiornamenti*.
- Il repository è privato: l'agent usa il login GitHub già salvato da git sul PC (Git Credential Manager) oppure un
  token impostato dalla tray (*GitHub token for updates…*, token fine-grained con permesso *Contents: read-only*).

## Installazione

### 1. PC (Windows 10/11 x64)

1. Dalla pagina [Releases](../../releases) scarica `PcControlCenter-Agent-Setup-x.y.z.exe` e installalo.
   (In alternativa c'è il pacchetto zip, o la pre-release **latest** con l'ultima build di `main`.)
2. All'avvio compare l'icona nella tray. L'agent parte da solo a ogni accesso.
3. Se Windows lo chiede, consenti l'accesso solo alle **reti private**.

Per sviluppo, dalla cartella del repository:

```powershell
scripts\install-agent.ps1 -Firewall      # PowerShell da amministratore per le regole firewall
```

`-Firewall` apre solo sulle reti private TCP 5287 (API), UDP 5288 (ricerca del PC) e UDP 6666/6667/7000 (ricerca
dispositivi Tuya).

### 2. Telefono o tablet (Android 8.0+)

1. Scarica `PcControlCenter-x.y.z.apk` dalla stessa release e installalo (consenti l'installazione da origini
   sconosciute se richiesto).
2. Sul PC fai **doppio clic sull'icona nella tray**: compare il QR code di pairing.
3. Inquadra il QR con la fotocamera, oppure in app *Impostazioni → Account e collegamenti → Collega un altro PC* (codice di 6 cifre valido 10 minuti).

### 3. Componenti opzionali

| Componente | A cosa serve |
|---|---|
| [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) | temperature, frequenze e ventole |
| [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) | equalizzatore a 10 bande |
| SteelSeries GG con Sonar | mixer Sonar e VU meter |
| Chiave [Google AI Studio](https://aistudio.google.com/apikey) | Aurora con Gemini (gratis) |
| Client OAuth "App desktop" su [Google Cloud Console](https://console.cloud.google.com/) | Aurora con Gmail e Calendar ([guida](documentation/GOOGLE.md)) |
| Progetto [Firebase](https://console.firebase.google.com/) (gratis) | notifiche sul telefono ad app chiusa ([guida](documentation/NOTIFICHE.md)) |
| [Ollama](https://ollama.com/download) con `gemma3:4b` e `embeddinggemma-2:270m` | Aurora OS: documenti letti sul PC e ricerca per significato ([guida passo passo](documentation/AURORA-OS.md)) |

## Configurazione

<img src="docs/images/settings.png" alt="Impostazioni su tablet: elenco a sinistra, Account e collegamenti a destra" width="100%">

<sub>Le Impostazioni su tablet: una pagina sola con la ricerca, a destra <i>Account e collegamenti</i>.</sub>

| Dove | Cosa |
|---|---|
| Home → **Personalizza** | aggiungi, sposta, ridimensiona e rimuovi widget |
| Impostazioni (cerca in alto) | tutto in una pagina: *Collegamenti*, *Aurora*, *App*, *Strumenti*; le scelte tecniche sono sotto *Mostra le impostazioni avanzate*, le modifiche si salvano da sole |
| Impostazioni → **Account e collegamenti** | PC, ChatGPT ([guida](documentation/CHATGPT.md)), Google (Gmail e Calendar), Spotify, Smart Life, Tapo, accesso da fuori casa con Tailscale ([guida](documentation/FUORI-CASA.md)): stato di ognuno e collegamento |
| Impostazioni → Aurora → **Cervello** | ordine dei motori (ChatGPT, Gemini, riserva FreeLLMAPI o OpenAI), chiavi, stile di risposta, dati sensibili; in *avanzate* modelli, ragionamento, tempi e la chat AI dell'app |
| Impostazioni → Aurora → **Voce e ascolto**, **Cosa può fare**, **Memoria** | voce e risposte ad alta voce, «Aurora, svegliati», permessi sul PC, cartella degli appunti |
| Impostazioni → Strumenti → **Casa smart** | *Aggiungi dispositivi* (procedura guidata), *Aggiorna*, dispositivi per stanza, apprendimento tasti |
| Impostazioni → App → **Notifiche** | promemoria, briefing, ricerche, email e appuntamenti sul telefono anche ad app chiusa, con Firebase gratis del tuo progetto ([guida](documentation/NOTIFICHE.md)) |
| Impostazioni → App → **Aggiornamenti** | controllo e installazione della nuova versione |
| Moduli → **WhatsApp** → contacts | rubrica, es. `{"Marco": "+39 333 1234567"}` |
| Tray dell'agent | QR di pairing, accesso da fuori casa, token GitHub per gli aggiornamenti, uscita |

## Sicurezza e privacy

- **Solo rete locale**: le richieste da IP pubblici sono rifiutate; firewall solo sul profilo *Privato*.
- **Fuori casa solo via Tailscale** (se lo accendi): sono accettati solo gli indirizzi della tua rete Tailscale,
  nessuna porta aperta sul router. Vedi [documentation/FUORI-CASA.md](documentation/FUORI-CASA.md).
- **TLS** con certificato self-signed generato sul PC e **pinnato** dall'app al pairing.
- **Pairing** con codice monouso di 6 cifre (10 minuti, blocco dopo 5 errori); token per dispositivo, revocabile.
- **Nessuna shell**: solo azioni tipizzate e validate; i file eseguibili non si possono aprire.
- **Conferme**: spegnimento, riavvio, sleep, logoff e push sempre; le azioni sensibili richieste da AI o automazioni
  chiedono conferma.
- **Notifiche cifrate**: passano da Firebase ma sono cifrate (AES-256-GCM) con una chiave di ogni telefono che
  conosce solo il PC; Google vede solo testo illeggibile.
- **Segreti**: sul telefono nell'Android Keystore (AES-256-GCM); sul PC cifrati con DPAPI. Mai nel repository, nei
  log o negli export.

Dettagli in [documentation/SECURITY.md](documentation/SECURITY.md).

## Come funziona

```mermaid
flowchart LR
    subgraph Phone["App Android"]
        UI["Home a widget<br/>pulsanti, macro, Aurora"] --> Core["core<br/>Action Engine client"]
    end
    subgraph PC["Agent Windows"]
        API["API REST + WebSocket"] --> Engine["Action Engine<br/>permessi, conferme, audit"]
        Engine --> Mods["Moduli<br/>app, audio, Sonar, Spotify,<br/>hardware, Git, casa smart"]
    end
    Core -- "HTTPS + certificato pinnato<br/>(solo LAN)" --> API
    Mods -- "LAN" --> Devices["Luci, prese,<br/>telecomandi"]
    Engine -. "solo Aurora" .-> Gemini["API Gemini"]
    PC -. "aggiornamenti" .-> GH["GitHub Releases"]
```

Ogni pulsante, macro, comando AI o plugin produce una **ActionDefinition** (dati, non codice):

```json
{ "id": "discord_launcher", "type": "application.launch", "name": "Discord", "icon": "discord",
  "parameters": { "application": "discord" } }
```

L'**Action Engine** la valida contro il descriptor registrato dal modulo, controlla permessi e policy AI, chiede
conferma se serve, la esegue e la registra. L'interfaccia e i tool dell'AI sono generati dai descriptor: un nuovo
modulo aggiunge azioni senza ricompilare l'app. Elenco completo in [documentation/MODULES.md](documentation/MODULES.md).

## Sviluppo e build locale

Requisiti: **.NET 8 SDK** per l'agent; **JDK 17** e **Android SDK** (API 35) per l'app.

### Test

```bash
scripts/test-all.sh          # test agent + core Android (non serve l'Android SDK)
```

### Agent Windows

```powershell
cd windows-agent
dotnet test                                                     # test
dotnet run --project src/PcControlCenter.Agent                  # avvio in sviluppo

# Build completa con tray e controlli multimediali (come la CI):
dotnet publish src/PcControlCenter.Agent -c Release -r win-x64 --self-contained true `
  -p:WindowsDesktop=true -p:PublishSingleFile=true -o ..\publish\agent
```

> [!IMPORTANT]
> Senza `-p:WindowsDesktop=true` l'agent viene compilato senza icona nella tray e senza Spotify/SMTC: va bene per i
> test (anche su Linux, con i soli moduli multipiattaforma), non per l'uso reale.

L'installer viene creato con Inno Setup da `scripts/installer`.

### App Android

```bash
cd android
./gradlew :core:test                 # logica, senza Android SDK
./gradlew :app:assembleDebug         # APK in app/build/outputs/apk/debug/
./gradlew :app:installDebug          # installa sul dispositivo collegato
./gradlew -p ui-tests test           # test UI della dashboard (Compose Desktop) + screenshot in ui-tests/build/shots
```

Su Windows usa `gradlew.bat`. Le immagini di questo README (`docs/images/`) vengono dalle anteprime della UI fatte con
Claude Design, con dati di esempio. Le schermate dei test UI restano utili per controllare le regressioni:
**Actions → README screenshots → Run workflow** le rigenera e le salva in `docs/screenshots/` senza usare lo spazio
degli artifact.

### Prima pubblicazione su GitHub

`scripts/setup-github.sh` (o `.ps1`): login OAuth con GitHub CLI, creazione del repository e primo push solo dopo
conferma.

## Rilasci e firma dell'APK

- Ogni push su `main` aggiorna la pre-release **latest** (APK debug + agent zip).
- Una release versionata parte da un tag `vX.Y.Z` (si può creare dalla pagina *Releases → Draft a new release*, target
  `main`): il workflow `release.yml` compila installer, zip dell'agent e APK firmato e usa le note del
  [CHANGELOG](CHANGELOG.md).

> [!IMPORTANT]
> **Firma**: Android installa un aggiornamento solo se l'APK è firmato con la **stessa chiave**. Crea un keystore una
> volta e aggiungi in *Settings → Secrets and variables → Actions* questi quattro secret:
> `ANDROID_KEYSTORE_BASE64` (il file `.jks` in base64), `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`,
> `ANDROID_KEY_PASSWORD`. Senza, ogni build è firmata con una chiave di debug diversa e per aggiornare bisogna
> disinstallare l'app (perdendo le impostazioni).
>
> ```bash
> keytool -genkeypair -v -keystore release.jks -alias pcc -keyalg RSA -keysize 2048 -validity 10000
> base64 -w0 release.jks > release.jks.b64     # contenuto per ANDROID_KEYSTORE_BASE64
> ```

> [!NOTE]
> Le CI caricano APK e agent come artifact di GitHub Actions. Se lo spazio artifact dell'account è pieno i job
> falliscono all'ultimo passo anche con il codice corretto: elimina i vecchi artifact dalle singole esecuzioni
> nella scheda *Actions* (sezione *Artifacts* in fondo alla pagina dell'esecuzione).

## Struttura del repository

```
android/          App Android: :core (logica JVM, testata) + :app (UI Compose) + ui-tests (test UI desktop)
windows-agent/    Agent .NET 8: Core (Action Engine), Plugins (moduli), Platform.Windows, Agent (API, tray)
shared/           Contratti JSON Schema, protocollo REST/WebSocket, esempi di workspace e plugin
documentation/    Architettura, roadmap e stato, moduli, plugin, sicurezza, test
scripts/          Installazione agent, setup GitHub, test, installer Inno Setup
docs/             Immagini e screenshot del README
.github/workflows CI (test + build), Release (APK + installer), README screenshots
```

## Stato e limiti noti

[documentation/ROADMAP.md](documentation/ROADMAP.md) indica per ogni funzione se è testata automaticamente, da
verificare su hardware reale, parziale o non realizzabile con API documentate. In breve:

- **Casa smart**: i protocolli sono testati su dispositivi simulati; la prima prova sui dispositivi reali potrebbe
  richiedere aggiustamenti. I vecchi firmware Tapo *securePassthrough* non sono supportati.
- **Sonar**: usa l'API locale non documentata di SteelSeries GG; un aggiornamento di GG può cambiarla (in quel caso
  si torna ai controlli di volume di Windows). ChatMix hardware ed EQ interno di Sonar non sono supportati.
- **Spotify**: la playlist corrente richiederebbe la Spotify Web API, non implementata.

## Documentazione

[Aurora OS: guida all'installazione](documentation/AURORA-OS.md) · [Architettura](documentation/ARCHITECTURE.md) · [Moduli e azioni](documentation/MODULES.md) ·
[Plugin](documentation/PLUGINS.md) · [Fuori casa](documentation/FUORI-CASA.md) · [Notifiche](documentation/NOTIFICHE.md) · [Obsidian](documentation/OBSIDIAN.md) · [Sicurezza](documentation/SECURITY.md) · [API](shared/Protocol/api.md) ·
[Test](documentation/TESTING.md) · [Roadmap](documentation/ROADMAP.md) · [Changelog](CHANGELOG.md)

## Licenza

[MIT](LICENSE)
