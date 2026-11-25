# Test

## Automatici
```bash
scripts/test-all.sh            # agent (xUnit) + android core (JUnit) — nessun SDK Android/Windows richiesto
cd android && ./gradlew :app:assembleDebug :app:lintDebug   # richiede Android SDK (CI)
```

## JARVIS (2.3)
```bash
cd windows-agent && dotnet test                                   # include IntentRouter, tool calling in streaming, app,
                                                                  # WhatsApp, web, personalità, voce, hub hardware
dotnet run --project src/PcControlCenter.BenchmarkRunner -- --models "qwen3.5:4b,auto" --url http://localhost:3001/v1
```
Risultati misurati durante lo sviluppo e cosa resta da verificare sul PC: [JARVIS-REVIEW.md](JARVIS-REVIEW.md).

Checklist vocale sul PC: «Jarvis, svegliati» / «Jarvis, wake up» / «Ehi Jarvis» / «Hey Jarvis» con voce normale e bassa,
a 1 e 3 metri, con musica di sottofondo; interrompere una risposta lunga parlando e con «Jarvis, basta», sia con le
cuffie sia con gli altoparlanti (nessuna autointerruzione); «Aprimi WhatsApp» con WhatsApp chiuso e già aperto;
«Scrivi a Marco che arrivo tra dieci minuti» → «Confermo»; pannello Diagnostica → Prestazioni dopo 30–60 minuti.

## Checklist manuale (Windows 10 e 11, Android 8+)
1. Installare l'agent, verificare l'icona nella tray e il QR (doppio clic).
2. Scansionare il QR con la fotocamera del telefono → si apre l'app → pairing.
3. Home: CPU/RAM si aggiornano; temperature "n/a" senza LibreHardwareMonitor, valori reali con LHM avviato.
4. Gaming: Steam, Discord, Spotify, Valorant si avviano; "Gaming Setup" li avvia in sequenza; "Shutdown" chiede conferma (annullare).
5. Audio: volume 30% / 70%, profilo Gaming; con Sonar attivo `get_sonar_status` mostra i canali.
6. Equalizzatore: con Equalizer APO installato applicare "Bass Boost" e verificare l'effetto udibile.
7. Spotify: play/pause, next, now playing (titolo + copertina).
8. Drag & drop di un pulsante, chiudere l'app, riaprire: ordine conservato.
9. AI (Ollama locale): "Crea una dashboard Università con MATLAB, LTspice, KiCad e Chrome" → anteprima → conferma.
10. Spegnere il Wi-Fi: stato "Offline", riconnessione automatica al ritorno.
11. Revocare il dispositivo dalla tray/API: l'app mostra "Access revoked".
12. Telefono con 2 GB RAM: Home fluida con intervallo 3 s; con 10 s consumo ridotto.
