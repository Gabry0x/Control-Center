# Aurora e Obsidian

La memoria di Aurora è una cartella di file Markdown: [Obsidian](https://obsidian.md) (gratis) la può aprire
direttamente per leggere, scrivere e collegare le note. Non servono plugin e l'agent non consuma nulla in più.

## Come si fa

1. Installa Obsidian sul PC da [obsidian.md/download](https://obsidian.md/download).
2. Trova la cartella della memoria: nell'app *Impostazioni → Aurora → Memoria* mostra quella in uso. Se non l'hai
   cambiata è `%LOCALAPPDATA%\PcControlCenter\jarvis\notes` (incolla il percorso in Esplora file).
3. In Obsidian scegli **Apri cartella come vault** e seleziona quella cartella.

Obsidian Sync non serve: se la cartella è su Google Drive o OneDrive, è già sincronizzata.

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
