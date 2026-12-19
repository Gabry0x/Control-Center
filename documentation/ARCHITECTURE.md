# PC Control Center — Architettura

Documento di riferimento (Fase 1). Descrive analisi dei requisiti, conflitti tecnici, decisioni,
contratti e roadmap. Va aggiornato insieme al codice.

## 1. Analisi dei requisiti — conflitti tecnici e decisioni

| # | Requisito | Conflitto / limite reale | Decisione |
|---|-----------|--------------------------|-----------|
| C1 | "Windows Worker Service" + system tray + avvio applicazioni + media keys | Un servizio Windows gira nella **Session 0**: non può mostrare icone nella tray, non può avviare applicazioni visibili sul desktop dell'utente, non può inviare tasti. | L'agent è un **processo utente in background** (Generic Host + Kestrel) avviato all'accesso tramite *Scheduled Task "At logon"* (`scripts/install-agent.ps1`). Tray icon nello stesso processo. Nessun servizio di sistema nella v1. |
| C2 | Equalizzatore a 10 bande con effetto reale | Windows **non** espone un'API pubblica per un EQ di sistema: serve un Audio Processing Object (driver APO). Scrivere un APO proprio richiede un driver firmato. | Integrazione con **Equalizer APO** (open source, formato di configurazione documentato): l'agent scrive `config.txt` con un `GraphicEQ:` a 10 bande. Se Equalizer APO non è installato il modulo è "non disponibile" (nessuno slider finto). Se Sonar è attivo si avvisa del doppio processing. |
| C3 | SteelSeries Sonar (canali Gaming/Chat/Media/Aux, mix, preset EQ) | SteelSeries **non pubblica** un'API per Sonar; GG espone però in locale l'API web usata dalla propria interfaccia. In origine esclusa (regole 5 e 12.2), adottata in 1.2 su richiesta esplicita dell'utente. | Il modulo usa l'API locale di Sonar (solo loopback) per volume/mute di master e canali e per i preset EQ; se GG è chiuso o l'API cambia, torna agli **endpoint audio Windows** creati da Sonar (Core Audio, documentato) per volume e mute. ChatMix hardware e stato periferiche: non supportati. |
| C4 | Spotify: titolo, copertina, avanzamento, shuffle/repeat | I media keys non forniscono stato. | **Windows SMTC** (`GlobalSystemMediaTransportControlsSessionManager`, WinRT, Win10 1809+): titolo, artista, album, copertina, timeline, play/pause/next/prev, shuffle, repeat, senza account. Volume Spotify via sessione Core Audio del processo. **Playlist** richiede Spotify Web API (OAuth PKCE): opzionale, fase successiva. Fallback media keys se SMTC non disponibile. |
| C5 | Plugin "installabili" ma senza codice arbitrario | Caricare DLL di terzi nel processo agent = codice arbitrario con tutti i permessi dell'agent. | Due tipi: **built-in** (compilati con l'agent) e **dichiarativi** (`pcc-plugin/1`): manifest + azioni composte da azioni esistenti, eseguite dall'Action Engine con i soli permessi concessi al plugin. Plugin con codice nativo: futura modalità **out-of-process** (processo separato, IPC con token, stesso gate dei permessi). |
| C6 | Room/SQLite per tutto | Il workspace è un documento ad albero che va esportato/importato integralmente; nella v1 nessun dato richiede query. | Workspace = **JSON versionato** con scrittura atomica (stesso formato dell'export) + backup giornalieri. Cronologia chat (ultimi 200 messaggi) e log diagnostici: file JSON/testo con rotazione. Agent: JSON per configurazione, JSONL append-only per l'audit. Room/SQLite verranno introdotti quando servirà interrogare storici (es. grafici hardware nel tempo) — si evita una dipendenza (KSP) senza beneficio oggi. |
| C7 | TLS su LAN | Nessuna CA per un PC di casa. | Certificato **self-signed ECDSA P-256** generato al primo avvio (protetto con DPAPI). L'app **pinna lo SHA-256** del certificato al pairing (mostrato anche nel QR). |
| C8 | Android 8.0 (API 26) | Compose richiede API 21+, Keystore AES-GCM API 23+. | `minSdk 26` compatibile con tutto lo stack. |
| C9 | GitHub "dall'app" | Creare repo richiede credenziali GitHub. | Autenticazione delegata a **GitHub CLI** (`gh auth login`, OAuth device flow, token nel keyring di sistema). Script `scripts/setup-github.(ps1|sh)` per la prima configurazione; operazioni quotidiane (status, commit, branch, tag, push) tramite il modulo agent `com.pcc.git`. Push sempre disabilitato finché l'utente non abilita `allowPush`, e sempre con conferma. |
| C10 | AI che "crea dashboard" | L'AI non deve modificare file o codice. | L'AI usa solo tool derivati dai descriptor dell'Action Engine (`dashboard.*`, `macro.*`), validati prima di salvare, con anteprima e conferma. |
| C11 | Temperature CPU su Windows | Non esiste un'API Windows documentata per la temperatura CPU. | Ordine fonti: server web di **LibreHardwareMonitor** (`localhost:8085/data.json`) → provider WMI di LibreHardwareMonitor (se in esecuzione) → `nvidia-smi` (GPU NVIDIA) → ACPI thermal zone (marcata "approssimativa"). Altrimenti `unavailable` con motivo, mai valori inventati. |
| C12 | Indici di ricerca, Knowledge Base, progetti (Aurora OS) | Il JSON non basta per ricerca full-text e indici; un database dentro la cartella di memoria su Drive rischia di corrompersi. | **SQLite locale** (`Microsoft.Data.Sqlite`, FTS5) solo per dati ricostruibili, in `%LOCALAPPDATA%\PcControlCenter`, schema versionato con `PRAGMA user_version` (`Core/Storage/LocalDatabase.cs`). La conoscenza dell'utente (note, decisioni, progetti) resta nella cartella di memoria di Aurora su Drive via AuroraMemoryStore. Archivi piccoli = JSON versionato (`VersionedJsonFile`). Ogni dato locale è elencato e cancellabile da `/api/v1/storage`. |
| C13 | Macro eseguibili dal PC | Le macro vivevano solo nell'app (esecutore `client`): Aurora sul PC non poteva usarle. | L'app invia al PC una **copia** dell'elenco (`PUT /api/v1/macros`); l'agent registra `macro.run`/`macro.list` che eseguono i passi come `action.sequence` nell'Action Engine. Si modificano solo nell'app; con più dispositivi vince l'ultimo che invia. |

## 2. Architettura

```
┌──────────────────────── Android (Kotlin, Compose, M3) ────────────────────────┐
│ app/ (UI: Home, Workspace, Builder, Plugins, AI, Settings, Diagnostics)       │
│   └─ usa solo ─► core/ (JVM puro, testato)                                    │
│        model/      ActionDefinition, Workspace, Descriptor                    │
│        engine/     ActionEngine client: registry locale+remoto, validazione,  │
│                    AiPolicy, conferme, log; handler locali dashboard/macro    │
│        workspace/  Repository + autosave, validazione, export/import          │
│        agent/      AgentClient (REST + TLS pinning, pairing)                  │
│        ai/         Provider OpenAI/Anthropic/Gemini/Ollama, tool calling      │
└───────────────────────────────┬───────────────────────────────────────────────┘
                     HTTPS (REST JSON) + WebSocket (eventi)   LAN only, Bearer token
┌───────────────────────────────┴───────── Windows Agent (.NET 8) ──────────────┐
│ PcControlCenter.Agent      API (Minimal API), pairing, certificati, servizi   │
│ PcControlCenter.Core       ActionEngine, PluginManager, permessi, conferme,   │
│                            audit, SemVer, ToolCatalog AI                      │
│ PcControlCenter.Plugins    Moduli built-in: applications, web, files, audio,  │
│                            spotify/media, system, hardware, git               │
│ PcControlCenter.Platform.Windows  Core Audio COM, Win32, WMI, SMTC, processi  │
└───────────────────────────────────────────────────────────────────────────────┘
```

Mappatura con la struttura indicativa del prompt: `windows-agent/Core` → `PcControlCenter.Core`,
`Plugins/Audio/Hardware/Integrations` → cartelle di `PcControlCenter.Plugins` e `Platform.Windows`,
`API`/`Services` → `PcControlCenter.Agent`. `android/features`, `android/ui` → package di `android/app`;
`android/core` → modulo Gradle `:core`.

## 3. Action Engine (cuore del sistema)

Un'azione è **solo dati** (`shared/Contracts/action-definition.schema.json`):

```json
{ "id": "discord_launcher", "type": "application.launch", "name": "Discord", "icon": "discord",
  "parameters": { "application": "discord" } }
```

Ogni tipo è pubblicato da un handler tramite un **descriptor** (titolo, categoria, schema dei
parametri, rischio `safe|sensitive|critical`, `readOnly`, permessi richiesti, nome del tool AI,
executor `agent|client`). Da questi descriptor vengono generati automaticamente: form del Button
Builder, validazione, tool AI (JSON Schema). Nessun pulsante è scritto a mano nel codice.

Pipeline di `ExecuteAsync` (identica lato agent e lato client):

1. lookup del tipo (sconosciuto → `invalid`)
2. validazione parametri (tipi, range, URL http/https, parametri sconosciuti rifiutati, default)
3. policy della sorgente (`user|ai|automation`): allowlist AI, modalità solo consultazione, categorie
4. gate del plugin: abilitato, compatibile, dipendenze attive, **permessi concessi**; un plugin che
   invoca azioni altrui deve possedere anche quei permessi (nessuna escalation tramite sequenze)
5. rischio effettivo (una sequenza eredita il rischio massimo dei passi) → conferma: token
   monouso legato a tipo+parametri, scadenza 2 minuti
6. esecuzione con timeout, eccezioni → `failed`
7. audit (JSONL lato agent, log locale lato app)

## 4. Plugin system

Manifest: `shared/Contracts/plugin-manifest.schema.json` (id reverse-domain, SemVer, autore, icona,
permessi, dipendenze con range `^1.0.0`/`>=1 <2`, capabilities, compatibilità `agentApi` +
piattaforme, configurazione tipizzata). Stati: `active`, `disabled`, `permissionsPending`,
`missingDependency`, `incompatible`, `invalid`.

- built-in: permessi dichiarati concessi alla prima installazione, revocabili.
- importati: partono **disabilitati e senza permessi**; aggiornamento solo a versione superiore;
  i permessi nuovi vanno riapprovati.
- un handler che dichiara un tipo non presente nelle capabilities o un permesso non dichiarato
  viene scartato.

## 5. AI

`core/ai`: interfaccia `AiProvider` con implementazioni OpenAI (Chat Completions), Anthropic
(Messages API), Gemini (generateContent), Ollama (`/api/chat`, locale: nessun dato al cloud).
I tool sono i descriptor con `aiToolName`, filtrati da `AiPolicy` (modalità `disabled`,
`analyzeOnly`, `assisted`, `autonomous`, categorie consentite, tipi bloccati). Ogni tool call
passa dall'Action Engine con sorgente `ai`. API key nel Android Keystore, mai in export o repo.
Il system prompt impone di distinguere dati misurati, non disponibili e ipotesi.

## 6. Contratti Android ↔ Windows

`shared/Protocol/api.md`. REST `/api/v1`, JSON camelCase, enum lowercase, Bearer token per
dispositivo (solo hash SHA-256 salvato sull'agent), codice di pairing a 6 cifre monouso
(10 min, blocco dopo 5 tentativi errati).

## 7. Roadmap e stato

Lo stato è aggiornato in `documentation/ROADMAP.md`.
