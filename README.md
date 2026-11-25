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

**AI** — Impostazioni → AI: provider (OpenAI, Anthropic, Gemini o Ollama locale), modello, endpoint, API key
(salvata nel Keystore). Modalità: disabilitato, solo analisi, conferma ogni modifica, esecuzione azioni sicure.

**Opzionali**: [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) per
temperature e sensori, [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) per l'equalizzatore,
SteelSeries GG con Sonar per i canali Sonar.

### Voce neurale locale per JARVIS
Nelle impostazioni JARVIS seleziona **Piper locale** per usare la voce italiana maschile Riccardo, senza
inviare il testo al cloud. Piper e la voce sono componenti separati: scarica
[Piper per Windows x64](https://github.com/rhasspy/piper/releases/tag/2023.11.14-2) e il modello
[Riccardo x_low e il suo file JSON](https://huggingface.co/rhasspy/piper-voices/tree/v1.0.0/it/it_IT/riccardo/x_low)
(verifica anche le rispettive licenze). Estrai Piper nella cartella dati dell'agent in modo che esista
`%LOCALAPPDATA%\PcControlCenter\piper\piper\piper.exe` e colloca entrambi i file
`it_IT-riccardo-x_low.onnx` e `it_IT-riccardo-x_low.onnx.json` in `%LOCALAPPDATA%\PcControlCenter\piper`.
Se mancano i componenti, l'agent segnala l'errore invece di cambiare voce silenziosamente.

Per usare **Kokoro** con la voce italiana maschile Nicola, scarica separatamente il
[modello Kokoro ONNX](https://github.com/Lyrcaxis/KokoroSharpBinaries/releases/tag/v2.0.0)
`kokoro.onnx` e collocalo in `%LOCALAPPDATA%\PcControlCenter\kokoro\kokoro.onnx`.
Seleziona quindi **Kokoro** nelle impostazioni JARVIS. La sintesi avviene sulla CPU, senza
inviare il testo al cloud; il modello non è incluso nell'agent. La voce Nicola è inclusa.
Kokoro e le sue voci sono distribuiti sotto licenza Apache 2.0; KokoroSharp è sotto licenza MIT.

Il pulsante microfono e la frase di attivazione usano il microfono predefinito del PC; anche
la voce viene riprodotta dal PC. Con la wake word attiva puoi dire «Jarvis, svegliati», «Jarvis, wake up»,
«Ehi Jarvis» o «Hey Jarvis». Se parli mentre JARVIS risponde si interrompe e ti ascolta (anche «Jarvis, basta»).
Per «Jarvis, wake up» conviene installare anche il riconoscimento vocale inglese di Windows; senza riconoscitori
Windows si può scegliere il riconoscimento locale con Whisper.

**WhatsApp**: in *Moduli → WhatsApp → contacts* inserisci la rubrica (`{"Marco": "+39 333 1234567"}`). «Scrivi a
Marco che arrivo tra dieci minuti» prepara il messaggio e chiede conferma; l'invio avviene solo dopo «Confermo».

Dettagli della revisione JARVIS 2.3 (cause, misure, cosa verificare): [documentation/JARVIS-REVIEW.md](documentation/JARVIS-REVIEW.md).
Confronto dei modelli sul proprio FreeLLMAPI:
`dotnet run --project windows-agent/src/PcControlCenter.BenchmarkRunner -- --models "qwen3.5:4b,auto"`.

Per aprire la chat sul tablet quando il PC riconosce la frase, in **Settings → Apertura
automatica JARVIS** autorizza overlay e notifiche, poi attiva il servizio. La notifica
permanente permette anche di aprire la chat o disattivare il servizio. Il tablet deve
restare connesso al PC, con agent e app che supportino l'evento di attivazione: Android o il risparmio energetico possono interrompere la connessione
o bloccare l'apertura automatica. Sullo schermo bloccato può essere necessario sbloccare
il dispositivo e toccare la notifica; il blocco non viene aggirato.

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
