# Roadmap e stato delle funzionalità

Legenda: ✅ implementato e coperto da test automatici · 🧪 implementato, verificabile solo su hardware/OS reale
(Windows o telefono Android) · 🟡 parziale · ⛔ non realizzabile con API documentate (alternativa indicata) · ⏳ pianificato.

"Verificato" indica cosa è stato eseguito davvero durante lo sviluppo:
- `windows-agent`: **77 test xUnit** (Linux, .NET 8) + smoke test dell'API reale (pairing, token, WebSocket, discovery UDP).
- `android/core`: **28 test** Kotlin/JUnit (engine, workspace, export/import, AI tool calling con 4 provider).
- `android/app` (UI Compose) e la build desktop Windows (tray + SMTC) vengono compilati dalla **CI GitHub**
  (`.github/workflows/ci.yml`): l'ambiente di sviluppo usato non poteva scaricare l'Android SDK né il Windows Desktop SDK.
  Il codice SMTC è stato compilato contro le proiezioni WinRT; la tray WinForms no.

## JARVIS 2.3 (revisione: [JARVIS-REVIEW.md](JARVIS-REVIEW.md))
| Funzione | Stato | Note |
|---|---|---|
| Comprensione locale richieste italiane (app, ricerche, siti, messaggi, volume, media, finestre) | ✅ | `IntentRouter`, test con le frasi richieste. |
| Tool calling in streaming (frammenti per indice), cronologia coerente, riparazione argomenti, traccia | ✅ | Test con stream SSE frammentato reale. |
| Selezione strumenti, `/no_think` Qwen3, modello veloce | ✅ | Schema −64 % misurato. Effetto sulla qualità del modello: 🧪 (`jarvis-model-eval`). |
| Rilevamento app (Start, desktop, Store/MSIX, App Paths, registro), focus e verifica finestra | 🟡 | Logica testata con fake; scansione reale solo su Windows 🧪. |
| WhatsApp: apertura, rubrica, bozza, invio con conferma | 🟡 | Logica e conferma testate; invio reale 🧪. Nessuna API per rubrica/consegna (⛔). |
| Ricerca web reale con fallback, apertura risultati, lettura pagine | ✅ | Parser e fallback testati; dipende dalla disponibilità dei motori. |
| Personalità con frasi variate e contestuali | ✅ | 30+ interazioni testate. |
| Wake word it+en con varianti, fallback Whisper | 🟡 | Matcher testato; riconoscimento reale 🧪. |
| Barge-in con soppressione eco adattiva, stato INTERRUPTED | 🟡 | Rilevatore testato su segnali sintetici; casse/cuffie reali 🧪. |
| Voce progressiva, lessico di pronuncia, Piper persistente | 🟡 | Segmentazione e lessico testati; ascolto 🧪. |
| Diagnostica prestazioni | ✅ | Valori misurati, mai stimati. |
| Campionatore hardware condiviso e tollerante (fix widget) | ✅ | Test con sensore che fallisce. |

## Fase 1 — Architettura & setup ✅
Analisi conflitti, architettura, contratti (`shared/Contracts`, `shared/Protocol/api.md`), struttura repo, CI.

## Fase 2 — Windows Agent
| Funzione | Stato | Note |
|---|---|---|
| Processo in background con avvio al logon | 🧪 | Scheduled Task (installer Inno Setup / `scripts/install-agent.ps1`). Niente servizio di sistema: vedi conflitto C1. |
| System tray con QR di pairing, dispositivi, uscita | 🧪 | `Desktop/TrayIcon.cs`, solo build `-p:WindowsDesktop=true`. |
| Pairing codice monouso, token per dispositivo, revoca | ✅ | Hash SHA-256, blocco dopo 5 errori, rate limit. |
| TLS self-signed + pinning | ✅ | Certificato ECDSA protetto con DPAPI. |
| REST API + WebSocket eventi | ✅ | Intervallo hardware regolabile dal client (1–60 s). |
| Discovery LAN (UDP) | ✅ | Risponde solo a indirizzi privati. |
| Monitor hardware CPU/RAM | 🧪 | Win32 `GetSystemTimes`, `GlobalMemoryStatusEx`. |
| Temperature CPU/GPU, GPU load | 🟡 | Via LibreHardwareMonitor (WMI) se in esecuzione, `nvidia-smi`, ACPI. Altrimenti "non disponibile". Frequenze, ventole, potenza GPU, SMART: ⏳ (via LibreHardwareMonitor). |
| Dischi, rete (velocità, IP), uptime, OS | ✅ | API .NET multipiattaforma. |
| Application launcher (catalogo, Start menu, alias, restart, chiudi, "chiudi ciò che ho aperto") | 🧪 | Logica testata con fake; avvio reale solo su Windows. Processi di sistema protetti. Preferiti = pulsanti/sezione Quick Launch del workspace. |
| System control (shutdown/restart/sleep/lock/logoff, annulla) | 🧪 | Sempre con conferma. Monitor ON/OFF ⏳. |

