# Circuiti: Aurora progetta, Velxio simula

Chiedi ad Aurora, per esempio: «progettami un circuito con Arduino Uno: un LED che lampeggia ogni secondo».

1. Il modello **sul PC** (Qwen4 in Strata o quello di Ollama, lo stesso dei documenti) scrive componenti, fili e programma:
   non consuma token online. (Il modello online riceve solo la tua richiesta, per capire che vuoi un circuito.)
2. Aurora controlla i collegamenti (pin inesistenti, componenti scollegati, cortocircuiti, LED senza resistenza).
3. Scarica il modello dalla memoria, avvia il simulatore [Velxio](https://github.com/davidmonterocrespo24/velxio)
   (AGPL) in Docker e compila il programma. Se non compila, fa una correzione.
4. **Avvia la simulazione** in un Edge (o Chrome) nascosto e confronta i risultati con quelli attesi: LED che
   lampeggiano, testo sul monitor seriale o sul display LCD, angolo dei servo, movimento dei motori passo-passo,
   tensioni e correnti sui voltmetri e amperometri, anche tenendo premuto un pulsante. Se qualcosa non torna, o il
   simulatore segnala troppa corrente, il modello corregge (fino a tre tentativi).
5. Salva il progetto in `Documenti\Aurora\Circuiti` (`.vlx` e un `.md` con componenti, collegamenti ed esito dei
   controlli) e apre Velxio nel browser: **Importa → scegli il file `.vlx` → Avvia**.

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

- Provato con l'interfaccia di Velxio avviata dai sorgenti e Arduino Uno; **non ancora con l'immagine Docker**, né con
  ESP32 e Pico, né con il modello vero sul PC.
- I risultati attesi li scrive il modello a partire dalla tua richiesta: leggi nel `.md` che cosa ha controllato.
- Schede: Arduino Uno, Nano, Mega, ESP32, ESP32-S3, ESP32-C3, Raspberry Pi Pico e Pico W, oppure nessuna.
- Componenti: tutti quelli di Velxio (transistor, mosfet, diodi, regolatori, op-amp, porte logiche, 74HC595, L293D,
  A4988, relè, motori passo-passo, servo, display LCD/OLED/TFT/e-paper, sensori, tastiere…). Velxio non ha il
  motore DC semplice. Il contenuto di OLED, TFT ed e-paper non viene controllato in automatico.
- STM32 e Raspberry Pi Linux in Velxio sono a pagamento e non sono usati.
- Solo bassa tensione. Una simulazione riuscita non garantisce il circuito reale.
