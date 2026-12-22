# Moduli (plugin built-in) e azioni

Ogni azione è un tipo registrato nell'Action Engine con schema dei parametri, rischio e permessi.
L'elenco aggiornato è sempre disponibile a runtime da `GET /api/v1/actions/types` e nel Button Builder.

| Modulo | Azioni |
|---|---|
| `com.pcc.applications` | `application.launch`, `application.close`, `application.restart`, `application.close_launched`, `application.list`, `process.list`, `application.groups`, `application.close_group` |
| `com.pcc.workspaces` | `workspace.list`, `workspace.activate`, `workspace.capture`, `workspace.delete`, `display.monitors`, `window.place` (Ambienti: app, cartelle e finestre sui monitor) |
| `com.pcc.filesearch` | `files.search`, `files.open_found`, `files.show_found`, `files.rename`, `files.move`, `files.copy`, `files.recycle`, `files.undo`, `files.search_folders`, `files.authorize_folder`, `files.forget_folder` (Ricerca file solo nelle cartelle autorizzate, per parole e, con EmbeddingGemma 2 locale, per significato; modifiche spente finché non le accendi, sempre con conferma) |
| `com.pcc.documents` | `documents.summarize`, `documents.extract`, `documents.ask`, `documents.draft`, `documents.save_draft`, `documents.create`, `documents.local_model`, `documents.remember`, `documents.propose_tasks`, `documents.add_proposed_tasks` (Documenti: analisi con modello locale Ollama, cloud solo con il tuo sì ogni volta; Word, PDF, Markdown) |
| `com.pcc.screen` | `screen.look` (Schermo: foto del monitor in uso solo quando la chiedi, letta dal modello locale; Gemini solo con il tuo sì ogni volta) |
| `com.pcc.projects` | `projects.list`, `projects.show`, `projects.agenda`, `projects.create`, `projects.add_task`, `projects.complete_task`, `projects.change_task`, `projects.remove_task`, `projects.set_status` (Progetti nella cartella della memoria; Aurora cambia solo dopo averti chiesto) |
| `com.pcc.settings` | `windows.find_settings`, `windows.open_settings` (pagine `ms-settings:` da un elenco fisso) |
| `com.pcc.web` | `web.open` |
| `com.pcc.files` | `files.open_folder`, `files.open_file` (eseguibili e script rifiutati) |
| `com.pcc.audio` | `audio.set_volume`, `audio.change_volume`, `audio.mute`, `audio.get_state`, `audio.set_output_device`, `audio.set_profile`, `audio.list_devices`, `audio.set_device_volume`, `audio.mute_device`, `audio.set_default_device`, `audio.list_apps`, `audio.set_app_volume`, `audio.mute_app` |
| `com.pcc.sonar` | `sonar.status`, `sonar.set_volume`, `sonar.mute`, `sonar.balance`, `sonar.list_presets`, `sonar.select_preset` |
| `com.pcc.equalizer` | `equalizer.status`, `equalizer.set_bands`, `equalizer.apply_preset`, `equalizer.save_preset`, `equalizer.delete_preset`, `equalizer.disable` |
| `com.pcc.spotify` | `spotify.play_pause`, `spotify.next`, `spotify.previous`, `spotify.stop`, `spotify.now_playing`, `spotify.set_shuffle`, `spotify.set_repeat`, `spotify.set_volume` |
| `com.pcc.system` | `system.shutdown`, `system.restart`, `system.sleep`, `system.logoff` (critiche), `system.lock`, `system.cancel_shutdown` |
| `com.pcc.hardware` | `hardware.status`, `system.info`, `pc.get_context` |
| `com.pcc.git` | `git.status`, `git.log`, `git.branches`, `git.diff_stat`, `git.commit`, `git.create_branch`, `git.checkout`, `git.tag_release`, `git.pull`, `git.push` |
| `com.pcc.smarthome` | `smarthome.devices`, `smarthome.status`, `smarthome.power`, `smarthome.brightness`, `smarthome.color`, `smarthome.color_temp`, `smarthome.remote_send`, `smarthome.remote_learn`, `smarthome.remote_add_code`, `smarthome.remote_delete`, `smarthome.smartlife_status`, `smarthome.smartlife_set`, `smarthome.smartlife_scenes`, `smarthome.smartlife_scene` |
| core (agent) | `action.sequence`, `module.command`, `macro.run`, `macro.list` |
| app (client) | `action.sequence`, `action.delay`, `macro.run`, `macro.create`, `dashboard.list`, `dashboard.create_section`, `dashboard.create_button`, `dashboard.create_dashboard`, `dashboard.update_section`, `dashboard.delete_section`, `dashboard.delete_button`, `plugins.list`, `plugins.set_enabled`, `ai.prompt` |

## Applications
Risoluzione nome → applicazione: alias personalizzati (config `customApps`: `{"matlab": "C:\\…\\matlab.exe"}`),
catalogo integrato (Steam, Discord, Spotify, Valorant, Chrome, Edge, Firefox, VS Code, OBS, …), poi tutte le
scorciatoie del menu Start (quindi MATLAB, LTspice, KiCad vengono trovati se installati). Gli argomenti di avvio
provengono solo dal catalogo/alias configurati dall'utente, mai dalla richiesta. Processi di sistema protetti
(`lsass`, `csrss`, `winlogon`, …) non possono essere chiusi.

## Audio, Sonar ed equalizzatore
- Core Audio: volume master/endpoint/applicazione, mute, dispositivi predefiniti. Il cambio di dispositivo
  predefinito usa `IPolicyConfig`, interfaccia non documentata ma usata da Windows stesso: se fallisce l'azione
  restituisce un errore esplicito.
