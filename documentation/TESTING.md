# Test

## Automatici
```bash
scripts/test-all.sh            # agent (xUnit) + android core (JUnit) — nessun SDK Android/Windows richiesto
cd android && ./gradlew :app:assembleDebug :app:lintDebug   # richiede Android SDK (CI)
```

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
