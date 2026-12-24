# Lezioni

Aurora OS → Lezioni: lezioni di livello universitario a diapositive, raccontate da Aurora.

## Cosa serve

- Il PC acceso e collegato, con il modello Qwen locale (le lezioni non usano le API gratuite).
- Per la voce: se il telefono ha una voce italiana che funziona senza rete usa quella, altrimenti Elsa (edge-tts sul
  PC: `pip install edge-tts`).
- Per gli schemi elettrici basta il disegnatore dei circuiti di Aurora (vedi [CIRCUITI.md](CIRCUITI.md)).

## Come si usa

- Scrivi l'argomento e tocca «Prepara la lezione», oppure chiedilo ad Aurora. La preparazione richiede tempo: il
  modello scrive una diapositiva alla volta, senza fretta: un PC lento può metterci anche ore. Qwen lascia la memoria
  due minuti dopo aver finito (o essersi fermato).
- «Spiegami qualcosa»: scatta una foto o scegli un'immagine, un PDF o un documento (fino a 8 MB).
- Durante la lezione: pausa, avanti e indietro, voce accesa o spenta, schermo intero.
- «Fai una domanda», a voce o scritta: la risposta è una diapositiva nuova, che resta in «Le tue domande».
- Alla fine il quiz. Le risposte sbagliate tornano in «Da ripassare» dopo 1, 3 e 7 giorni.

## Dove stanno le lezioni

Un file per lezione: nella cartella `lezioni` della memoria di Aurora, oppure, per quelle private, solo nella cartella
dati dell'agent sul PC. Le foto restano sul PC. Non c'è un numero massimo.

## Privacy e limiti

- Per gli argomenti normali il PC cerca le fonti sul web; per le lezioni private (documenti, foto con cose personali)
  no.
- Con la voce Elsa le frasi della lezione passano dal servizio vocale di Microsoft, anche per le lezioni private.
- La dettatura usa il riconoscimento vocale del dispositivo.
- Il modello può sbagliare: controlla le fonti, e lo schema ridisegnato da una foto confrontalo con la tua.
