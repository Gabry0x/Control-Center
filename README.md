# PC Control Center

Piattaforma modulare **Android + Windows** per controllare, monitorare e automatizzare il PC:
dashboard costruibili dall'utente, pulsanti e macro senza programmare, plugin con permessi,
assistente AI che agisce tramite strumenti controllati, integrazione GitHub.

```
android/          App Android (Kotlin, Jetpack Compose, Material 3) — :core (logica, testata) + :app (UI)
windows-agent/    Agent Windows (.NET 8): Core (Action Engine, plugin), Plugins, Platform.Windows, Agent (API)
shared/           Contratti JSON Schema, protocollo, esempi (workspace, plugin)
documentation/    Architettura, roadmap/stato, moduli, plugin, sicurezza, test
scripts/          Setup GitHub, installazione agent, test
.github/workflows CI (test + build) e Release (APK + installer Windows)
```

## Come funziona
Ogni pulsante, macro, comando AI o plugin produce una **ActionDefinition** (dati, non codice):

```json
{ "id": "discord_launcher", "type": "application.launch", "name": "Discord", "icon": "discord",
  "parameters": { "application": "discord" } }
```

L'**Action Engine** (lato agent e lato app) la valida contro il descriptor registrato dal modulo, controlla
permessi e policy AI, chiede conferma se serve, la esegue e la registra. L'interfaccia e i tool dell'AI sono
generati dai descriptor: un nuovo modulo aggiunge azioni senza ricompilare l'app.

## Avvio rapido
**PC (Windows 10/11 x64)** — dalla [pagina Releases](../../releases) installare `PcControlCenter-Agent-Setup-x.y.z.exe`,
oppure in sviluppo:
```powershell
scripts\install-agent.ps1 -Firewall      # PowerShell da amministratore per le regole firewall
```
Doppio clic sull'icona nella tray → QR code di pairing.

**Telefono (Android 8+)** — installare l'APK, inquadrare il QR con la fotocamera (oppure Impostazioni → PCs → Pair).

**Aggiornamenti automatici** — l'agent controlla le release GitHub all'avvio e ogni 6 ore e scarica l'installer e
l'APK in `%LOCALAPPDATA%\PcControlCenter\updates`. Il repository è privato: l'agent usa il login GitHub già salvato
da git sul PC (Git Credential Manager) oppure un token impostato dall'icona nella tray (*GitHub token for updates…*,
token fine-grained con permesso *Contents: read-only*). Agent: notifica nella tray → clic → conferma
amministratore, l'agent si riavvia da solo con le impostazioni intatte. App: all'avvio, se il PC ha una versione
più nuova, chiede di aggiornare e scarica l'APK dal PC (Android chiede di confermare l'installazione); anche da
Impostazioni → Aggiornamenti. L'APK deve essere firmato con la stessa chiave (secret `ANDROID_KEYSTORE_*`).

**AI** — Impostazioni → AI: provider (OpenAI, Anthropic, Gemini o Ollama locale), modello, endpoint, API key
(salvata nel Keystore). Modalità: disabilitato, solo analisi, conferma ogni modifica, esecuzione azioni sicure.

**Opzionali**: [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) per
temperature e sensori, [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) per l'equalizzatore,
SteelSeries GG con Sonar per i canali Sonar.

**WhatsApp**: in *Moduli → WhatsApp → contacts* inserisci la rubrica (`{"Marco": "+39 333 1234567"}`); l'invio di
un messaggio chiede sempre conferma.

## Sviluppo
```bash
scripts/test-all.sh                                   # test agent + core Android (nessun SDK richiesto)
cd windows-agent && dotnet run --project src/PcControlCenter.Agent    # agent (su Linux: solo moduli multipiattaforma)
cd android && ./gradlew :app:installDebug             # richiede Android SDK
```
Prima pubblicazione su GitHub: `scripts/setup-github.sh` (o `.ps1`) — autenticazione OAuth con GitHub CLI,
creazione repo pubblico/privato, primo push solo dopo conferma.

## Stato
Vedi [documentation/ROADMAP.md](documentation/ROADMAP.md): per ogni funzione indica se è testata
automaticamente, da verificare su hardware reale, parziale o non realizzabile con API documentate
(es. ChatMix e EQ interno di Sonar, playlist Spotify senza Web API).

Documentazione: [Architettura](documentation/ARCHITECTURE.md) · [Moduli](documentation/MODULES.md) ·
[Plugin](documentation/PLUGINS.md) · [Sicurezza](documentation/SECURITY.md) · [API](shared/Protocol/api.md) · [Test](documentation/TESTING.md)

Licenza: MIT.