## Fase 3 — Android ✅/🧪
Navigazione, Home con widget (personalizzabili e riordinabili; valori non disponibili/obsoleti marcati),
pairing (QR via fotocamera di sistema → link `pcc://`, discovery, IP manuale), multi-PC, tema scuro/chiaro, colore accent.

## Fase 4 — Workspace modulare
| Funzione | Stato |
|---|---|
| Sezioni: crea/elimina/rinomina/icona/colore/riordina/duplica/nascondi/categorie/colonne | ✅ (repository) · 🧪 (UI) |
| Button Builder generato dai descriptor (nessun pulsante scritto a mano) | ✅ / 🧪 |
| Drag & drop, ridimensionamento, duplicazione, sposta tra sezioni, autosave | ✅ / 🧪 |
| Action Engine client + agent (validazione, permessi, conferme, log) | ✅ |
| Macro (sequenze, ritardi, stop su errore, parallelo, conferma unica) | ✅ |
| Condizioni nelle macro ("se … allora") | ⏳ (richiede un tipo `action.if` con espressioni tipizzate) |

## Fase 5 — Integrazioni
| Funzione | Stato | Note |
|---|---|---|
| Volume master, mute, dispositivi output/input, default device, volume/mute microfono | 🧪 | Core Audio COM. |
| Volume per applicazione | 🧪 | `IAudioSessionManager2`. |
| Bilanciamento L/R | ⏳ | `IAudioEndpointVolume::SetChannelVolumeLevelScalar` (API pronta, non esposta). |
| Profili audio | ✅ | Volume, mute, dispositivo. |
| SteelSeries Sonar: volume/mute canali Gaming, Chat, Media, Aux, Mic; bilanciamento Gaming/Chat | 🧪 | Tramite gli endpoint Windows creati da Sonar. |
| Sonar: ChatMix hardware, EQ interno, stato periferiche | ⛔ | Nessuna API pubblica SteelSeries. Alternative: endpoint Windows (sopra) ed EQ di sistema. |
| Equalizzatore 10 bande, preset, salvataggio/eliminazione | ✅ (config generata testata) · 🧪 (audio) | Equalizer APO. Senza Equalizer APO il modulo dice "non disponibile". |
| Spotify: play/pause/next/prev, now playing, copertina, avanzamento, shuffle, repeat | 🧪 | Windows SMTC; fallback media keys. Volume Spotify via mixer. |
| Spotify: playlist corrente | ⏳ | Richiede Spotify Web API (OAuth PKCE): modulo opzionale futuro. |

## Fase 6 — Plugin ✅
Manifest, SemVer, dipendenze, compatibilità, permessi espliciti, attivazione, configurazione tipizzata,
import/aggiornamento/rimozione di pacchetti dichiarativi, isolamento (nessuna escalation tramite sequenze).
Widget forniti dai plugin ⏳ · Marketplace remoto ⏳ (oggi: import locale) · plugin con codice out-of-process ⏳.

## Fase 7 — AI ✅
Provider OpenAI, Anthropic, Gemini, Ollama; tool calling dai descriptor; modalità disabilitato / solo analisi /
conferma ogni modifica / esecuzione azioni sicure; categorie consentite; doppio enforcement (telefono + PC);
Dashboard Builder con anteprima e conferma; contesto PC (`get_pc_context`); cronologia; interruzione.
Streaming delle risposte ⏳.

## Fase 8 — GitHub ✅/🧪
`scripts/setup-github.(sh|ps1)` (OAuth con GitHub CLI, crea repo, primo push previa conferma); modulo Git
(status, history, branch, commit, tag semver, pull, push con `allowPush` + conferma, auto-commit opzionale);
CI (test, lint, dipendenze vulnerabili, APK, agent) e Release su tag (APK + installer + zip).

## Fase 9–10 — Test su dispositivi reali e release
⏳ Da eseguire su Windows 10 / 11 e su un telefono Android 8+: checklist in `documentation/TESTING.md`.
