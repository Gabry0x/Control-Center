# Circuiti: Aurora progetta, Velxio simula

Chiedi ad Aurora, per esempio: «progettami un circuito con Arduino Uno: un LED che lampeggia ogni secondo».

1. Il modello **sul PC** (Qwen4 in Strata o quello di Ollama, lo stesso dei documenti) scrive componenti, fili e programma:
   non consuma token online. (Il modello online riceve solo la tua richiesta, per capire che vuoi un circuito.)
2. Aurora controlla i collegamenti (pin inesistenti, componenti scollegati, cortocircuiti, LED senza resistenza).
3. Scarica il modello dalla memoria, avvia il simulatore [Velxio](https://github.com/davidmonterocrespo24/velxio)
   (AGPL) in Docker e compila il programma. Se non compila, fa una correzione.
4. Salva il progetto in `Documenti\Aurora\Circuiti` (`.vlx` e un elenco `.md`) e apre Velxio nel browser:
   **Importa → scegli il file `.vlx` → Avvia**.

Il simulatore e il modello grande non girano mai insieme: Aurora ferma Velxio prima di ricaricare il modello,
oppure quando dici «chiudi il simulatore».

## Installazione (una volta sola)

1. Installa [Docker Desktop](https://www.docker.com/products/docker-desktop/) (4.37 o più recente).
2. In PowerShell (scarica alcuni GB; il simulatore è visibile solo dal tuo PC):

```powershell
docker run -d --name velxio -p 127.0.0.1:3080:80 -v velxio-data:/app/data -v velxio-arduino-libs:/root/.arduino15 -v velxio-arduino-user-libs:/root/Arduino -v velxio-ccache:/var/cache/ccache -v velxio-build:/var/lib/velxio-build ghcr.io/davidmonterocrespo24/velxio:master
docker stop velxio
```

## Limiti

- **Non ancora provato con un Velxio vero**: finora solo con un simulatore finto nei test.
- Aurora **non verifica da sola che il circuito faccia quello che hai chiesto**: lo guardi tu nel simulatore.
- Schede: Arduino Uno, Nano, Mega ed ESP32 DevKit (anche nessuna scheda, con alimentatore o generatore).
- Componenti: resistenze, condensatori, induttanze, diodi, LED, pulsanti, potenziometri, buzzer, servo, sensori
  (DHT22, HC-SR04, PIR, NTC, fotoresistenza), display OLED e LCD I2C.
- Solo bassa tensione. Una simulazione riuscita non garantisce il circuito reale.
