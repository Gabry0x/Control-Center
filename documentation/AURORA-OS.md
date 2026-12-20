# Aurora OS: guida passo passo

Questa guida spiega come installare e preparare tutto quello che serve per usare Aurora OS: l'agent sul PC, l'app sul
telefono o tablet, Ollama con i due modelli locali e le cartelle che Aurora può usare. Non serve saper programmare.

Aurora OS è la scheda dell'app con sei moduli: **Comandi**, **Ambienti**, **File**, **Documenti**, **Memoria** e
**Progetti**. Tutto si può fare anche parlando con Aurora normalmente.

---

## Cosa ti serve

| Cosa | Perché | Spazio |
|---|---|---|
| PC con Windows 10 o 11 (64 bit) | ci gira l'agent, che fa il lavoro | circa 150 MB |
| Telefono o tablet Android 8.0 o più recente | il pannello di controllo, e la voce di Aurora | circa 60 MB |
| Stessa rete Wi‑Fi di casa | app e PC parlano solo in rete locale (da fuori casa vedi [Fuori casa](FUORI-CASA.md)) | |
| [Ollama](https://ollama.com/download) (gratis) | fa girare i modelli sul PC, senza internet | circa 1 GB |
| Modello **gemma3:4b** | legge e riassume i documenti, trova scadenze e attività | circa 3,3 GB |
| Modello **embeddinggemma-2:270m** (EmbeddingGemma 2, solo testo) | ricerca per significato in File e Memoria | circa 0,35 GB |

I due modelli sono piccoli apposta: stanno in una scheda video da 6 GB e si caricano solo quando servono (si
scaricano dalla memoria 2 minuti dopo l'ultimo uso). Funzionano anche senza scheda video, solo più lenti.

---

## Passo 1. Installa l'agent sul PC

1. Apri la pagina [Releases](../../../releases) del progetto e scarica `PcControlCenter-Agent-Setup-x.y.z.exe`
   dell'ultima versione.
2. Fai doppio clic sul file e segui l'installazione (Avanti, Avanti, Fine).
3. In basso a destra, vicino all'orologio, compare l'icona dell'agent. Da ora parte da solo a ogni accensione.
4. Se Windows chiede se consentire l'accesso alla rete, scegli **solo reti private**.

> Se avevi già una versione precedente, installa la nuova sopra la vecchia: le impostazioni restano.

## Passo 2. Installa l'app e collega il PC

1. Sul telefono apri la stessa pagina Releases e scarica `PcControlCenter-x.y.z.apk`.
2. Aprilo e conferma l'installazione (Android può chiedere di consentire le app da questa fonte).
3. Sul PC fai **doppio clic sull'icona dell'agent**: compare un QR code.
4. Nell'app inquadra il QR. In alternativa: *Impostazioni → Account e collegamenti → Collega un altro PC* e scrivi il
   codice di 6 cifre.
5. In alto nella scheda **Aurora OS** deve comparire «PC online».

## Passo 3. Installa Ollama

Puoi farlo dall'app o a mano.

**Dall'app:** *Aurora OS → Documenti*. Se Ollama manca, la scheda del modello mostra **Installa Ollama**: premendolo
si apre sul PC la pagina di download.

**A mano:**

1. Sul PC vai su [ollama.com/download](https://ollama.com/download) e scarica la versione per Windows.
2. Esegui `OllamaSetup.exe` e completa l'installazione.
3. Ollama parte da solo e resta in background (icona a forma di lama vicino all'orologio). Ascolta solo sul PC
   (`127.0.0.1:11434`): nessun altro dispositivo in rete lo può usare.

> Serve una versione recente di Ollama, perché EmbeddingGemma 2 è uscito da poco. Se hai già Ollama da tempo,
> aggiornalo dall'icona (*Restart to update*) o reinstallalo.

## Passo 4. Scarica Gemma 3 4B (documenti)

**Dall'app:** *Aurora OS → Documenti*: la scheda del modello dice «Manca gemma3:4b» e offre **Scarica**. La
percentuale si aggiorna da sola; quando arriva a 100% la scheda diventa verde («pronto»).

**A mano:** apri il *Prompt dei comandi* sul PC e scrivi:

```
ollama pull gemma3:4b
```

Per provarlo: *Aurora OS → File*, cerca un PDF, toccalo e scegli **Riassumi, dati e scadenze, domande**.

## Passo 5. Scarica EmbeddingGemma 2 (ricerca per significato)

**Dall'app:** *Aurora OS → File → Cartelle autorizzate*. Sotto «Cerca anche per significato» c'è
**Scarica embeddinggemma-2:270m**. Dopo il download il PC prepara i file un po' alla volta (la riga dice «Preparo i file:
120 di 3.400») senza bloccare il computer.

**A mano:**

```
ollama pull embeddinggemma-2:270m
```

Da quel momento:

- in **File**, «quanto ho speso di corrente» trova anche «Enel_dicembre.pdf» (accanto al risultato c'è «Per
  significato»);
- in **Memoria** e quando chiedi ad Aurora «cosa sai di…», le note si trovano anche con parole diverse.

Per spegnerla basta togliere l'interruttore: i dati della ricerca per significato (file e Memoria) vengono cancellati.

## Passo 6. Scegli le cartelle che Aurora può usare

Aurora non guarda mai tutto il disco: cerca solo nelle cartelle che autorizzi tu.

1. *Aurora OS → File → Cartelle autorizzate → Aggiungi una cartella del PC*.
2. Sfoglia e scegli, per esempio, `Documenti` o una sottocartella. Il disco intero, la cartella utente e le cartelle
   di sistema non si possono scegliere.
3. L'indice si crea sul PC in pochi minuti (dipende da quanti file ci sono).

Interruttori nella stessa pagina:

- **Cerca anche dentro i file**: legge il testo di PDF, Word, Excel, PowerPoint e testi, sul PC.
- **Modifiche ai file** (spento all'inizio): rinomina, sposta, copia e Cestino. Anche acceso, il PC chiede conferma
  ogni volta e il Cestino è quello di Windows.
- **Aggiorna da solo** e **Cerca anche per significato**.

## Passo 7. La Memoria su Google Drive (consigliato)

Note e progetti di Aurora stanno nella sua cartella di memoria. Se la metti dentro Google Drive per desktop, hai
una copia anche sul cloud e su altri PC.

1. Installa [Google Drive per desktop](https://www.google.com/drive/download/) e accedi.
2. Nell'app: *Impostazioni → Aurora → Memoria* e scegli una cartella dentro Google Drive (es. `Il mio Drive\Aurora`).
3. I progetti finiscono in `progetti\progetti.json` nella stessa cartella, con un backup al giorno.

> Quello che salvi in Memoria (anche i riassunti dei documenti, se scegli **Salva in Memoria**) va quindi su Drive.
> Gli indici della ricerca file e della ricerca per significato restano invece solo sul PC.

## Passo 8. Prova i moduli

| Modulo | Nell'app | A voce ad Aurora |
|---|---|---|
| Comandi | *Aurora OS → Comandi*, scrivi o detta; sul PC **Ctrl+Alt+Spazio** | «apri Discord e Spotify», «chiudi tutto quello che riguarda il gaming» |
| Ambienti | *Aurora OS → Ambienti* | «attiva l'ambiente Lavoro», «salva le finestre come ambiente Studio» |
| File | *Aurora OS → File* | «cerca il file della bolletta», «apri il contratto d'affitto» |
| Documenti | *Aurora OS → Documenti* | «riassumi il bando», «quali scadenze ci sono nel contratto?» |
| Memoria | *Aurora OS → Memoria* | «ricordati che la palestra è alle 18», «cosa sai della mia assicurazione?» |
| Progetti | *Aurora OS → Progetti* | «aggiungi alla tesi rileggere il capitolo 3 entro venerdì», «cosa devo fare questa settimana?» |

Il buongiorno («Aurora buongiorno», «che abbiamo oggi?») dice anche le attività dei progetti in ritardo o in
scadenza oggi e domani.

---

## Privacy: cosa resta sul PC e cosa no

- File e documenti vengono letti **solo sul PC**, e solo nelle cartelle autorizzate.
- Mandare un documento all'AI online (ChatGPT o Gemini) è **spento**: lo puoi fare una volta per volta, e il PC chiede
  conferma dicendo quale documento e a quale servizio.
- Nei registri dell'agent non finiscono testi dei documenti, percorsi completi o testi delle conferme.
- Ogni indice locale si può cancellare: *Aurora OS → File → Cartelle autorizzate → Cancella l'indice* cancella
  l'indice dei file e i dati della ricerca per significato (anche quelli della Memoria); si ricreano da soli.
- Aurora non cambia progetti, scadenze o attività senza mostrarti prima cosa cambia e aspettare il tuo sì.

## Se qualcosa non va

| Problema | Cosa fare |
|---|---|
| «Serve Ollama sul PC» anche dopo averlo installato | Controlla che l'icona di Ollama ci sia vicino all'orologio; se no, avvialo dal menu Start. Poi riapri la pagina. |
| Il download del modello si ferma con un errore | Controlla la connessione e lo spazio su disco, poi premi di nuovo Scarica (oppure usa `ollama pull …`). |
| I riassunti sono molto lenti | È normale la prima volta (il modello si carica). Chiudi i giochi pesanti: liberano la memoria della scheda video. |
| La ricerca per significato non trova niente | Aspetta che la riga dica «Attiva su … file»; i file senza testo (foto, video) si trovano solo per nome e cartella. |
| L'app dice «PC non collegato» | PC acceso, agent avviato, stessa rete Wi‑Fi. Se serve, ricollega col QR (Passo 2). |

Per tornare indietro: disinstalla Ollama da *Impostazioni di Windows → App* e cancella gli indici dall'app. Le tue
note e i tuoi file non vengono toccati.
