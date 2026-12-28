# Luci MeRGBW (Bluetooth) con un ESP32

Le luci che si comandano con l'app **MeRGBW** parlano solo Bluetooth. Un ESP32 lasciato vicino fa da ponte:
il PC (o il server) gli scrive via Wi-Fi e lui scrive alla luce.

## Cosa serve

- Un ESP32 (anche S3 o C3) alimentato via USB, a pochi metri dalle luci.
- Wi-Fi a 2,4 GHz, la stessa rete del PC.
- `arduino-cli` o Arduino IDE.

## Caricare il firmware

1. In `firmware/mergbw-bridge` copia `secrets.example.h` in `secrets.h` e scrivi nome e password del Wi-Fi
   (`secrets.h` è ignorato da git: non finisce mai nel repository).
2. Con la scheda collegata (sostituisci `COM3` con la tua porta):

```
arduino-cli core install esp32:esp32 --additional-urls https://espressif.github.io/arduino-esp32/package_esp32_index.json
arduino-cli lib install NimBLE-Arduino
arduino-cli compile --fqbn esp32:esp32:esp32 --board-options PartitionScheme=huge_app firmware/mergbw-bridge
arduino-cli upload -p COM3 --fqbn esp32:esp32:esp32 --board-options PartitionScheme=huge_app firmware/mergbw-bridge
```

Con l'IDE: scheda «ESP32 Dev Module», *Partition Scheme* «Huge APP».

## Aggiungere le luci

Chiudi l'app MeRGBW (una luce accetta un solo collegamento), accendi le luci e in **Casa smart → Aggiungi
dispositivi → Non lo so** cerca in rete: compaiono come «MeRGBW …». Poi «Aurora, metti le luci MeRGBW in blu».

Conviene riservare l'indirizzo dell'ESP32 nel router. Se cambia, **Aggiorna** lo ritrova.

## Cosa fa e cosa no

- Accensione, colore, luminosità, bianco (approssimato con il colore: non c'è un canale bianco).
- Le luci non raccontano bene il loro stato: Casa smart mostra l'ultimo comando inviato da Aurora, non quello
  dato con il telecomando.
- Effetti e modalità musica dell'app non sono ancora comandati.
- Il ponte non ha password, come le luci Magic Home: chi è nella tua rete di casa può comandare le luci.
  Non esporlo su internet.

## Se non va

- Apri `http://<indirizzo dell'ESP32>/lights`: se la lista è vuota la luce è spenta, lontana o già collegata al
  telefono.
- Il protocollo è quello ricostruito dai progetti open source
  [homebridge-mergbw](https://github.com/allwinlucious/homebridge-mergbw),
  [ha-mergbw-ble](https://github.com/StreckerCM/ha-mergbw-ble) e
  [ha-mergbw](https://github.com/davidanthoff/ha-mergbw); cambia un poco secondo il modello. I comandi sono
  costruiti in `SmartHome/MeRgbw.cs`: le correzioni non richiedono di ricaricare la scheda.
