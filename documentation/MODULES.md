# Moduli (plugin built-in) e azioni

Ogni azione è un tipo registrato nell'Action Engine con schema dei parametri, rischio e permessi.
L'elenco aggiornato è sempre disponibile a runtime da `GET /api/v1/actions/types` e nel Button Builder.

| Modulo | Azioni |
|---|---|
| `com.pcc.applications` | `application.launch`, `application.close`, `application.restart`, `application.close_launched`, `application.list`, `process.list` |
| `com.pcc.web` | `web.open` |
| `com.pcc.files` | `files.open_folder`, `files.open_file` (eseguibili e script rifiutati) |
| `com.pcc.audio` | `audio.set_volume`, `audio.change_volume`, `audio.mute`, `audio.get_state`, `audio.set_output_device`, `audio.set_profile`, `audio.list_devices`, `audio.set_device_volume`, `audio.mute_device`, `audio.set_default_device`, `audio.list_apps`, `audio.set_app_volume`, `audio.mute_app` |
| `com.pcc.sonar` | `sonar.status`, `sonar.set_volume`, `sonar.mute`, `sonar.balance`, `sonar.list_presets`, `sonar.select_preset` |
| `com.pcc.equalizer` | `equalizer.status`, `equalizer.set_bands`, `equalizer.apply_preset`, `equalizer.save_preset`, `equalizer.delete_preset`, `equalizer.disable` |
| `com.pcc.spotify` | `spotify.play_pause`, `spotify.next`, `spotify.previous`, `spotify.stop`, `spotify.now_playing`, `spotify.set_shuffle`, `spotify.set_repeat`, `spotify.set_volume` |
| `com.pcc.system` | `system.shutdown`, `system.restart`, `system.sleep`, `system.logoff` (critiche), `system.lock`, `system.cancel_shutdown` |
| `com.pcc.hardware` | `hardware.status`, `system.info`, `pc.get_context` |
| `com.pcc.git` | `git.status`, `git.log`, `git.branches`, `git.diff_stat`, `git.commit`, `git.create_branch`, `git.checkout`, `git.tag_release`, `git.pull`, `git.push` |
| core (agent) | `action.sequence`, `module.command` |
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
Per temperature, frequenze e ventole avviare LibreHardwareMonitor (il suo provider WMI viene letto automaticamente).

## Git
Configurare `repositoryPath`. `git` viene eseguito con argomenti separati (nessuna shell), con
`GIT_TERMINAL_PROMPT=0`. Credenziali: Git Credential Manager / GitHub CLI dell'utente. `git.push` richiede
`allowPush=true` e conferma. Auto-commit (`autoCommit`, intervallo) solo se abilitato; auto-push solo con
`allowPush` e `autoPush`.
