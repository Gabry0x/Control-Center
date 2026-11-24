# Changelog

Formato [Keep a Changelog](https://keepachangelog.com/it/1.1.0/), versionamento [SemVer](https://semver.org/lang/it/).

## [Unreleased]

## [2.2.6] - 2026-11-25
### Fixed
- Corretto lo streaming JARVIS verso endpoint AI HTTP/1.1, incluso FreeLLMAPI locale.
- Le frasi di risveglio sono accettate anche con confidenza bassa; stop e standby mantengono la soglia precedente.

## [2.2.5] - 2026-11-25
### Added
- Apertura automatica facoltativa della chat JARVIS sul tablet al riconoscimento della wake word sul PC, con notifica permanente e permesso overlay. L'apertura dipende dalle restrizioni Android e dalla connessione al PC.
- La frase «Jarvis sveglia» attiva l'ascolto vocale sul PC.

### Fixed
- Eliminato il doppio avvio del riconoscitore della wake word all'avvio dell'agent.

## [2.2.4] - 2026-11-24
### Added
- Sintesi vocale locale Kokoro con voce italiana maschile Nicola, selezionabile nelle impostazioni JARVIS; il modello ONNX va installato separatamente.

## [2.2.3] - 2026-11-24
### Added
- Voce neurale locale Piper con modello italiano Riccardo installabile separatamente, selezionabile nelle impostazioni JARVIS.

### Fixed
- Le librerie native Whisper sono incluse nel pacchetto desktop, anche quando si usa il solo eseguibile.
- Gli errori della sessione vocale rimangono visibili nello stato JARVIS; le risposte usano il provider vocale scelto.

## [2.2.2] - 2026-11-24
### Added
- Sintesi vocale neurale Azure opzionale con credenziali protette DPAPI, streaming audio, velocità configurabile e fallback locale Windows.
- Impostazioni JARVIS per risorse, personalità e voce; diagnostica live nell'app Android.
- Benchmark basato su stati e metriche realmente osservati; le latenze non misurate sono indicate come non disponibili.

### Changed
- JARVIS usa il percorso LLM in streaming quando supportato e mantiene Whisper in memoria per un intervallo inattivo configurabile.
- Voce e diagnostica condividono un ciclo di vita coerente; stop, retry e metriche di richiesta/fase sono gestiti separatamente.

### Fixed
- Corretto un errore di compilazione nel file delle ottimizzazioni JARVIS che bloccava i test e la release.

## [2.1.0] - 2026-11-24
### Added
- JARVIS voce (agent desktop): wake word locale "Jarvis, wake up" (motore italiano offline di Windows), ascolto con rilevamento del silenzio, trascrizione con Whisper locale (modello scaricato al primo uso), risposta parlata con le voci italiane di Windows frase per frase, "Jarvis, stop" e "torna in standby", interruzione immediata. Funziona con l'agent in background.
- Schermata JARVIS nell'app: sfera animata nei 6 stati (standby, ascolto, elaborazione, esecuzione, parla, errore), conversazione, azione in corso, microfono (ascolta sul PC), stop, richieste scritte.
- Impostazioni JARVIS dall'app (FreeLLMAPI: indirizzo, modello, riserve, chiave cifrata sul PC, prova connessione; voce: wake word, voce, volume, modello Whisper, tempi) e conferme delle azioni rischiose ovunque nell'app.
- Card JARVIS nella Home con lo stato in tempo reale.

### Requisiti
- Microsoft Visual C++ Redistributable x64 (per Whisper) e accesso al microfono consentito alle app desktop.

## [2.0.0] - 2026-11-24
### Added
- JARVIS (fase 1, agent): assistente che ragiona con un modello AI compatibile OpenAI (FreeLLMAPI su `http://localhost:3001/v1` di default, modelli `auto` → `auto:fast`) ed esegue davvero le operazioni sul PC tramite il motore azioni (fonte AI: permessi, audit, conferme).
- Tool calling con catene di più passaggi, contesto della conversazione in memoria, preferenze ricordate su richiesta (cancellabili), protezione da prompt injection (contenuti web/PC trattati come dati).
- Conferme delle azioni rischiose solo dal telefono (scadono dopo 2 minuti).
- Nuovi strumenti: `web.search` (Google, YouTube, Bing, DuckDuckGo, GitHub, anche in Chrome/Edge/Firefox, con risultati numerati), `web.open` con scelta del browser, `window.list` e `window.manage`.
- API `/api/v1/jarvis` (domanda, stato, cronologia, stop, conferme, impostazioni con chiave cifrata DPAPI, test della connessione) ed eventi `jarvis` in tempo reale.

## [1.3.1] - 2026-11-24
### Fixed
- Spotify: pausa, shuffle, repeat, posizione e volume non tornano più indietro dopo un comando. Il valore impostato resta finché il PC o Spotify lo confermano (massimo 4 s).
- Spotify collegato: la posizione nel brano arriva dalla Web API (Windows riportava quella vecchia dopo uno spostamento); volume aggiornato ogni 2 s.

### Changed
- Schermo intero: la barra di navigazione di Android è nascosta (riappare con uno swipe dal bordo).

## [1.3.0] - 2026-11-24
### Added
- Collegamento a Spotify (Web API, login PKCE): il cursore del volume è quello dell'app Spotify e lo spostamento nel brano funziona sempre. Senza collegamento resta il volume del mixer di Windows, indicato come tale.
- Icone reali delle applicazioni estratte dal PC (azione `application.icon`): Applicazioni attive, intestazione Spotify, pulsanti delle Sezioni che aprono un'app.
- Effetti neon: alone su anelli, grafici e cursori; bagliore e bordo viola→ciano sulle card Spotify e AI.

### Changed
- Cursori in stile neon: barra sottile viola→ciano per Spotify, fader verticali per il mixer Sonar.
- Layout orizzontale e tablet: card piccole su righe di uguale altezza (CPU, RAM, GPU e Disco su una riga), griglia a incastro su 2 colonne, barra di navigazione laterale, più colonne nelle Sezioni.

## [1.2.0] - 2026-11-24
### Added
- Widget SteelSeries Sonar: volume e mute di Master, Gioco, Chat, Media, Aux e Microfono, preset EQ di Gioco e Mic (API locale di SteelSeries GG; senza GG si usano i dispositivi Windows di Sonar).
- Spotify: cursore del volume e barra di avanzamento trascinabile (quando Spotify accetta lo spostamento).
- Impostazioni AI: "Load available models" elenca i modelli disponibili per la chiave del provider.
- Home in italiano allineata al design: header "Connesso · PC", scorciatoie Applicazioni/Audio/Sistema/Macro, card AI compatta.
- Card CPU e GPU con temperatura e modello.

### Changed
- Palette nero × viola × ciano centralizzata nel tema, con test automatici sul contrasto.
- Barra di navigazione: Home, Sezioni, Plugin, Impostazioni.
- Modello Gemini predefinito `gemini-3.8-flash` (il vecchio `gemini-2.5-flash` viene aggiornato).

### Fixed
- Testi neri e illeggibili in dark mode.
- I pulsanti delle Sezioni mostravano il JSON dell'azione: ora un popup di successo o errore.

## [1.1.0] - 2026-11-24
### Added
- Nuova Home: tema scuro con accenti viola/blu/ciano, card con anello e grafico in tempo reale per CPU, GPU, RAM e disco.
- Widget Spotify (espanso e compatto): copertina, titolo, artista, avanzamento, play/pausa, precedente/successivo, shuffle, repeat.
- Widget rete, app attive, controlli rapidi (blocca, sospendi, riavvia, spegni), equalizzatore, assistente AI.
- Personalizzazione della Home: mostra/nascondi, riordina, dimensione per widget, nascondi grafici e temperature; salvata automaticamente.
- Agent: evento `media` sul WebSocket con lo stato di Spotify, inviato solo quando cambia (copertina una volta per brano).

### Fixed
- Avanzamento di Spotify fermo: la posizione riportata da Windows ora viene aggiornata col tempo trascorso.
- Salvataggi delle impostazioni in rapida successione non possono più sovrapporsi sul file.
- Release: gli argomenti con la versione non vengono più spezzati da PowerShell.

## [0.1.0] - 2026-11-24
### Added
- Action Engine condiviso (agent .NET e app Kotlin): descriptor, validazione, policy AI, permessi per plugin, conferme monouso, audit.
- Plugin system: manifest SemVer, dipendenze, compatibilità, permessi, pacchetti dichiarativi importabili, aggiornamento, rimozione.
- Moduli agent: applicazioni, web, file, audio (endpoint, app, microfono, profili), SteelSeries Sonar (endpoint Windows), equalizzatore 10 bande (Equalizer APO), Spotify (SMTC), sistema, hardware, Git.
- Agent: HTTPS con certificato pinnato, pairing con codice/QR, discovery LAN, WebSocket eventi, rate limiting, solo LAN, tray icon, avvio al logon.
- App Android: Home con widget hardware, workspace con sezioni/categorie, Button Builder dinamico, drag & drop, macro, plugin, assistente AI (OpenAI, Anthropic, Gemini, Ollama) con Dashboard Builder, diagnostica, Git, export/import del workspace.
- CI GitHub Actions, workflow di release (APK + installer), script di setup GitHub.