- **Sonar**: con SteelSeries GG avviato il modulo usa l'**API web locale di Sonar** (non documentata ufficialmente,
  scelta su richiesta esplicita): indirizzo letto da `C:\ProgramData\SteelSeries\GG\coreProps.json` → `/subApps` di GG
  → `webServerAddress` di Sonar; si contattano solo indirizzi loopback. Supporta volume e mute di master, Gaming,
  Chat, Media, Aux e Microfono nel mixer di Sonar (modalità classic; streamer sul mix "monitoring"), elenco e
  selezione dei preset EQ per canale (`sonar.list_presets`, `sonar.select_preset`). Un aggiornamento di GG può
  cambiare l'API: in quel caso, o se GG è chiuso, si torna agli endpoint Windows creati da Sonar
  ("SteelSeries Sonar - Gaming/Chat/…", volume e mute). `sonar.balance` emula ChatMix con i volumi Gaming/Chat.
- **Equalizzatore**: scrive `pc-control-center-eq.txt` (`Preamp` + `GraphicEQ` a 10 bande) nella cartella di
  configurazione di [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) e aggiunge una riga
  `Include:` a `config.txt`. Equalizer APO applica le modifiche immediatamente. Il preamp negativo evita il clipping.
  Se anche l'EQ di Sonar è attivo, i due si sommano: usarne uno solo.

## Spotify
Windows SMTC (nessun account sviluppatore): stato, titolo, artista, album, copertina, posizione, durata,
shuffle, repeat e comandi sulla sessione Spotify. Senza SMTC (build non desktop) si usano i tasti multimediali.
Playlist corrente: richiede la Spotify Web API (OAuth PKCE) — non implementata.
Se Spotify non è aperto le azioni lo dicono: nessun dato simulato.

## Hardware
Vedi conflitto C11 in ARCHITECTURE.md. Ogni sensore ha `value` oppure `unavailable` con il motivo e `source`.
Per temperature, ventole, consumi e tensioni serve [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases):

1. scaricalo, estrai lo zip e avvia `LibreHardwareMonitor.exe` **come amministratore** (senza, la CPU non dà la temperatura);
2. *Options → Remote Web Server → Run* (porta 8085, lasciala così);
3. per averlo sempre: *Options → Run On Windows Startup*, *Start Minimized* e *Minimize To Tray*.

L'agent legge `http://localhost:8085/data.json` (cambiabile con `Agent:LibreHardwareMonitorUrl` in `appsettings.json`).
Se non risponde ripiega sul provider WMI di LibreHardwareMonitor, su `nvidia-smi` e su ACPI, e mette in `sensors.hint`
cosa manca (non avviato, server web spento, password, non amministratore); riprova ogni 30 secondi.
L'evento `hardware` contiene `sensors`: `temperatures`, `fans`, `fanControls`, `voltages`, `power` (senza le righe per
singolo core) e `summary`. Widget: *Temperature PC* e *Ventole*.

## Git
Configurare `repositoryPath`. `git` viene eseguito con argomenti separati (nessuna shell), con
`GIT_TERMINAL_PROMPT=0`. Credenziali: Git Credential Manager / GitHub CLI dell'utente. `git.push` richiede
`allowPush=true` e conferma. Auto-commit (`autoCommit`, intervallo) solo se abilitato; auto-push solo con
`allowPush` e `autoPush`.

## Casa smart (`com.pcc.smarthome`)
L'agent comanda i dispositivi **in rete locale**, aprendo una connessione solo quando serve (nessun polling, nessun
processo o connessione aperta a riposo). Dispositivi in `smarthome/devices.json`; password e chiavi in
`smarthome/secrets.bin`, cifrato con DPAPI per l'utente Windows. Gestione (aggiunta, account, ricerca) tramite REST
`/api/v1/smarthome/*`, non tramite azioni, perché le azioni finiscono nell'audit con i loro parametri.

| Marca | Protocollo | Cosa serve | Supporto |
|---|---|---|---|
| Magic Home / LEDnet | TCP 5577, ricerca UDP 48899 | niente | accensione, colore, luminosità (colore scalato), bianco (canali WW/CW se presenti, altrimenti approssimato in RGB). Pacchetti 8/9 byte scelti dal modello, forzabili con `protocol` |
| TP-Link Tapo | KLAP su HTTP 80 (v2, fallback v1), ricerca UDP 20002 | account TP-Link (email+password dell'app Tapo) | prese P1xx, lampadine/strisce L5xx/L9xx: accensione, luminosità, colore (hue/sat), bianco 2500-6500 K. Non supportati: firmware vecchi "securePassthrough" |
| Broadlink | UDP 80, ricerca broadcast | dispositivo **non bloccato** nell'app Broadlink | RM mini 3, RM pro, RM4 mini/pro: invio codici, apprendimento IR (30 s) e RF (modelli Pro), import codici base64/hex |
| Smart Life / Tuya | TCP 6668: 3.3 (AES-ECB+CRC), 3.4 (chiave di sessione+HMAC), 3.5 (AES-GCM); ricerca UDP 6666/6667/7000 | local key per dispositivo | luci (layout DP 20-24 e 1-5, rilevati in automatico o dal cloud) e prese (DP 1). Local key: a mano o importate una volta dal progetto Tuya IoT (`/v1.0/iot-01/associated-users/devices`) |

`device` accetta nome, id, stanza o "tutte le luci". L'AI vede `list_smart_devices`, `set_smart_device_power`,
`set_light_brightness`, `set_light_color`, `set_light_white_temperature`, `press_remote_button` (non l'apprendimento).
