# Aurora e Obsidian

La memoria di Aurora è una cartella di file Markdown: [Obsidian](https://obsidian.md) (gratis) la può aprire
direttamente per leggere, scrivere e collegare le note. Non servono plugin e l'agent non consuma nulla in più.

## Come si fa

1. Installa Obsidian sul PC da [obsidian.md/download](https://obsidian.md/download).
2. Trova la cartella della memoria: nell'app *Impostazioni → Aurora → Memoria* mostra quella in uso. Se non l'hai
   cambiata è `%LOCALAPPDATA%\PcControlCenter\jarvis\notes` (incolla il percorso in Esplora file).
3. In Obsidian scegli **Apri cartella come vault** e seleziona quella cartella.

Obsidian Sync non serve: se la cartella è su Google Drive o OneDrive, è già sincronizzata.

## Il grafo con i colori di Aurora

Dopo che hai aperto la cartella in Obsidian, l'agent le dà da solo l'aspetto di Aurora: cielo scuro, nodi luminosi e
un colore per area (profilo bianco, generale viola, personale rosa, università azzurro, progetti verde, preferenze
ambra, routine blu, conversazioni grigio).

- Lo fa **quando Obsidian è chiuso** (da aperto riscriverebbe le sue impostazioni): chiudilo e riavvia l'agent, oppure
  chiudilo e chiedi ad Aurora «sincronizza la memoria». Alla riapertura premi `Ctrl+G` per il grafo.
- Scrive solo nella cartella `.obsidian` (`graph.json`, `appearance.json`, `snippets/aurora.css`), mai nelle note.
  Le scelte che avevi già fatto restano; i file che c'erano sono copiati come `*.prima-di-aurora.json`.
- Lo fa una volta sola: quello che cambi dopo resta. Per rimetterlo, cancella `.obsidian/aurora-stile.json` (e
  `snippets/aurora.css` se l'hai modificato).
- Per spegnere solo l'aspetto: *Impostazioni → Aspetto → Frammenti CSS → aurora*. Se il grafo va a scatti, togli la
  riga `filter` dal file CSS (è l'alone luminoso).
- Non usa l'AI e non consuma token.

## Cosa sapere

- Ogni file si chiama come il titolo della nota, quindi i collegamenti `[[Titolo]]` e il grafo funzionano. Le note
  create prima vengono rinominate da sole la prima volta che l'agent le rilegge. Fa eccezione un titolo con
  caratteri che un file non può avere (`: / ? *` e simili): il nome li sostituisce e quel collegamento non si apre.
- Aurora collega da sola le note affini, così nel grafo non restano isolate: in fondo a ogni nota scrive una riga
  di `[[collegamenti]]` (titoli citati nel testo e parole rare in comune; una nota senza niente in comune si
  aggancia al profilo, o a un'altra della stessa area). Succede quando Aurora legge o salva la memoria; per farlo
  subito chiedile «sincronizza la memoria». La riga viene ricalcolata, quindi i collegamenti tuoi scrivili nel testo.
  Non usa l'AI e non consuma token.
- Aurora vede le note della cartella principale e delle sue sottocartelle dirette, non di quelle più in profondità.
- Le note che scrivi in Obsidian le legge anche Aurora, e le parti utili a una richiesta vengono inviate al modello
  AI che risponde. Non metterci password.
- Tieni le note brevi: Aurora legge solo l'inizio di quelle molto lunghe (circa 8000 caratteri) e, se ne modifica una,
  salva al massimo 4000 caratteri.
- Le proprietà di Obsidian (il blocco `---` in cima) restano anche quando Aurora aggiorna la nota.
- Le righe `stato:`, `scade:` e `fonte:` sotto il titolo le usa Aurora: lasciale lì.
