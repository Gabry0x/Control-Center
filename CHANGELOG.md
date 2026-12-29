# Changelog

Tutte le versioni di PC Control Center (agent Windows + app Android), dalla prima alla più recente.
Formato [Keep a Changelog](https://keepachangelog.com/it/1.1.0/), versionamento [SemVer](https://semver.org/lang/it/).
Ogni versione indica le pull request da cui viene; il link sul numero porta alla release su GitHub.

## [4.9.13] - 2026-12-29

- **«Spegni il led» non usa più l'AI.** Se hai una sola luce Aurora la comanda subito, se sono di più chiede quale,
  senza consumare token. Capisce anche «puoi spegnere…», «mi accendi…».
- Quando per la casa serve davvero il modello, gli arrivano solo gli strumenti della casa e i nomi dei dispositivi.

## [4.9.12] - 2026-12-28

- **Smart Life non si scollega più** dopo un paio d'ore (app e PC): il rinnovo dell'accesso veniva letto nel
  formato sbagliato. Dopo l'aggiornamento va ricollegato un'ultima volta.
- **Colori a piacere.** Accanto ai colori pronti c'è un cerchio arcobaleno: apre la ruota dei colori, con la
  luminosità e l'anteprima. Vale per le luci di Casa smart, il colore principale dell'app, le sezioni e i pulsanti.

## [4.9.11] - 2026-12-28

### Corretto
- **Le preferenze salvate ora si vedono.** «Ricorda che uso Chrome» finiva in un file interno che l'app non mostrava.
  Ora sta nella nota «Preferenze operative» (area Preferenze), che puoi leggere, correggere e cancellare; quelle
  già salvate ci vengono spostate da sole.
- **Collegamenti tra le note più sensati.** Una sola parola in comune non basta più (le «uscite» di una scheda non sono
  le uscite con gli amici) e una nota che non c'entra con nessuna resta da sola.

### Aggiunto
- Scheda **Note**: accanto al grafo c'è la vista **Elenco**, con tutte le note e quello che Aurora ha imparato
  («Rivedi»).

## Versioni in breve

| Versione | Data | Cosa cambia |
|---|---|---|
| [4.9.13](#4913---2026-12-29) | 2026-12-29 | Luci senza sprechi di token: «spegni il led» non usa più l'AI |
| [4.9.12](#4912---2026-12-28) | 2026-12-28 | Smart Life non si scollega più dopo un paio d'ore; colori a piacere |
| [4.9.11](#4911---2026-12-28) | 2026-12-28 | Le preferenze si vedono e le Note hanno la vista Elenco; collegamenti più sensati |
| [4.9.10](#4910---2026-12-28) | 2026-12-28 | «Cerca nel mio browser»: Aurora apre la ricerca direttamente nel tuo |
| [4.9.9](#499---2026-12-28) | 2026-12-28 | Il server si aggiorna chiedendolo ad Aurora; in casa l'app lo ritrova se cambia indirizzo |
| [4.9.8](#498---2026-12-28) | 2026-12-28 | Casa smart più stabile, Smart Life con un solo telefono, luci MeRGBW con ESP32 |
| [4.9.7](#497---2026-12-27) | 2026-12-27 | Se un sito non si vede nel browser di Aurora, ti propone di aprirlo nel tuo |
| [4.9.6](#496---2026-12-27) | 2026-12-27 | Aggiornamento dell'app più leggero e che riprende se cade; il server ritenta un aggiornamento interrotto; accesso a mano nel browser di Aurora |
| [4.9.5](#495---2026-12-27) | 2026-12-27 | Progetti e piani in una pagina; orari e pause a voce, cambio di progetto |
| [4.9.4](#494---2026-12-27) | 2026-12-27 | Aurora organizza studio e lavoro (piani con orari, PC preparato, sessioni); niente più suoni del microfono in continuazione |
| [4.9.3](#493---2026-12-27) | 2026-12-27 | Parlare con Aurora: botta e risposta, «basta» per fermarla, basta il nome |
| [4.9.2](#492---2026-12-27) | 2026-12-27 | «Controlla ora» non resta più bloccato |
| [4.9.1](#491---2026-12-27) | 2026-12-27 | A PC spento i suoi comandi sono grigi, con il pulsante Accendi |
| [4.9.0](#490---2026-12-27) | 2026-12-27 | Aurora sul server Linux, sempre accesa anche a PC spento |
| [4.8.10](#4810---2026-12-26) | 2026-12-26 | La nuova personalità di Aurora, in un file che puoi modificare |
| [4.8.9](#489---2026-12-26) | 2026-12-26 | Il browser di Aurora aggiunge al carrello; lo schermo abbassato si rialza anche con una finestra aperta |
| [4.8.8](#488---2026-12-26) | 2026-12-26 | Aurora cerca su Amazon e sugli altri siti nel suo browser, e la finestra resta aperta; sopra le risposte, modello e token |
| [4.8.7](#487---2026-12-26) | 2026-12-26 | Aurora usa il browser: legge i siti, compila moduli, chiede conferma a voce o col tasto; la voce di Elsa parte prima dopo una pausa |
| [4.8.6](#486---2026-12-25) | 2026-12-25 | Documenti: carichi file e foto dal telefono al PC; Lezioni: Aurora non più tagliata in basso |
| [4.8.5](#485---2026-12-25) | 2026-12-25 | Le note rinominate si aprono di nuovo dall'app |
| [4.8.4](#484---2026-12-25) | 2026-12-25 | Conversazioni salvate con l'argomento; Lezioni: Qwen esce dalla memoria, voce scelta nell'app, Aurora non più coperta |
| [4.8.2](#482---2026-12-24) | 2026-12-24 | Lezioni e documenti non fermano più la prova di un circuito |
| [4.8.1](#481---2026-12-24) | 2026-12-24 | Le Lezioni non si fermano più dopo 15 minuti |
| [4.8.0](#480---2026-12-24) | 2026-12-24 | Codici sconto e offerte chiesti ad Aurora |
| [4.7.3](#473---2026-12-24) | 2026-12-24 | Frigo: dalla fotocamera si torna alla lista |
| [4.7.2](#472---2026-12-24) | 2026-12-24 | Frigo: le «/» della data di scadenza si mettono da sole |
| [4.7.1](#471---2026-12-24) | 2026-12-24 | Le Lezioni si aprono subito e dicono se l'agent sul PC è vecchio |
| [4.7.0](#470---2026-12-24) | 2026-12-24 | Lezioni universitarie spiegate da Aurora; circuiti modificabili a voce, libreria e allenatore di montaggio; nuova interfaccia di Aurora OS |
| [4.6.4](#464---2026-12-24) | 2026-12-24 | Sul telefono la scheda «Schema» dei circuiti non è più bianca |
| [4.6.3](#463---2026-12-24) | 2026-12-24 | Amplificatori, filtri, oscillatori e altra elettronica analogica |
| [4.6.2](#462---2026-12-23) | 2026-12-23 | Schema dei circuiti più chiaro, zoom sul telefono, anteprima e modifiche |
| [4.6.1](#461---2026-12-23) | 2026-12-23 | Il simulatore dei circuiti anche su un secondo PC |
| [4.6.0](#460---2026-12-22) | 2026-12-22 | Aurora progetta e simula circuiti, lavori pesanti su Kaggle |
| [4.5.2](#452---2026-12-22) | 2026-12-22 | Il widget Note non è più vuoto |
| [4.5.1](#451---2026-12-22) | 2026-12-22 | Temperature del PC corrette, grafo delle note come in Obsidian, widget Posta e Calendario |
| [4.5.0](#450---2026-12-22) | 2026-12-22 | Nuovo design: Home, briefing sullo schermo, grafo delle note, Sezioni |
| [4.4.2](#442---2026-12-22) | 2026-12-22 | Il grafo di Obsidian con l'aspetto di Aurora |
| [4.4.1](#441---2026-12-22) | 2026-12-22 | Le note di Aurora collegate tra loro |
| [4.4.0](#440---2026-12-22) | 2026-12-22 | «Annulla» e Aurora che guarda lo schermo |
| [4.3.2](#432---2026-12-22) | 2026-12-22 | La memoria di Aurora si apre in Obsidian |
| [4.3.1](#431---2026-12-22) | 2026-12-22 | Aurora aspetta che il modello sul PC si avvii |
| [4.3.0](#430---2026-12-21) | 2026-12-21 | Qwen4 35B sul PC per documenti, email e note private, foto |
| [4.2.2](#422---2026-12-21) | 2026-12-21 | La chat di Aurora non si chiude più quando scrivi |
| [4.2.1](#421---2026-12-21) | 2026-12-21 | Schermo sempre acceso, luminosità al minimo quando non lo tocchi |
| [4.2.0](#420---2026-12-21) | 2026-12-21 | Scadenze del frigo, frasi tue per Aurora, «mandamelo sul telefono» |
| [4.1.1](#411---2026-12-20) | 2026-12-20 | Si possono scegliere i file .json di Firebase |
| [4.1.0](#410---2026-12-20) | 2026-12-20 | Notifiche sul telefono: promemoria, briefing, email, appuntamenti |
| [4.0.1](#401---2026-12-20) | 2026-12-20 | Foto per significato, un modello alla volta |
| [4.0.0](#400---2026-12-20) | 2026-12-20 | Aurora OS: Comandi, Ambienti, File, Documenti, Memoria, Progetti |
| [3.0.3](#303---2026-12-19) | 2026-12-19 | Sensori del PC da LibreHardwareMonitor |
| [3.0.2](#302---2026-12-19) | 2026-12-19 | Smart Life fuori casa e con il PC spento |
| [3.0.1](#301---2026-12-19) | 2026-12-19 | Sonar nel nuovo look |
| [3.0.0](#300---2026-12-19) | 2026-12-19 | Nuovo look dei widget della Home, mappa in rilievo 3D |
| [2.11.2](#2112---2026-12-19) | 2026-12-19 | Impostazioni riordinate in una pagina con ricerca |
| [2.11.1](#2111---2026-12-18) | 2026-12-18 | Nuovo telefono o tablet pronto con un QR |
| [2.11.0](#2110---2026-12-18) | 2026-12-18 | Fuori casa con Tailscale, ChatGPT primo motore, nuova icona, casa smart guidata |
| [2.10.4](#2104---2026-12-17) | 2026-12-17 | Meno token, ricerche approfondite, nuovo aspetto di Aurora |
| [2.10.3](#2103---2026-12-17) | 2026-12-17 | Briefing della giornata e risposte più veloci |
| [2.10.2](#2102---2026-12-15) | 2026-12-15 | Voce Elsa più decisa |
| [2.10.1](#2101---2026-12-15) | 2026-12-15 | Riserva FreeLLMAPI più rapida |
| [2.10.0](#2100---2026-12-15) | 2026-12-15 | Gmail e Google Calendar in Aurora |
| [2.9.6](#296---2026-12-15) | 2026-12-15 | Spotify sul PC, richieste di una parola, errori chiari |
| [2.9.5](#295---2026-12-15) | 2026-12-15 | Correzione «thought signature» di Gemini |
| [2.9.4](#294---2026-12-14) | 2026-12-14 | Spotify suona il brano chiesto |
| [2.9.3](#293---2026-12-14) | 2026-12-14 | Scelta dei modelli dall'elenco |
| [2.9.2](#292---2026-12-14) | 2026-12-14 | Modello in base alla richiesta, voce dalla prima frase |
| [2.9.1](#291---2026-12-14) | 2026-12-14 | Profilo diviso per sezioni |
| [2.9.0](#290---2026-12-14) | 2026-12-14 | Memoria centrale su Drive |
| [2.8.8](#288---2026-12-14) | 2026-12-14 | Meno token e memoria a lungo termine |
| [2.8.7](#287---2026-12-14) | 2026-12-14 | Ricerche web vere e musica su Spotify |
| [2.8.6](#286---2026-12-14) | 2026-12-14 | Riserva dopo 15 s di silenzio di Gemini |
| [2.8.5](#285---2026-12-14) | 2026-12-14 | Interfaccia olografica di Aurora |
| [2.8.4](#284---2026-12-14) | 2026-12-14 | Riserva anche con Gemini sovraccarico |
| [2.8.3](#283---2026-12-14) | 2026-12-14 | FreeLLMAPI predefinito, README con immagini |
| [2.8.2](#282---2026-12-14) | 2026-12-14 | FreeLLMAPI come riserva o motore |
| [2.8.1](#281---2026-12-14) | 2026-12-14 | JARVIS diventa Aurora, «Aurora, svegliati» |
| [2.8.0](#280---2026-12-14) | 2026-12-14 | JARVIS torna, con Gemini |
| [2.7.1](#271---2026-11-26) | 2026-11-26 | Account Smart Life e TP-Link |
| [2.7.0](#270---2026-11-26) | 2026-11-26 | Casa smart |
| [2.6.1](#261---2026-11-25) | 2026-11-25 | Meteo, VU meter di Sonar, widget che si adattano |
| [2.6.0](#260---2026-11-25) | 2026-11-25 | Interfaccia olografica e mappa del paese |
| [2.5.0](#250---2026-11-25) | 2026-11-25 | Aggiornamenti automatici e Home modulare |
| [2.4.0](#240---2026-11-25) | 2026-11-25 | JARVIS rimosso per la RAM |
| [2.3.3](#233---2026-11-25) | 2026-11-25 | Correzioni FreeLLMAPI e Ollama |
| [2.3.2](#232---2026-11-25) | 2026-11-25 | Widget «not available» corretti |
| [2.3.1](#231---2026-11-25) | 2026-11-25 | Limiti FreeLLMAPI esauriti |
| [2.3.0](#230---2026-11-25) | 2026-11-25 | Revisione completa di JARVIS |
| [2.2.6](#226---2026-11-25) | 2026-11-25 | Streaming e frasi di risveglio |
| [2.2.5](#225---2026-11-25) | 2026-11-25 | Chat JARVIS sul tablet al risveglio |
| [2.2.4](#224---2026-11-24) | 2026-11-24 | Voce Kokoro |
| [2.2.3](#223---2026-11-24) | 2026-11-24 | Voce Piper |
| [2.2.2](#222---2026-11-24) | 2026-11-24 | Voce Azure e diagnostica |
| [2.1.0](#210---2026-11-24) | 2026-11-24 | Voce di JARVIS sul PC |
| [2.0.0](#200---2026-11-24) | 2026-11-24 | JARVIS, fase 1 |
| [1.3.1](#131---2026-11-24) | 2026-11-24 | Spotify stabile, schermo intero |
| [1.3.0](#130---2026-11-24) | 2026-11-24 | Spotify Web API, icone reali, stile neon |
| [1.2.0](#120---2026-11-24) | 2026-11-24 | Mixer Sonar e Home in italiano |
| [1.1.0](#110---2026-11-24) | 2026-11-24 | Nuova Home con Spotify |
| [1.0.0](#100---2026-11-24) | 2026-11-24 | Prima versione |

## [4.9.10] - 2026-12-28

### Aggiunto
- «Cerca … nel mio browser» (o «nel Chrome del computer»): Aurora apre subito la ricerca nel browser predefinito del tuo
  PC, dentro il negozio se lo nomini, senza aprire prima il suo. Di base continua a usare il suo.

## [4.9.9] - 2026-12-28

### Aggiunto
- **"Aurora, aggiorna il server"**: il server Linux passa all'ultima versione senza entrare in SSH, e avvisa con una
  notifica quando ha finito.

### Corretto
- **In casa l'app ritrova il server o il PC** anche se il router gli ha dato un indirizzo nuovo (per esempio dopo un
  riavvio), senza rifare il QR.

## [4.9.8] - 2026-12-28

- **Luci MeRGBW** (Bluetooth) in Casa smart, tramite un ESP32 che fa da ponte
  (`firmware/mergbw-bridge`, guida in `documentation/MERGBW.md`): accensione, colore, luminosità, anche a voce.
  Provato solo con un ponte simulato, non ancora su luci vere.
- **Smart Life con un solo telefono**: il QR di collegamento si può inviare a un altro schermo o salvare
  tra le immagini.
- **Casa smart più stabile**: l'interruttore non si rispegne più mentre la luce si sta accendendo, gli stati si
  rileggono da soli, l'app si ricollega subito quando la riapri, un calo di rete non fa sparire i comandi e
  l'accesso Smart Life del PC non si rinnova più due volte insieme.

## [4.9.7] - 2026-12-27

### Aggiunto
- Se un sito non fa vedere niente al browser di Aurora (nessun risultato, errori, controlli «non sono un robot»), Aurora
  chiede se aprire la ricerca nel browser del tuo computer. Rispondi «sì»: si apre la ricerca dentro il negozio (Amazon, Temu…) e la vedi tu lì (Aurora non può leggerla).

## [4.9.6] - 2026-12-27

### Aggiunto
- Server Linux: «mandamelo sul PC» (anche insieme alla richiesta, «cerca … e mandamelo sul PC») apre sul tuo PC la
  pagina trovata, invece di aprirla solo nel browser del server.
- «Accedi a mano» (o «accedi a mano a Temu»): apre il profilo del browser di Aurora in una finestra normale, non comandata
  da Aurora, dove fai tu l'accesso, anche con Google (nel browser comandato Google risponde «This browser or app may not
  be secure»). Quando hai finito chiudi la finestra: l'accesso resta per le ricerche di Aurora. Sul server Linux il
  pulsante «Browser di Aurora» della pagina apre questa finestra.

### Corretto
- Aggiornamento dell'app: l'APK arriva direttamente da GitHub (dal PC se GitHub non risponde) e un download
  interrotto riprende da dove si era fermato, invece di fallire con un errore di rete.
- APK circa dimezzato (33 MB invece di 68): tolte le librerie per processori x86, inutili su telefoni e tablet.
- Server Linux: se il build di un aggiornamento si interrompe, `update.sh` lo ritenta al giro dopo.
- Se dopo la sua risposta continui il discorso, Aurora non ti ignora più: il telefono non scarta più le frasi che non
  sono comandi o domande, decide l'AI guardando la conversazione (una frase detta ad altri ora le arriva).

## [4.9.5] - 2026-12-27

### Aggiunto
- Orari detti a voce: «facciamo dalle 11 alle 12 meno un quarto», «fino alle 18», «per 45 minuti», anche prima di confermare il piano.
- Pause: dentro le sessioni lunghe (50 minuti di lavoro, 10 di stacco, modificabili), «faccio una pausa» e «riprendo»; pranzo tenuto libero nei piani.
- Cambio di progetto a voce («adesso facciamo Fisica») o con «Facciamo questo»: il lavoro lasciato a metà torna in calendario.

### Modificato
- Aurora OS: Progetti e Piani sono una sola pagina; i passi di un piano diventano attività del progetto.

## [4.9.4] - 2026-12-27

### Aggiunto
- **Piani e sessioni**: dici cosa devi fare ed entro quando (o «ho due ore e sono disperso») e Aurora spezza il lavoro,
  trova gli orari liberi, li scrive nel calendario con i promemoria e cerca i materiali tra i tuoi file (anche per
  significato, con EmbeddingGemma). Chiede un solo «vai», a voce, scritto o col pulsante.
- **PC preparato**: «iniziamo» apre app, file e ricerche che servono e chiude il resto (chiude come la X: se un'app chiede
  di salvare resta aperta). Prima legge cosa farà; «rimetti come prima» riapre.
- **Cambi a voce**: «ho finito», «mi serve più tempo», «spostalo a domani», «cosa faccio adesso?» funzionano senza AI; la
  settimana si riorganizza. Gli avvisi dicono quando un piano non ci sta più.
- Le stime di Aurora si adattano ai tempi reali; confronto delle fonti nelle ricerche.
- Pagina **Aurora OS → Piani** e schede in chat, su telefono e tablet.

### Corretto
- Chiudere un'app non la forza più se sta chiedendo di salvare.
- Niente più suoni del microfono in continuazione («ta-tan, tu-tun»): in attesa di «Aurora» e mentre parla l'app legge il
  microfono da sé, in un'unica sessione silenziosa (Android 13 o successivo). Dove non si può, l'interruzione a voce resta
  spenta.

## [4.9.3] - 2026-12-27

### Modificato
- **Parlare con Aurora con meno tocchi** (telefono e tablet; va aggiornato anche l'agent sul PC):
  - dopo la risposta a una richiesta a voce ti ascolta ancora per qualche secondo, senza «Aurora, svegliati»; «basta» o
    «grazie» chiudono;
  - mentre parla la fermi dicendo «basta» o «Aurora» (con l'orecchio acceso e l'italiano offline; sperimentale);
  - per chiamarla basta il nome all'inizio della frase: «Aurora, accendi la luce»;
  - la sua voce rientrata nel microfono viene scartata, e le frasi dette ad altre persone vengono ignorate.

## [4.9.2] - 2026-12-27

### Corretto
- **Controlla ora** non resta più su «Controllo…»: mentre scarica lo dice, e un download che si ferma dà errore
  invece di aspettare per sempre.

## [4.9.1] - 2026-12-27

### Aggiunto
- Con il server Linux, quando il PC principale è spento i suoi comandi nell'app diventano **grigi**, con scritto
  «PC spento», e in alto c'è il pulsante **Accendi**.

## [4.9.0] - 2026-12-27

### Aggiunto
- **Copia sul server** di chiavi, accessi e impostazioni con un comando, e **pagina del server** con password per
  scegliere tra il browser di Aurora e Velxio.
- **Aurora sul server Linux** (Docker): sempre accesa anche a PC spento, con ricerche, browser e memoria; il PC
  principale, quando è acceso, fa volume, Sonar, Spotify, app, macro, file e modelli locali. Accensione del PC a
  distanza, vista dal vivo del browser, Google Drive con rclone, aggiornamento automatico dalle release.
  Guida: [documentation/SERVER-LINUX.md](documentation/SERVER-LINUX.md).

### Cambiato
- Su Linux le chiavi e i token salvati dall'agent sono ora cifrati.

## [4.8.10] - 2026-12-26

Aggiornare l'agent.

### Cambiato

- Aurora ha una personalità nuova: elegante, diretta, con ironia sottile; non ti dà ragione per forza, segnala problemi e
  cose in sospeso e può approfondire quando il problema lo richiede.
- Il carattere sta in `sistema/personalita.md` nella cartella di memoria: lo modifichi e vale dalla richiesta successiva.
  Conferme e regole di sicurezza restano fuori dal file.

## [4.8.9] - 2026-12-26

Aggiornare l'agent e l'app.

### Corretto

- Il browser di Aurora vede il pulsante «Aggiungi al carrello» anche nelle pagine piene di menu, come quelle di Amazon, e
  lo preme senza chiedere conferma (non invia e non spende nulla). Ha più passi per finire (25 invece di 15) e, se la
  finestra si chiude, si ferma e lo dice.
- «Qual è il mouse migliore?»: confronta voto e numero di recensioni dall'elenco dei risultati e, se i passi finiscono,
  risponde con quello che ha trovato.
- Qualsiasi compito nel browser: se si blocca (passi o tempo finiti, errore della pagina, modello che non risponde) ti
  risponde con il risultato migliore trovato. Si blocca anche meno: riprova il modello, riapre la finestra se si è
  chiusa e si accorge se sta ripetendo la stessa mossa.
- «Schermo sempre acceso»: con lo schermo abbassato il tocco lo rialza anche quando sopra c'è una finestra, come quella
  del browser o una conferma. Una domanda di Aurora lo rialza da sola.

## [4.8.8] - 2026-12-26

Aggiornare l'agent e l'app.

### Aggiunto

- Sopra ogni risposta di Aurora, in piccolo, il modello che l'ha scritta e i token consumati dall'intera richiesta
  (anche i passaggi con gli strumenti). Se ha risposto la riserva lo dice; i comandi fatti sul PC sono a 0 token.
  Se il servizio non comunica i token si vede solo il modello.

### Corretto

- «Cercami … su Amazon» (o eBay, Booking e altri siti) usa il browser di Aurora e non apre più il tuo Chrome.
- La finestra del browser di Aurora non si chiude più da sola: resta aperta per guardare la pagina o fare l'accesso,
  e la chiudi tu. Con «apri il tuo browser» la apri per accedere ai tuoi account.

## [4.8.7] - 2026-12-26

Aggiornare l'agent e l'app.

### Aggiunto

- Aurora usa il browser: «cerca su Amazon…», «compila il modulo su…». Guida Chrome (o Edge, se Chrome manca) già
  installato sul PC, in una finestra visibile con un profilo suo; non serve installare nulla e a riposo non usa memoria.
- Prima di inviare qualcosa chiede conferma, sul telefono con sito, dati e foto della pagina: rispondi col tasto o a
  voce («sì», «no»). Password, carte e documenti li scrivi tu, e il pagamento lo premi tu.
- Davanti a un captcha si ferma: lo risolvi tu, dici «fatto» e continua.
- Sul telefono e sul tablet vedi cosa sta facendo (pagina, passi e «Ferma») e alla fine la risposta, in verticale e in
  orizzontale.
- Dettagli in [documentation/BROWSER.md](documentation/BROWSER.md).

### Migliorato

- Voce di Elsa: il motore vocale sul PC si accende appena fai una richiesta anche dopo più di mezz'ora di pausa o dopo
  un riavvio (se l'hai usata nell'ultima settimana), così la prima frase non aspetta l'avvio di Python.
- Lezioni: meno cose inventate. Qwen rilegge ogni diapositiva (e la risposta alle tue domande), cerca sul web quello
  di cui dubita e corregge o toglie; rifà il quiz senza vedere le risposte e scarta le domande che non tornano. Se non
  riesce a controllare, lo scrive nella lezione. Prepararla richiede più tempo.

## [4.8.6] - 2026-12-25

Aggiornare l'app e l'agent.

### Aggiunto

- Aurora OS → Documenti: «Scegli file» e «Scatta foto» caricano documenti e foto dal telefono o dal tablet sul PC
  (PDF, Word, PowerPoint, Excel, testo e immagini, fino a 20 MB). Scegli nome e cartella tra quelle autorizzate
  (di base «Dal telefono»); non sovrascrive mai un file e il contenuto resta sul PC.
- Il file caricato è subito selezionato per riassunto, scadenze o domande, e gli ultimi caricati restano in elenco.
  Sul tablet la pagina va su due colonne.

### Corretto

- Lezioni: Aurora e il testo in basso non finiscono più fuori dallo schermo. La schermata non è più una finestra sopra
  l'app, che risultava spostata in giù di quanto è alta la barra dell'ora.
- Lezioni: la frase sotto Aurora si ferma a tre righe con i puntini, senza righe tagliate a metà.

## [4.8.5] - 2026-12-25

Aggiornare l'agent sul PC e l'app.

### Corretto

- Note sul telefono o sul tablet: dopo «sincronizza la memoria» toccare una nota rinominata non dà più «Non riesco a
  leggere la nota»: il grafo si aggiorna con i nomi nuovi.
- Note con «..» nel titolo: ora si aprono.

## [4.8.4] - 2026-12-25

Aggiornare l'agent sul PC e l'app.

### Modificato

- Memoria: le conversazioni salvate si chiamano con l'argomento (per esempio «Progetto circuito Arduino») e non più
  «Conversazioni del» con la data; la data resta solo se non si capisce l'argomento.
- Memoria: «sincronizza la memoria» dà un titolo anche alle conversazioni già salvate con la data.

### Corretto

- Lezioni: con una lezione aperta sul telefono o sul tablet, Qwen restava caricato sul PC. Ora esce dalla memoria dopo
  2 minuti senza richieste; una domanda fatta più tardi aspetta che si ricarichi.
- Lezioni: ora leggono con la voce scelta nell'app, come le risposte di Aurora, anche se sul telefono c'è una voce
  offline (per questa serve aggiornare l'app).
- Lezioni sul telefono: Aurora in basso non finisce più sotto la barra di navigazione (serve aggiornare l'app).

## [4.8.2] - 2026-12-24

Aggiornare l'agent sul PC.

### Corretto

- Qwen: mentre prova un circuito nel simulatore, le altre richieste (lezioni, documenti) aspettano il loro turno invece
  di spegnergli il simulatore a metà.

## [4.8.1] - 2026-12-24

Aggiornare sia l'agent sul PC sia l'app.

### Corretto

- Lezioni: non si fermano più se il PC ci mette più di 15 minuti a scrivere una diapositiva (o 10 per una risposta):
  Qwen continua finché non c'è un errore vero.
- Lezioni: una diapositiva uscita illeggibile viene riscritta una volta, invece di far fallire tutta la lezione.

## [4.8.0] - 2026-12-24

Aggiornare l'agent sul PC e l'app.

### Aggiunto

- «Cercami codici sconto per Temu» (o per qualsiasi negozio): il PC cerca sul web codici e offerte del periodo e per
  ognuno dice sconto, condizioni, scadenza, fonte e quanto è affidabile. Nell'app ogni codice ha il tasto «Copia».
- Un codice viene riportato solo se è scritto in una pagina; quelli scaduti o non databili vengono scartati. Nessuno
  può garantire che funzioni finché non lo provi al pagamento.
- Nessuna API online: se Qwen sul PC risponde, aiuta a leggere le condizioni. Fuori esce solo il nome del negozio
  nelle parole cercate.

## [4.7.3] - 2026-12-24

Aggiornare l'app.

### Corretto

- Frigo: con la fotocamera aperta si torna alla lista, con «indietro» o con la ✕ (l'immagine della fotocamera poteva coprire i pulsanti). Uscendo dalla sezione la scansione si chiude: rientrando c'è di nuovo la lista, non la fotocamera.

## [4.7.2] - 2026-12-24

Aggiornare l'app.

### Corretto

- Frigo: scrivendo a mano la data di scadenza, le «/» si mettono da sole (il tastierino numerico di molti telefoni non ha il tasto). Basta digitare le cifre: «28122026» diventa «28/12/2026».

## [4.7.1] - 2026-12-24

Aggiornare l'app. Le Lezioni chiedono un agent sul PC alla 4.7.0 o successiva.

### Corretto

- Lezioni: il riquadro le apre subito, senza la schermata con «Apri le lezioni» in mezzo.
- Lezioni: se l'agent sul PC è vecchio, invece di «Agent error 404» l'app dice di aggiornarlo.
- Lezioni: se non ne hai ancora nessuna, l'elenco «Le tue lezioni» lo dice.

## [4.7.0] - 2026-12-24

Aggiornare sia l'agent sul PC sia l'app.

### Aggiunto

- Circuiti: si possono modificare a voce anche quelli già salvati («nel circuito del semaforo metti una resistenza più
  grande»).
- Circuiti: libreria a voce. «Che circuiti ho?», «apri quello della cucina», «rinominalo Luce cucina».
- Circuiti: allenatore di montaggio. «Montiamolo» e poi «prossimo passo»: un passo alla volta, con a cosa serve ogni
  componente. Vale per i circuiti creati da questa versione.
- App, Circuiti: ricerca per nome o per cosa fa, rinomina, e i pulsanti «Montiamolo» (passo passo con lo schema sotto) e
  «Cambia» nel circuito aperto.
- Lezioni (Aurora OS → Lezioni): lezioni di livello universitario scritte dal modello sul PC, a diapositive, con
  formule, grafici, schemi elettrici e fonti cercate sul web. Aurora le racconta con il suo ologramma accanto al testo
  e mentre parla indica il componente, il punto del grafico o la riga di cui parla; c'è anche un compagno di corso.
- Lezioni: domande a voce o scritte, con risposta in una diapositiva nuova; quiz alla fine e ripasso dopo 1, 3 e 7
  giorni.
- Lezioni, «Spiegami qualcosa»: una foto, una schermata, un PDF o un documento diventano una lezione. Quelle che
  contengono cose personali restano solo sul PC.

### Cambiato

- App, Aurora OS: si apre su una pagina con la barra «Chiedi o comanda il PC», «Da guardare oggi» (scadenze del frigo,
  attività in ritardo, note da rivedere) e un riquadro per ogni modulo con il suo stato. I comandi recenti sono
  suggerimenti sotto la barra.
- App, Aurora OS: ogni modulo ha la sua pagina con il tasto indietro e l'azione principale fissa in basso; su tablet
  c'è il menu a sinistra.

## [4.6.4] - 2026-12-24

Aggiornare sia l'agent sul PC sia l'app.

### Corretto

- Circuiti, sul telefono: la scheda «Schema» non è più bianca. I circuiti già salvati vanno rifatti.

## [4.6.3] - 2026-12-24

Aggiornare l'agent sul PC (e l'app, che ha lo stesso numero di versione).

### Aggiunto

- Circuiti: schema elettrico con i simboli classici, i nodi A, B, C e i valori, come nei libri; il disegno dei pezzi
  veri resta sotto, per il montaggio. Con una scheda, ogni collegamento ha il suo colore e dice da quale pin parte.
- Circuiti: amplificatori, filtri, oscillatori e timer 555, regolatori, relè, motori DC e fotoaccoppiatori, simulati
  con ngspice, con guadagno, banda, distorsione e frequenza controllati. Elenco in
  [CIRCUITI.md](documentation/CIRCUITI.md).

## [4.6.2] - 2026-12-23

Aggiornare sia l'agent sul PC sia l'app.

### Aggiunto

- Circuiti: schema nuovo, con la scheda e i componenti disegnati, i valori scritti (Ω, µF) e le fasce di colore delle
  resistenze, un filo di colore diverso per ogni collegamento con l'indicazione di dove va.
- App: lo schema si vede tutto intero e si ingrandisce e trascina con le dita.
- Appena un circuito è pronto l'app ne mostra l'anteprima: «Va bene» oppure «Cambia», anche a voce.

### Corretto

- Circuiti: nella cartella resta solo il tentativo riuscito meglio, non anche quelli corretti per strada.

## [4.6.1] - 2026-12-23

Aggiornare l'agent sul PC (e l'app, che ha lo stesso numero di versione).

### Aggiunto

- Circuiti: il simulatore Velxio può stare su un secondo PC, collegato con Tailscale (indirizzo in `velxio.txt`,
  guida in `documentation/CIRCUITI.md`).

## [4.6.0] - 2026-12-22

Aggiornare sia l'agent sul PC sia l'app.

### Aggiunto

- **Circuiti** (sperimentale): Aurora progetta circuiti con il modello sul PC, li simula in Velxio e controlla che diano i risultati attesi. Trasformatori, alimentatori e convertitori DC-DC con ngspice e schema disegnato. Lista della spesa, montaggio passo passo su breadboard e caricamento del programma sulla scheda con arduino-cli. Schema, esito, lista e passi anche nell'app (Aurora OS → Circuiti). Guida: [CIRCUITI.md](documentation/CIRCUITI.md).
- **Lavori su Kaggle**: «fai su Kaggle: …» manda un lavoro pesante e non privato alla GPU gratuita del tuo account,
  con conferma ogni volta; arriva la notifica quando è pronto. Preparazione in `documentation/KAGGLE.md`.

## [4.5.2] - 2026-12-22

Basta aggiornare l'app.

### Corretto

- **Widget Note**: nella Home il grafo delle note torna a vedersi. Restava solo il titolo, con sotto il vuoto.

## [4.5.1] - 2026-12-22

Aggiornare sia l'agent sul PC sia l'app.

### Corretto

- **Temperature PC**: le soglie di allarme dei dischi (Warning, Critical) non compaiono più come temperature, né
  contano come «disco più caldo». Ogni disco, processore e scheda video ha una riga sola; l'Hot Spot della scheda
  video è scritto accanto alla temperatura della GPU.
- **Posta nella Home**: l'elenco mostra le ultime 25 email della posta in arrivo (anche già lette), scorre, e
  toccando un'email la si apre. Prima c'erano solo le non lette degli ultimi 3 giorni e il tocco non faceva nulla.
- **Calendario nella Home**: gli impegni dei prossimi 30 giorni divisi per giorno, «Oggi libero» se oggi non c'è
  niente, e toccando un impegno si vedono orario, luogo e note.

### Cambiato

- **«Riassumi» nella Posta**: riassume le email non lette (o le ultime) con il modello sul PC; il loro testo non va a
  nessun servizio online.
- **Grafo delle note nell'app** come in Obsidian con lo stile Aurora: cielo scuro con le velature, nodi e linee con
  alone, stessi colori per area (Personale rosa, note generali viola), nomi sotto i nodi senza sovrapposizioni.
  Il grafo si apre con un'animazione, un nodo si può trascinare e quelli collegati lo seguono, e toccando un nodo
  dalla Home si apre quella nota.

## [4.5.0] - 2026-12-22

Per avere posta, calendario, grafo e briefing sullo schermo va aggiornato anche l'agent sul PC.

### Aggiunto

- **Briefing sullo schermo**: chiedendo ad Aurora «che abbiamo oggi?», «buongiorno» o «sono a casa» si apre una
  schermata dove meteo, appuntamenti, email e scadenze compaiono mentre li dice.
- Scheda **Note**: il grafo delle note di Aurora e dei loro collegamenti, con filtri per area e il testo della nota toccata.
- Nuovi widget della Home: **Posta**, **Calendario**, **Brief del giorno**, **Automazioni**, **Note** e **PC**
  (CPU, GPU e RAM con le temperature di processore e scheda video).

### Cambiato

- **Nuovo design** della Home: schede pulite, saluto in base all'ora, ora, data e meteo, e la sfera di Aurora in alto
  (toccandola si apre). Spotify mantiene volume, shuffle e ripetizione; Sonar resta com'era.
- La nuova disposizione sostituisce quella salvata; i widget aggiunti restano in fondo. Mappa e orologio non sono più
  nella Home ma si possono rimettere da «Personalizza».
- **Sezioni** ridisegnata e in italiano.
- Sui tablet grandi le schede stanno in una barra laterale.

## [4.4.2] - 2026-12-22

### Aggiunto

- Il grafo di [Obsidian](documentation/OBSIDIAN.md) prende l'aspetto di Aurora: cielo scuro, nodi luminosi, un colore
  per area. L'agent lo prepara da solo nella cartella `.obsidian` quando Obsidian è chiuso, senza toccare le note né le
  impostazioni che avevi già scelto (con copia di sicurezza). Senza AI né token.

## [4.4.1] - 2026-12-22

### Aggiunto

- Le note di Aurora si collegano tra loro con `[[collegamenti]]` in fondo a ogni file, anche quelle già scritte:
  in Obsidian il grafo non mostra più nodi isolati. Senza AI né token; testo, proprietà e nomi dei file restano
  come sono.

## [4.4.0] - 2026-12-22

### Aggiunto
- **«Annulla»**: Aurora rimette com'era l'ultima cosa che ha fatto (volume, muto e uscita audio, canali Sonar, luci e
  prese, finestre, app appena aperte o chiuse, promemoria, file rinominati, spostati o copiati, spegnimento in attesa).
  Risponde subito, senza AI. Ripetendolo torna indietro di un'altra richiesta. Messaggi, email e inviti già partiti non
  si possono richiamare, e lo dice.
- **Guarda lo schermo**: «cos'è questo errore?», «guarda lo schermo». La foto del monitor in uso viene letta dal modello
  sul PC (Gemma 3 4B o Qwen4) e non viene salvata. Con «…chiedilo a Gemini» la manda a Gemini, ma solo dopo il tuo sì,
  ogni volta.

### Modificato
- **Aggiornamenti senza token.** Il repository diventa pubblico: l'agent legge le release senza accesso a GitHub. Via la
  voce *GitHub token for updates…* dalla tray; un token salvato in passato viene cancellato.

### Rimosso
- **Sezione Git e GitHub.** Via la schermata nelle Impostazioni, il modulo Git dell'agent (stato, commit, branch, tag,
  pull, push, auto-commit) e gli script di prima pubblicazione. Gli aggiornamenti automatici restano come prima.

### Sicurezza
- Prima di mandare dati sensibili (password, IBAN, carte, documenti, referti) a Gemini, FreeLLMAPI o un altro servizio
  online Aurora chiede conferma sul telefono, anche quando ChatGPT non è collegato. Il modello sul PC non chiede.
- Chiavi, password e token trovati in email, file, pagine web e appunti vengono oscurati prima di arrivare al modello.
- Il registro delle azioni non salva il testo di messaggi, email, numeri di telefono e descrizioni degli appuntamenti,
  e si ferma a due file da 5 MB.
- Controllo automatico dei segreti (Gitleaks) a ogni push, pull request e settimana; hook pre-commit; Dependabot;
  Actions fissate per SHA; `.gitignore` più severo.

## [4.3.2] - 2026-12-22

### Cambiato
- La memoria di Aurora si apre in [Obsidian](documentation/OBSIDIAN.md): ogni nota è un file con il nome del titolo,
  quindi i collegamenti `[[Titolo]]` funzionano anche lì. Le note già scritte vengono rinominate da sole.
- Le proprietà aggiunte in Obsidian restano quando Aurora aggiorna la nota.

## [4.3.1] - 2026-12-22

### Corretto
- **«La porta è usata da un altro programma»**: Aurora non riconosceva la Strata avviata da lei, quindi con Qwen4 non
  rispondeva e non liberava la memoria prima della ricerca per significato.
- **Aurora aspetta che Qwen4 si avvii**: l'app smetteva di aspettare dopo 90 secondi senza risposta, e la chat
  interrompeva la lettura dopo 200 secondi. Ora una richiesta che usa il modello sul PC può durare fino a 15 minuti.

## [4.3.0] - 2026-12-21

### Aggiunto
- **Documenti con Qwen4 35B Compact** (Aurora OS → Documenti → Cambia), al posto di Gemma 3 4B: Aurora lo avvia con
  Strata quando serve, e dopo 2 minuti senza domande la memoria si libera. Mai insieme a EmbeddingGemma, che resta su
  Ollama. Serve Strata Terminal: i passi sono nella [guida](documentation/AURORA-OS.md).
- **Email e note riassunte sul PC**: «riassumimi le email non lette senza mandarle online», «riassumi in privato la nota
  sulla tesi». Le legge il modello locale (Qwen4 o Gemma); l'AI online non riceve né il testo né la risposta.
- **Foto e screenshot descritti sul PC**, con il testo che contengono e le domande: da File, da Documenti o chiedendolo
  ad Aurora («cosa c'è scritto in quello screenshot?»). Con Qwen4 o Gemma 3 4B, mai online.
- Con Qwen4 i documenti si leggono fino a circa 180 pagine, in pezzi cinque volte più grandi; con Gemma restano circa 65.
- Il modello dei documenti si può cambiare anche quando quello scelto è già pronto.

### Corretto
- I documenti lunghi non si fermano più dopo 60 secondi (25 se chiesti ad Aurora in chat): dall'app possono durare fino
  a 15 minuti, in chat poco più di 3.

## [4.2.2] - 2026-12-21

### Corretto
- **Scrivere ad Aurora sul telefono**: toccando «Scrivi ad Aurora…» la tastiera si apriva e si richiudeva subito, e
  non si riusciva a scrivere. Con la tastiera aperta lo schermo diventava più basso che largo, la pagina passava alla
  disposizione affiancata del tablet, il campo di testo veniva ricreato e perdeva il cursore. Ora la disposizione si
  sceglie sulla misura dello schermo senza la tastiera, quindi resta quella del telefono mentre scrivi.

## [4.2.1] - 2026-12-21
Pull request: [#64](https://github.com/Gabry0x/Control-Center/pull/64).

### Aggiunto
- **Schermo sempre acceso** (Impostazioni → Aspetto → Schermo, spento di serie): con l'app aperta il telefono non va
  mai in stand-by. Dopo un po' che non tocchi lo schermo la luminosità scende al minimo; al primo tocco torna al
  massimo. Il tempo si sceglie tra 15 s, 30 s, 1 min (predefinito), 2, 5 e 10 min. Il tocco che riaccende lo schermo
  non preme niente, così non si avvia un comando per sbaglio. Anche i tasti del volume e «Aurora, svegliati» lo
  riportano al massimo. Con l'app chiusa o in secondo piano valgono di nuovo luminosità e stand-by di Android.

## [4.2.0] - 2026-12-21
Pull request: [#62](https://github.com/Gabry0x/Control-Center/pull/62), [#63](https://github.com/Gabry0x/Control-Center/pull/63).

### Aggiunto
- **Frasi tue per Aurora**, senza AI (niente attesa, niente token): Impostazioni → Voce e ascolto → **Frasi tue**.
  Scrivi una o più frasi e cosa deve fare Aurora: spegnere, riavviare, sospendere o bloccare il PC, eseguire una macro,
  aprire un sito o rispondere soltanto. Esempio: «buonanotte Aurora» (o «Aurora, buonanotte») spegne il PC. La frase
  deve essere esattamente quella, con il nome prima, dopo o senza; detta con il nome sveglia Aurora sul telefono come
  «Aurora, svegliati». L'azione l'hai scelta tu nell'app, quindi parte senza chiedere conferma sul telefono; spegnimento
  e riavvio aspettano 30 secondi (da 10 a 600) e intanto «Aurora annulla» li ferma. Le frasi sono salvate sul PC.
- **«Mandamelo sul telefono»**: l'ultima risposta di Aurora arriva come notifica, con il pulsante **Copia**, anche
  nell'orario di silenzio. Funziona anche «scrivimi sul telefono la lista della spesa»: Aurora prepara il testo e lo
  manda. Servono le notifiche già collegate (Impostazioni → Notifiche).
- **Frigo (Aurora OS → Frigo, o il frigorifero in alto nella schermata di Aurora, o «Aurora, scansiona una confezione»)**: si apre la fotocamera, che legge il **codice a barre** (il nome del
  prodotto arriva da Open Food Facts, gratis) e la **data di scadenza stampata**, anche se stanno su lati diversi e in
  qualsiasi ordine. Tutto letto sul telefono con ML Kit, anche offline: niente AI e niente token. Si può correggere o
  scrivere la data a mano, e scegliere «da consumarsi entro» o «preferibilmente entro».
- **Aurora e il frigo**: «cosa scade prima?», «cosa c'è nel frigo?», «cosa sta per scadere?» e «ho finito il latte»
  hanno risposta immediata sul PC, senza modello AI. «Ho messo in frigo la mozzarella, scade il 28» la aggiunge.
- **Notifica delle scadenze**: una volta al giorno (alle 9, si cambia in Impostazioni → Notifiche) il telefono riceve
  cosa scade oggi, domani o entro 2 giorni, e cosa è già scaduto. Rispetta il silenzio notturno.
- La lista sta nella cartella della memoria di Aurora (`frigo/frigo.json`, anche su Drive se è lì), con i backup giornalieri.

## [4.1.1] - 2026-12-20
Pull request: [#61](https://github.com/Gabry0x/Control-Center/pull/61).

### Corretto
- **Notifiche → scelta dei file di Firebase**: il selettore mostra tutti i file (prima i `.json` potevano non comparire),
  i due file si scelgono insieme o uno alla volta e l'app riconosce da sola quale è quale.

## [4.1.0] - 2026-12-20
Pull request: [#59](https://github.com/Gabry0x/Control-Center/pull/59), [#60](https://github.com/Gabry0x/Control-Center/pull/60).

### Aggiunto
- **Notifiche sul telefono**, anche con l'app chiusa e fuori casa, tramite Firebase Cloud Messaging del tuo progetto
  (gratis): promemoria e timer chiesti ad Aurora («ricordami alle 18 di…», «timer 10 minuti»), briefing del mattino
  all'ora scelta, ricerca lunga pronta, domande di Aurora quando l'app è chiusa, nuove email importanti di Gmail e
  appuntamenti del calendario poco prima che inizino. Ogni notifica è cifrata con una chiave che conoscono solo il PC e
  il telefono: Google la trasporta ma non la legge. Impostazioni → App → **Notifiche**: collegamento di Firebase con due
  file, scelta delle notifiche, orario di silenzio (promemoria e domande suonano comunque), prova, promemoria in arrivo.
  Guida: [documentation/NOTIFICHE.md](documentation/NOTIFICHE.md).

### Documentazione
- **Changelog completo**: titoli delle sezioni in italiano, tabella delle versioni in breve, pull request di ogni
  versione, link alle release; la prima versione è indicata come 1.0.0 (come la release su GitHub), README e CI del
  14 dicembre aggiunti alla 2.8.3.
- **Immagini del README rifatte** dalle anteprime di Claude Design della UI attuale, con dati di esempio: Home con
  tutti i widget e la mappa in rilievo 3D, le quattro fasi di Aurora, Aurora su tablet, il widget di Aurora, le
  schermate di Aurora OS e le Impostazioni. Tolte le vecchie immagini in stile olografico e quella con i contenuti
  segnaposto dei test.

## [4.0.1] - 2026-12-20
Pull request: [#58](https://github.com/Gabry0x/Control-Center/pull/58).

### Aggiunto
- **Foto per significato** (EmbeddingGemma 2 740M sul PC, facoltativo): con «Cerca anche nelle immagini» le foto delle
  cartelle autorizzate si trovano da cosa mostrano («il mare al tramonto», «lo scontrino della farmacia»), con
  miniature nell'app e «Trova foto simili». Anche a voce: «Aurora, trovami le foto della neve». Le foto non lasciano mai
  il PC (copie rimpicciolite solo in memoria).
- **Un modello alla volta**: Gemma 3 4B (documenti) ed EmbeddingGemma non vengono mai caricati insieme; prima di caricarne
  uno l'agent scarica l'altro da Ollama, e l'indicizzazione in sottofondo aspetta mentre si legge un documento.

## [4.0.0] - 2026-12-20
Pull request: [#57](https://github.com/Gabry0x/Control-Center/pull/57).

### Aggiunto
- **Aurora OS, fase 2 (fondamenta).** Prima parte del piano a sei moduli (Command Center, Ambienti, ricerca file,
  Knowledge Base, documenti, progetti), senza ancora schermate nuove:
  - **le macro arrivano anche sul PC**: l'app manda al PC una copia delle macro quando si collega e quando cambiano, così
    Aurora può eseguirle ("Aurora, esegui la macro Gaming") con le stesse regole dei pulsanti (permessi, conferma se un
    passo la richiede, registro). Le macro si creano e si modificano sempre e solo nell'app. Una macro con passi che
    esistono solo nell'app (modifica della dashboard, richiesta all'AI) viene rifiutata prima di partire, con il motivo;
  - **dati locali visibili e cancellabili** per modulo (`/api/v1/storage`), a partire dalla copia delle macro;
  - **database locale SQLite** con ricerca full-text (FTS5) e aggiornamenti dello schema per versione, per gli indici
    dei prossimi moduli: contiene solo dati ricostruibili, mai nella cartella di memoria su Drive;
  - **archivi JSON versionati** (scrittura atomica, migrazioni, copia giornaliera, file illeggibili messi da parte);
  - **permessi** per i moduli in arrivo (ambienti, indicizzazione e lettura file, operazioni sui file, Knowledge Base,
    documenti, invio di documenti all'AI online, progetti), ciascuno descritto.
- Provato con test automatici sull'agent; la copia delle macro dall'app si prova in CI.
- **Aurora OS, fase 3 (Command Center, parte PC).** Un comando scritto o detto diventa un piano di azioni vere,
  mostrato prima di partire:
  - capisce da solo, anche senza AI, comandi come «apri Discord e Spotify», «abbassa il volume al 25%», «chiudi tutto
    quello che riguarda il gaming», «mostrami quali programmi consumano più RAM», «apri le impostazioni Bluetooth»,
    «esegui la macro Serata film», «apri VS Code in C:\Progetti\…»; il resto lo interpreta Aurora, che può solo
    proporre azioni già esistenti (niente comandi di shell), poi controllate una per una;
  - ogni passo mostra cosa farà, il rischio e l'eventuale problema (parametri sbagliati, modulo spento, AI non
    autorizzata); l'esecuzione passa dal motore delle azioni con le solite conferme, e il risultato è quello reale,
    passo per passo (con il sito web come riserva se un'app non c'è);
  - cronologia dei comandi sul PC (cancellabile), suggerimenti mentre scrivi da app installate, macro, gruppi di app,
    pagine delle impostazioni di Windows e comandi recenti;
  - gruppi di app (gaming, browser, chat, office, modificabili), apertura di VS Code / Esplora file / Blocco note /
    Terminale su una cartella o un file, oltre 40 pagine delle impostazioni di Windows in italiano;
  - sul PC la barra comandi si apre con **Ctrl+Alt+Spazio**;
  - **nell'app una nuova scheda «Aurora OS»** al posto di «Plugin» (che si trova ora in Impostazioni → Strumenti →
    Moduli e plugin): scrivi o detta un comando, vedi i passi, premi Esegui, leggi il risultato vero di ogni passo;
    suggerimenti e comandi recenti con un tocco. Gli altri moduli arriveranno nella stessa scheda.
- **Aurora OS, fase 4 (Ambienti, parte PC).** Un ambiente è un insieme di app pronte per un'attività:
  - «attiva l'ambiente Lavoro» chiude i gruppi di app scelti (es. gaming), apre le app con la loro cartella o file,
    aspetta le finestre e le mette sul loro monitor e nella loro posizione, poi esegue le azioni in più (volume, luci,
    una macro). Ogni passo passa dal motore delle azioni, con permessi, conferme e registro;
  - «salva le finestre come ambiente Studio» salva le app aperte e dove sono le finestre (mai i titoli, che possono
    contenere nomi di documenti); le posizioni sono relative al monitor, così reggono un cambio di risoluzione, e se un
    monitor manca la finestra va su quello principale;
  - «metti VS Code a sinistra sul monitor 2» sposta una finestra su metà, quarto o schermo intero;
  - le finestre aperte come amministratore Windows non lascia spostarle: il risultato lo dice invece di fingere.
- **Aurora OS, fase 4 (Ambienti nell'app).** Nella scheda Aurora OS, accanto a Comandi, c'è Ambienti: l'elenco degli
  ambienti salvati sul PC con «Attiva», l'esito vero di ogni passo (con «Riprova» se qualcosa non è andato), «Salva le
  finestre aperte come ambiente» e l'editor (nome, app con cartella e posizione per monitor, gruppi da chiudere prima,
  volume e macro dopo). Tutto resta sul PC; l'app mostra solo quello che il PC dice.
- **Aurora capisce i moduli parlando normalmente.** A voce o in chat, senza entrare nella sezione: «attiva l'ambiente
  Lavoro», «metti Chrome a destra sul monitor 2», «apri le impostazioni del Bluetooth», «chiudi tutti i giochi».
- **Aurora OS, fase 5 (ricerca file, parte PC).** Aurora trova i tuoi file per nome, cartella e contenuto, ma solo
  nelle cartelle che autorizzi (mai l'intero disco, mai cartelle di sistema). L'indice sta sul PC ed è cancellabile; il
  testo di PDF, Word, Excel, PowerPoint, OpenDocument, testi e codice viene letto sul PC e non va mai all'AI, che vede
  solo nomi e cartelle. «cercami la bolletta della luce», «aprimi il contratto», «spostalo in Documenti/Casa/2026»,
  «rinominalo», «mettilo nel cestino», «annulla l'ultima modifica»: rinomina, sposta, copia e cestino sono spenti
  finché non li accendi e chiedono sempre conferma; il cestino è quello di Windows, quindi recuperabile.
- **Aurora OS, fase 5 (ricerca file nell'app).** Nella scheda Aurora OS c'è File: cerchi mentre scrivi, filtri per
  tipo e ultimo mese, vedi dove è il file e la frase che corrisponde; toccando un risultato lo apri sul PC, apri la sua
  cartella o (se le hai accese) lo rinomini, sposti, copi o cestini, sempre dopo la conferma del PC, con «Annulla
  ultima». «Cartelle autorizzate»: aggiungi cartelle scegliendole tra quelle del PC, vedi l'indicizzazione, accendi o
  spegni lettura del contenuto, modifiche e aggiornamento automatico, cancella l'indice.
- **Aurora OS, fase 6 (documenti, parte PC).** «riassumimi il contratto d'affitto», «che scadenze ha?», «nel contratto
  cosa dice sulla disdetta?», «scrivimi una lettera di disdetta e salvala come PDF in Documenti/Casa». L'analisi la fa un
  modello piccolo sul PC (Ollama, Gemma 3 4B: circa 3,3 GB, sta in 6 GB di scheda video, si scarica dalla memoria dopo
  2 minuti). Se il modello locale non c'è, il documento resta sul PC: Aurora può usare il servizio online solo dopo il
  tuo sì, chiesto ogni volta con il nome del documento e del servizio. Riassunti e risposte arrivano a te parola per
  parola ma non al modello online della chat; il testo dei documenti non finisce nei registri. Nuovi documenti in Word,
  PDF o Markdown, senza sovrascrivere mai.
- **Aurora OS, fase 6 (documenti nell'app).** Nella scheda Aurora OS c'è Documenti. Analizza: scegli il documento
  (cercandolo, o da File → «Riassumi, dati e scadenze, domande»), poi Riassunto, Dati e scadenze (con «Aggiungi le
  scadenze al calendario», eventi di tutto il giorno nel tuo Google Calendar) e Domanda; sotto c'è sempre scritto se è
  stato elaborato su questo PC o online. Se manca il modello locale il documento resta sul PC e puoi scegliere di
  usare il servizio online solo per quella richiesta, dopo la conferma del PC. Crea: scrivi cosa ti serve (anche
  basandoti sul documento scelto), correggi la bozza, scegli Word, PDF o Markdown e la cartella autorizzata. La scheda
  del modello locale apre il download di Ollama sul PC, fa scegliere tra modelli piccoli (Gemma 3 4B, Qwen 3 4B,
  Gemma 3 1B) e mostra il download.
- **Aurora OS, fase 7 (Memoria, parte PC).** La memoria di Aurora (le note nella sua cartella, anche su Drive) diventa
  una base di conoscenza: si apre, si cerca, si modifica (anche il titolo), si cancella dall'app; le note si collegano
  scrivendo `[[Titolo]]` e ognuna mostra i suoi collegamenti e chi la cita; quello che Aurora ha imparato da sola o
  segnato «da verificare» si rivede con Giusto / Correggi / Cancella. «salva il riassunto del contratto in memoria»:
  dopo un riassunto o i dati di un documento, Aurora lo salva come nota con il documento come fonte, chiedendo prima
  (la cartella può essere su Drive) e senza mai sostituire una nota esistente. Il testo delle note non va nei registri.
- **Aurora OS, fase 7 (Memoria nell'app).** Nella scheda Aurora OS c'è Memoria: cerchi tra le note, filtri per area,
  apri una nota con i suoi collegamenti (→ quelle che cita, ← quelle che la citano, + quelle ancora da scrivere), la
  modifichi (titolo, area, stato, scadenza) o la elimini; «Rivedi» mostra quello che Aurora ha imparato da sola con
  Giusto / Correggi / Cancella. In Documenti, «Salva in Memoria» sotto il riassunto e i dati. I moduli in alto
  scorrono di lato quando non stanno nello schermo.
- **Aurora OS, fase 8 (Progetti, parte PC).** Progetti con attività, scadenze e priorità, salvati nella cartella della
  memoria (anche su Drive, con un backup al giorno). «aggiungi alla tesi rileggere il capitolo 3 entro venerdì», «cosa
  devo fare questa settimana?», «segna come fatta la bozza», «sposta la scadenza a lunedì»: Aurora legge liberamente,
  ma prima di aggiungere, cambiare o completare ti mostra cosa cambia (vecchio → nuovo) e aspetta il tuo sì; cancellare
  un'attività chiede sempre conferma. «crea le attività dal bando»: il modello locale trova le cose da fare nel
  documento e te le propone; niente viene aggiunto finché non dici in quale progetto.
- **Aurora OS, fase 8 (Progetti nell'app).** Nella scheda Aurora OS c'è Progetti: attivi, in pausa e conclusi, con
  avanzamento e prossima scadenza; in alto «Oggi e in ritardo»; dentro un progetto le attività divise in In ritardo,
  Da fare e Fatte di recente, da spuntare, aggiungere, modificare (scadenza, priorità, nota) o cancellare. In Documenti,
  la scheda Attività: il PC trova le cose da fare nel documento, scegli quali e in quale progetto (anche nuovo).
- **Aurora OS, fase 9 (ricerca per significato).** Con EmbeddingGemma 2 (versione solo testo, circa 0,35 GB) nell'Ollama del PC, la ricerca
  file e la Memoria trovano anche per significato: «quanto ho speso di corrente» trova «Enel_dicembre.pdf», «quando scade
  l'assicurazione» trova la nota «Polizza auto». I risultati per parole e per significato vengono uniti; senza il
  modello si cerca per parole come prima. Il modello si scarica da Aurora OS → File → Cartelle autorizzate, lavora solo
  sul PC, si carica quando serve e si scarica dopo 2 minuti. I vettori stanno nella cartella dati dell'agent (mai su
  Drive), si cancellano con l'indice o spegnendo l'interruttore «Cerca anche per significato».
- **Aurora OS, fase 9 (moduli collegati).** Il buongiorno e «che abbiamo oggi?» di Aurora dicono anche le attività dei
  progetti in ritardo o in scadenza oggi e domani (anche senza AI). Nel dettaglio di un progetto ci sono le sue note in
  Memoria (quelle collegate con [[…]] e quelle che ne parlano), che si aprono con un tocco; una nota collegata che non
  esiste ancora si può scrivere subito. Il Command Center capisce da solo «cerca il file della bolletta», «trova i pdf
  del contratto» e «cosa devo fare questa settimana?».
### Modificato
- Il registro delle azioni non salva più il testo delle richieste di conferma (che può contenere messaggi, titoli o
  nomi di file): scrive solo «conferma chiesta». I titoli delle attività e i nomi dei progetti scritti da Aurora non
  finiscono nel registro.
### Corretto
- I moduli che hanno un loro testo di conferma (es. «Attivare l'ambiente …?») mostravano quello generico.

## [3.0.3] - 2026-12-19
Pull request: [#56](https://github.com/Gabry0x/Control-Center/pull/56).

### Aggiunto
- **Sensori del PC da LibreHardwareMonitor.** L'agent legge il server web di LibreHardwareMonitor
  (`http://localhost:8085/data.json`): temperatura di CPU, scheda video (anche hot spot), dischi e scheda madre,
  ventole (RPM), consumi in watt e tensioni principali. Quando LibreHardwareMonitor risponde, l'agent non lancia più
  `nvidia-smi` né interroga WMI (meno lavoro e RAM). Funziona con le versioni nuove (valori grezzi) e con quelle vecchie
  (valori scritti in italiano, «45,0 °C», anche in °F).
- Due widget nuovi nella Home: **Temperature PC** (tutte le temperature, la più calda in alto) e **Ventole** (giri al
  minuto; nei formati larghi anche watt di CPU/GPU e tensioni).
- **Aurora** risponde anche a «come vanno le ventole», «quanto scalda il disco», «quanti watt consuma».
### Modificato
- Se i sensori mancano, l'app e Aurora dicono esattamente cosa fare: LibreHardwareMonitor non avviato (con link per
  scaricarlo), server web spento (Options → Remote Web Server → Run), password sul server web, oppure non avviato come
  amministratore (niente temperatura CPU). L'agent riprova da solo ogni 30 secondi.
- Indirizzo configurabile in `appsettings.json` (`Agent:LibreHardwareMonitorUrl`) se si cambia la porta.
- Provato su dati di LibreHardwareMonitor simulati, non ancora su un PC vero.

## [3.0.2] - 2026-12-19
Pull request: [#55](https://github.com/Gabry0x/Control-Center/pull/55).

### Corretto
- **Smart Life fuori casa e con il PC spento.** Prima l'app chiedeva tutto al PC e il PC cercava le lampadine solo in
  rete locale: se non le raggiungeva (indirizzo cambiato, chiave cambiata, rete diversa) le segnava *Non risponde*,
  anche se Smart Life le vedeva accese. Ora:
  - **il telefono (e il tablet) si collega da solo all'account Smart Life** (Casa smart → *Collega Smart Life su questo
    telefono*: User Code + QR, una volta per dispositivo). Luci e prese Smart Life si leggono e si comandano via
    internet, da ovunque, **anche con il PC spento**. I dispositivi che sono anche sul PC tengono nome e stanza.
    Il QR si apre anche sullo schermo del PC se è acceso; altrimenti lo si inquadra dal tablet o da un altro telefono;
  - **il PC** prova la rete locale per 3 secondi e poi passa dall'account Smart Life, anche per stato, luminosità,
    colore e bianco (prima solo per accendere e spegnere). Un dispositivo che non risponde in rete locale salta la
    rete locale per 5 minuti, così i comandi non aspettano;
  - **Aggiorna** aggiunge anche le luci e le prese Smart Life che il PC non vede in rete (senza indirizzo, via account);
  - via il messaggio *"Il PC deve stare sulla stessa Wi-Fi"*: per Smart Life la stessa rete non serve. Se Smart Life
    vede un dispositivo offline, l'app lo dice (*spento dall'interruttore o senza Wi-Fi*).
- I telecomandi Broadlink e le altre marche (Tapo, Magic Home) continuano a passare dal PC in rete locale.
- Provato con un cloud Smart Life simulato (protocollo dell'integrazione di Home Assistant), non ancora su un account vero.

## [3.0.1] - 2026-12-19
Pull request: [#54](https://github.com/Gabry0x/Control-Center/pull/54).

### Modificato
- **SteelSeries Sonar** nel nuovo look: canali più sottili senza riquadro, cursore largo che si riempie del colore del
  canale con un tappo bianco, livelli a LED accanto, tasto muto che diventa rosso quando il canale è silenziato, preset
  con bordo arrotondato. Funzioni invariate (volume, muto, preset, livelli in tempo reale).

## [3.0.0] - 2026-12-19
Pull request: [#53](https://github.com/Gabry0x/Control-Center/pull/53), [#52](https://github.com/Gabry0x/Control-Center/pull/52).

### Modificato
- **Nuovo look dei widget della Home** (anteprima fatta con Claude Design): ogni scheda ha la stessa luce di Aurora, un
  velo di luce nel colore del widget nell'angolo in alto, il bordo dello stesso colore e il titolo in maiuscolo con la
  sua icona. Via gli angolini HUD. Le funzioni sono quelle di prima.
- **Widget di Aurora**: al posto della stellina c'è la sua piccola aura che gira, con i colori della schermata di
  Aurora per ogni stato (in attesa, ascolto, elaborazione, voce, errore), l'etichetta dello stato e una riga che cambia
  (la frase che sente, cosa sta facendo, la risposta). Il **microfono** parla con Aurora senza aprirla (durante
  l'ascolto diventa *stop*). A due righe mostra anche l'ultima domanda con la risposta, alcune richieste pronte
  (*Buongiorno*, *Che abbiamo oggi?*…) e il tasto per scrivere. Toccando la scheda si apre Aurora come prima.
- **CPU, GPU, RAM e Disco**: indicatore ad arco al posto dell'anello e della barra; **temperature** con una barra dal
  freddo al caldo.
- **Mappa in rilievo 3D**: il paese (sempre con la sua sagoma vera) è un blocco inclinato, con uno spillo sulla tua
  posizione. Via griglia, righelli, bussola e linea di scansione.
- **Spotify** nei suoi colori verdi, con un alone dietro la copertina; **Casa smart**: le luci accese brillano del
  loro colore; **Applicazioni attive** e **Processi** con una barra per riga; **Info sistema** a griglia con icone;
  **Controlli rapidi** con le icone in un cerchio.
- **Meno minuti di GitHub Actions** (circa -45%): i rami vengono controllati solo dalla loro pull request (niente
  secondo giro sul push), `main` dopo il merge; le modifiche solo di documentazione saltano la CI; nelle pull request
  i test dell'agent e la sua build Windows girano su Linux (Windows conta il doppio), la build su Windows vera resta
  su `main` e nella release; la release costruisce l'APK su Linux e Windows fa solo agent, installer e pubblicazione; via il controllo dipendenze che non dava risultati; gli
  screenshot del README si rigenerano solo a mano; cache NuGet e timeout su ogni job.

## [2.11.2] - 2026-12-19
Pull request: [#51](https://github.com/Gabry0x/Control-Center/pull/51).

### Modificato
- **Impostazioni riordinate**: le impostazioni dell'app e quelle di Aurora sono in una pagina sola. In alto la
  **ricerca** (per esempio "spotify", "chiave", "voce") porta dritto all'impostazione, poi gli interruttori rapidi
  *Aurora attiva* e *Risposte ad alta voce* e i gruppi **Collegamenti**, **Aurora** (Cervello, Voce e ascolto, Cosa può
  fare, Memoria), **App** (Aspetto, Home e backup, Nuovo telefono o tablet, Aggiornamenti) e **Strumenti** (Casa smart,
  Diagnostica, Git). Sotto ogni voce c'è la scelta attuale (es. "ChatGPT, poi Gemini, poi FreeLLMAPI").
- **Account e collegamenti**: PC, ChatGPT, Google, Spotify, Smart Life, Tapo e Tailscale con il loro stato (Collegato,
  Non collegato, In pausa, Da fare); un tocco apre l'accesso o lo scollegamento lì sotto. Spotify non compare più due
  volte: nella stessa voce ci sono la parte di Aurora (sul PC) e quella del volume (questo dispositivo).
- **Base e avanzate**: ogni pagina mostra solo le scelte di tutti i giorni; modelli, modelli di riserva, ragionamento,
  tempo massimo, indirizzi, categorie dei permessi e la chat AI dell'app stanno sotto *Mostra le impostazioni avanzate*.
- **Cervello di Aurora**: l'ordine dei motori (ChatGPT, il motore principale, la riserva) con lo stato di ognuno e lo
  **stile di risposta** (Rapida, Equilibrata, Accurata) al posto dei due livelli di ragionamento, che restano tra le avanzate.
- Le impostazioni di Aurora **si salvano da sole** un attimo dopo la modifica (anche se chiudi subito la pagina): niente
  più pulsante *Salva*. Le chiavi hanno il loro pulsante *Salva chiave*, restano scritte solo sul PC e non tornano indietro.
- L'ingranaggio di Aurora apre le stesse Impostazioni su *Cervello*; la freccia indietro riporta ad Aurora.
- «Aurora, svegliati» si accende e spegne anche da *Voce e ascolto*.
- Tutto in italiano; le azioni da confermare (dimenticare il PC, revocare i permessi, cancellare la memoria, tornare
  alla Home predefinita) sono in fondo, nella *Zona pericolo* in rosso.
- Tablet o finestra larga: elenco a sinistra e pagina aperta a destra.

## [2.11.1] - 2026-12-18
Pull request: [#50](https://github.com/Gabry0x/Control-Center/pull/50).

### Aggiunto
- **Nuovo telefono o tablet pronto subito**: Impostazioni → *Nuovo telefono o tablet* → **Mostra il QR**. Inquadri il
  QR con la fotocamera del nuovo dispositivo (con l'app installata) e si collega al PC senza andare al computer.
  Alla prima connessione il nuovo dispositivo prende da solo le impostazioni dell'ultimo dispositivo usato: Home e
  widget, tema e colori, pulsanti, sezioni e macro, regole AI, voce di Aurora (Elsa o voce del telefono, risposte a
  voce) e le chiavi AI dell'app. Gli account di Aurora (Gemini, ChatGPT, FreeLLMAPI, Google, Spotify, Smart Life,
  Tapo, Broadlink, memoria su Drive, Tailscale) erano già sul PC e funzionano appena il dispositivo è collegato.
- Ogni dispositivo già collegato lascia sul PC una copia delle sue impostazioni quando cambiano (solo se cambiano).
  Sul PC è cifrata con DPAPI (utente Windows), viaggia solo sul canale TLS con certificato pinnato e token del
  dispositivo, non finisce nei log; scollegando un dispositivo la sua copia viene cancellata.
- Non vengono copiati: il token di collegamento al PC (ogni dispositivo ha il suo), posizione e meteo, il login
  Spotify del telefono (i suoi token cambiano a ogni rinnovo: basta un tocco su *Collega* nel nuovo dispositivo,
  il Client ID è già copiato). Il permesso del microfono per "Aurora, svegliati" va dato sul nuovo dispositivo.
- API agent: `POST /api/v1/pair/invite`, `PUT /api/v1/profile`, `GET /api/v1/profile/latest`.

## [2.11.0] - 2026-12-18
Pull request: [#44](https://github.com/Gabry0x/Control-Center/pull/44), [#45](https://github.com/Gabry0x/Control-Center/pull/45), [#46](https://github.com/Gabry0x/Control-Center/pull/46), [#47](https://github.com/Gabry0x/Control-Center/pull/47), [#48](https://github.com/Gabry0x/Control-Center/pull/48), [#49](https://github.com/Gabry0x/Control-Center/pull/49).

### Aggiunto
- **Accesso da fuori casa**: dal telefono parli con Aurora e vedi lo stato del PC anche quando sei in giro, con il PC
  acceso a casa che fa da server. Il collegamento passa da Tailscale (rete privata gratuita tra i tuoi dispositivi):
  nessuna porta aperta sul router, PC invisibile su internet, funziona con 4G/5G e CGNAT, nessuna RAM in più
  nell'agent. Pairing, token, certificato pinnato e conferme restano gli stessi di casa.
- Agent: voce **Access from outside home (Tailscale)** nella tray (spenta di default). Quando è accesa l'agent accetta
  anche gli indirizzi Tailscale (100.64.0.0/10, fd7a:115c:a1e0::/48) e nient'altro da internet; mostra l'indirizzo
  Tailscale del PC e lo aggiunge al QR di pairing. API `GET/PUT /api/v1/remote-access`.
- Installer: regola firewall *PC Control Center Agent (Tailscale)*, porta 5287 solo da indirizzi Tailscale.
- App: Impostazioni → **Accesso da fuori casa** con interruttore, stato e link a Tailscale nel Play Store. L'app prova
  prima la rete di casa e poi Tailscale, si ricollega subito quando cambi rete (Wi‑Fi ↔ dati) e in Home mostra
  **"Connesso da remoto"**.
- **Casa smart più semplice**: un solo tasto *Aggiungi dispositivi* apre una procedura guidata. Scegli l'app che usi
  (Smart Life, Tapo, Broadlink, Magic Home, **Surplife**, oppure "Non lo so: cerca tutto"); per Smart Life incolli lo
  User Code e inquadri il QR sul PC, poi ricerca e aggiunta partono da sole; per i dispositivi trovati in rete scegli
  con le spunte quali aggiungere (nomi già pronti, niente IP da scrivere). I dispositivi sono divisi per stanza, gli
  errori dicono la causa probabile ("non risponde: è acceso? stessa Wi‑Fi?") con *Riprova*. IP a mano, progetto
  Tuya IoT e scollegamento degli account sono in *Opzioni avanzate*. Surplife usa lo stesso protocollo di Magic Home
  (solo modelli Wi‑Fi).
- **Aurora e l'account Smart Life**: Aurora legge temperature, sensori, termostati e lo stato di tutti i dispositivi
  dell'account, anche quelli che non sono in rete locale ("che temperatura c'è in casa?" risponde subito, senza AI).
  Può impostare qualsiasi valore (es. termostato a 21,5 °C, modalità, interruttori) controllando unità e limiti del
  dispositivo, e avviare gli scenari "Tocca per eseguire". Nuove azioni `smarthome.smartlife_status`,
  `smarthome.smartlife_set`, `smarthome.smartlife_scenes`, `smarthome.smartlife_scene` (strumenti `read_smart_life`,
  `set_smart_life_value`, `list_smart_life_scenes`, `run_smart_life_scene`).
- Casa smart: accendi/spegni passa dall'account Smart Life quando un dispositivo Tuya non risponde in rete locale o non
  è tra quelli salvati. I termostati non vengono più aggiunti come prese locali, così "spegni tutto" non spegne il
  riscaldamento.

### Come configurare Tailscale (una volta sola, circa 5 minuti)
1. **PC**: installa Tailscale da <https://tailscale.com/download/windows>, accedi (Google, Microsoft, GitHub o Apple)
   e controlla che sia *Connected*. Consigliato: nel pannello <https://login.tailscale.com/admin/machines>, menu `…`
   del PC → *Disable key expiry*.
2. **Agent**: clic destro sull'icona nella tray → *Access from outside home (Tailscale)* (oppure dall'app,
   Impostazioni → Accesso da fuori casa).
3. **Telefono/tablet**: installa Tailscale dal Play Store e accedi con lo **stesso account** del PC; accetta la VPN.
4. Apri PC Control Center **una volta a casa**: salva da solo l'indirizzo Tailscale del PC. In Impostazioni → Accesso
   da fuori casa deve comparire "Pronto".
5. Lascia Tailscale attivo sul telefono (facoltativo: *VPN sempre attiva* nelle impostazioni di Android) e imposta la
   sospensione del PC su *Mai* quando è collegato alla corrente.

Guida completa e problemi comuni: [documentation/FUORI-CASA.md](documentation/FUORI-CASA.md).

### Aggiunto: ChatGPT come primo modello di Aurora
- **Il tuo abbonamento ChatGPT (anche Free o Go) usato come una chiave API**: Aurora chiede prima a ChatGPT; quando il
  piano arriva al limite, è lento o non risponde passa da sola a **Gemini** e poi a **FreeLLMAPI**, e torna a ChatGPT
  appena il limite si azzera (ora di ripristino data da OpenAI). Nessun proxy e nessun programma in più: l'agent usa lo
  stesso accesso di Codex, zero RAM aggiuntiva, zero costi oltre all'abbonamento.
- Il piano si aggiorna da solo: quando Go scade l'account torna Free e Aurora continua con i limiti del piano Free; se
  il modello scelto non è più nel piano usa il primo disponibile.
- **Protezione dei dati sensibili**: se ChatGPT non è disponibile e la richiesta contiene IBAN, carte, codice fiscale,
  password o PIN con il loro valore, chiavi API, numeri di documenti o diagnosi, Aurora non li manda da sola a Gemini o
  FreeLLMAPI (che possono usarli per addestrare l'AI): ti chiede conferma con una notifica sul telefono. Riconoscimento
  locale, solo formati precisi per evitare falsi allarmi; sensibilità e "ricorda il sì per la conversazione"
  regolabili.
- App: Impostazioni Aurora → **ChatGPT (il tuo abbonamento)** con Accedi/Esci, piano, stato di pausa, modello e
  protezione dati sensibili. Agent: `GET /api/v1/jarvis/chatgpt`, `POST …/chatgpt/login`, `POST …/chatgpt/logout`,
  `GET …/jarvis/models?endpoint=chatgpt`.
- Nota: usare l'abbonamento fuori da Codex non è un'integrazione ufficiale di OpenAI e può essere bloccato. Se succede,
  Aurora continua con Gemini e FreeLLMAPI.

### Come usare l'abbonamento ChatGPT come chiave API (una volta sola)
1. Facoltativo: abbonati a **ChatGPT Go** su <https://chatgpt.com> (va bene anche l'account Free per provare).
2. Consigliato: su chatgpt.com → *Impostazioni* → *Controlli dati* → spegni **"Migliora il modello per tutti"**.
3. Sul telefono: Aurora → ⚙️ → **ChatGPT (il tuo abbonamento)** → **Accedi a ChatGPT**. Sul PC si apre il browser
   con la pagina di OpenAI: accedi lì (la password non passa dall'app).
4. L'app mostra e-mail e piano. Lascia acceso *Usa ChatGPT per primo*: Gemini e FreeLLMAPI restano come riserve.

Guida completa, limiti e dati sensibili: [documentation/CHATGPT.md](documentation/CHATGPT.md).

### Modificato: nuova icona dell'app
- **Nuova icona "Nucleo Aurora"**: il nucleo di plasma di Aurora con un'orbita inclinata e una cometa, sui colori
  dell'app (ciano, viola, rosa su fondo notte) al posto del monitor blu. Disegnata con Claude Design.
- App: icona adattiva (vettoriale, si adatta a cerchio/squircle dei vari launcher) più la versione monocromatica per
  le **icone a tema** di Android 13+.
- Agent: `app.ico` da 16 a 256 px (prima solo 16 px): exe, collegamenti, voce in *App installate* e tray, che ora
  usa il fotogramma della sua misura invece di rimpicciolire quello da 32 px.
- Installer: stessa icona per il file di setup e pannello laterale/intestazione della procedura guidata.
- Sorgente unico `scripts/icon/app-icon.svg`; `python scripts/icon/make_icons.py` rigenera le icone di Windows.

### Modificato: privacy di "Aurora, svegliati"
- **Privacy di "Aurora, svegliati"**: mentre aspetta la frase, il telefono usa **solo il riconoscimento vocale sul
  dispositivo**. Quello che dici prima di "svegliati" resta sul telefono: non va a Google né ad altri server, e come
  prima non viene salvato (né in Diagnostica, né nella memoria di Aurora, né sul PC). Prima, senza l'italiano offline,
  l'app passava al riconoscimento online di Google: ora non lo fa più.
- Se manca l'italiano offline, l'attesa va **in pausa** invece di ascoltare online: la notifica "Aurora ti ascolta"
  sparisce, la schermata di Aurora lo dice con il tasto **Scarica** (Android 13+, avvia il download di sistema) o le
  istruzioni, e la Diagnostica scrive "attesa di «svegliati» in pausa". Il microfono e la tastiera funzionano sempre.
  La richiesta detta **dopo** "svegliati" usa il riconoscimento normale del telefono, come prima.

### Come scaricare l'italiano offline (una volta sola)
1. Apri Aurora: se vedi "«Aurora, svegliati» è in pausa", tocca **Scarica** e conferma il download proposto da Android.
2. Se il tasto non basta (o Android è più vecchio del 13): Impostazioni di Android → **Sistema → Lingue →
   Riconoscimento vocale sul dispositivo** (su alcuni telefoni *Riconoscimento vocale offline*) → aggiungi **Italiano**.
3. Se non trovi la voce: app **Google** → foto del profilo → **Impostazioni → Voce → Riconoscimento vocale offline →
   Tutte → Italiano**.
4. Finito il download, riapri PC Control Center: l'attesa di "Aurora, svegliati" riparte da sola.

Serve Android 12 o successivo con il riconoscimento vocale sul dispositivo; sui telefoni che non lo hanno l'attesa resta
spenta (lo dice la schermata di Aurora) e Aurora si usa con il microfono o scrivendo.

## [2.10.4] - 2026-12-17
Pull request: [#42](https://github.com/Gabry0x/Control-Center/pull/42), [#43](https://github.com/Gabry0x/Control-Center/pull/43).

### Aggiunto
- Attività lunghe in background: "fammi una ricerca approfondita su…" / "preparami un report su…". Aurora risponde
  subito che ci lavora e intanto continuate a parlare; prepara da 2 a 5 domande, legge il web per ognuna e scrive un
  report in Markdown con le fonti numerate. Quando ha finito lo dice nella chat con un riassunto di due frasi; il report
  è nella cartella della memoria, in `ricerche` (anche su Drive), oppure sul PC se la cartella non è raggiungibile.
- "A che punto è la ricerca?", "fermala", "riprendi la ricerca": stato, stop e ripresa. Ogni passo viene salvato,
  quindi una ricerca fermata, o interrotta da un riavvio del PC o dell'agent, riparte da dove era.
- Una ricerca costa solo due chiamate all'AI (le domande e il report): la lettura delle pagine avviene sul PC senza AI,
  e all'AI arrivano solo i passaggi utili (circa 900 caratteri per pagina). Lo strumento viene mandato all'AI solo
  quando se ne parla, quindi le altre richieste non costano un token in più.

### Modificato
- Meno token per ogni richiesta. L'inizio del prompt di Aurora ora è sempre uguale: ora, note, profilo e frasi recenti
  sono in fondo, così Gemini può riusare la sua cache automatica (risposta più rapida).
- Gli strumenti hanno un limite anche di dimensione: oltre circa 6.000 caratteri i più grossi vengono mandati con la
  descrizione corta (nomi e parametri restano uguali). Equalizzatore, Sonar e dispositivi audio arrivano solo quando la
  richiesta li nomina, non per un semplice "alza il volume". Esempio: "alza il volume di Spotify e metti una playlist"
  passa da circa 11.500 a circa 7.000 caratteri di strumenti.
- Aurora ha un aspetto nuovo, con la stessa aura che gira e reagisce alla voce: nucleo di plasma con correnti di
  luce e un riflesso di vetro, tre veli d'aurora che si fondono e brillano con la voce (al posto delle due linee),
  anelli inclinati come un giroscopio con una cometa ciascuno (quando pensa si inclinano e accelerano), le tacche
  esterne che diventano un equalizzatore della voce. Ogni stato ha i suoi colori e sfumano tra loro: ascolto ciano,
  ragionamento viola-magenta, voce a spettro pieno, errore rosa.
- La schermata di Aurora si adatta: sul telefono tutto in colonna; su tablet e finestre larghe l'aura a sinistra e
  testo e barra per scrivere a destra; nelle finestre grandi (desktop) anche la conversazione in una colonna a lato.
  Lo stato è in una pillola, in attesa ci sono tre richieste rapide da toccare, la barra per scrivere è a capsula e il
  pulsante del microfono cambia colore (ascolto, stop).

## [2.10.3] - 2026-12-17
Pull request: [#40](https://github.com/Gabry0x/Control-Center/pull/40), [#41](https://github.com/Gabry0x/Control-Center/pull/41).

### Aggiunto
- Briefing della giornata: "Aurora buongiorno", "Aurora, che abbiamo oggi?", "com'è la mia giornata?" e, rientrando,
  "Aurora, sono a casa". Aurora dice in poche frasi il meteo di oggi (minima, massima, pioggia, con un consiglio
  pratico), gli appuntamenti con l'orario e le email non lette che sembrano aspettare una risposta. "Sono a casa" dà il
  bentornato e dice solo cosa resta della giornata.
- Queste frasi svegliano Aurora anche senza "svegliati": basta il nome ("Aurora buongiorno", "buongiorno Aurora").
- Il PC raccoglie meteo, calendario ed email tutti insieme e l'AI risponde con una sola chiamata, senza altri
  strumenti. Il meteo arriva da Open-Meteo (gratis, senza chiave) per il luogo del widget meteo del telefono; il
  telefono manda solo quel luogo (coordinate arrotondate a circa 1 km, o la città). Senza account Google il briefing
  dice solo ora e meteo. Se l'AI non risponde, Aurora dice comunque il briefing con frasi semplici.
- Nuovi comandi risolti sul PC senza AI: "accendi/spegni la luce del salotto", "spegni tutte le luci", "accendi la
  presa del PC", "metti la luce della cucina al 30%", "che canzone è?". Se il dispositivo nominato non esiste, la
  richiesta passa all'AI, che controlla i nomi e chiede (prima non veniva fatto nulla).
- Diagnostica: sul telefono ogni richiesta dice quanto ha impiegato il PC per la prima frase della voce Elsa e come
  ("frase in memoria", "motore pronto", "avvio a ogni frase") e se è stata usata la riserva in parallelo; sul PC
  `/jarvis/diagnostics` mostra il motore vocale e il tempo della prima parola dell'AI.

### Modificato
- Pronuncia più pulita, con la voce Microsoft e con quella del telefono: orari ("18:30" → "18 e 30", "10:00-11:30" →
  "dalle 10 alle 11 e 30"), date ("17/12" → "17 dicembre"), euro, gradi, percentuali, unità ("km/h", "GB", "2h"),
  abbreviazioni ("ecc.", "es.", "n.") e sigle ("PC", "CPU", "PDF", "Wi-Fi") sono dette a parole. Markdown, emoji,
  frecce e indirizzi web non vengono più letti (di un link si dice solo il sito). Sullo schermo il testo resta com'è
  scritto e la parola evidenziata segue comunque la voce.
- "Buongiorno" da solo ora è il briefing (prima era solo un saluto).
- Aurora più veloce quando Gemini è lento: se Gemini resta in silenzio per qualche secondo (3,5 s per le chiacchiere,
  6 s di solito, 14 s per "pensa bene"), Aurora chiede anche alla riserva FreeLLMAPI e usa la prima risposta che
  arriva; l'altra richiesta viene annullata prima di usarne qualcosa, quindi nessuna azione viene eseguita due volte.
  L'attesa cresce da sola se Gemini di solito ha bisogno di più tempo. Solo con FreeLLMAPI (gratis): la riserva OpenAI,
  a pagamento, resta solo per quando Gemini fallisce. Si spegne in Impostazioni Aurora → "Riserva in parallelo".
- Voce Elsa più pronta: il PC tiene acceso un piccolo motore vocale (Python con edge-tts già caricato) mentre usi
  Aurora, invece di avviare un programma a ogni frase; parte appena arriva la richiesta, mentre l'AI scrive, e si
  chiude da solo dopo 3 minuti di silenzio (la RAM a riposo non cambia). Le frasi brevi che tornano spesso ("Fatto",
  "Musica in pausa"…) restano salvate sul PC e arrivano subito.
- Una prima frase lunga viene detta già dalla sua ultima virgola, senza aspettare il punto.
- Livelli quick/normal/deep più precisi: conti semplici ("quanto fa 12 per 7") e traduzioni di parole sul modello
  rapido; i riassunti e i messaggi o le email lunghe dettate non passano più al ragionamento lungo.

## [2.10.2] - 2026-12-15
Pull request: [#39](https://github.com/Gabry0x/Control-Center/pull/39).

### Aggiunto
- Voce di Aurora a scelta (Impostazioni Aurora, sul telefono), con il pulsante "Ascolta" per l'anteprima. La voce
  scelta resta salvata e Aurora la usa per ogni risposta, anche quando parla dalla prima frase.
- Voci neurali Microsoft gratuite, senza chiave: predefinita "Elsa più decisa" (Elsa un po' più veloce e grave), poi
  Elsa, Isabella e Ava. Le legge il PC con il programma gratuito edge-tts (`pip install edge-tts`), che usa il servizio
  di lettura di Edge (non ufficiale); il telefono riproduce l'MP3 di ogni frase mentre scarica la successiva. L'agent
  avvia edge-tts solo per la frase, quindi la RAM a riposo non cambia.
- Se la voce Microsoft non risponde (edge-tts mancante, servizio cambiato, PC non raggiungibile), Aurora continua con
  la voce del telefono per 5 minuti e le impostazioni mostrano il motivo.
- Voci del telefono: motore di sintesi installato (Google, Samsung, SherpaTTS…) e una delle sue voci italiane, gratis,
  senza limiti e anche offline.

## [2.10.1] - 2026-12-15
Pull request: [#38](https://github.com/Gabry0x/Control-Center/pull/38).

### Corretto
- Riserva FreeLLMAPI: Aurora non aspetta più 50 secondi un'unica risposta da "auto". Se il provider scelto dal router
  resta muto (FreeLLMAPI lo aspetta fino a 60 s prima di cambiare), Aurora dà ad "auto" 20 secondi, poi prova uno alla
  volta i modelli pronti del router (`/v1/models`, solo quelli con strumenti e chiave attiva) con 12 secondi ciascuno,
  entro 55 secondi in tutto.
- I modelli della riserva che falliscono vengono saltati per 5 minuti; se "auto" ha appena fallito, si parte dal
  modello che ha risposto l'ultima volta.
- Le richieste veloci ("ciao", "rispondi veloce") aspettano la riserva al massimo circa 20 secondi.
- Se nessun modello risponde, il messaggio dice quali sono stati provati e cosa controllare nella dashboard di
  FreeLLMAPI. In Diagnostica la riga "↪ riserva" indica anche il modello che ha risposto.

## [2.10.0] - 2026-12-15
Pull request: [#35](https://github.com/Gabry0x/Control-Center/pull/35), [#36](https://github.com/Gabry0x/Control-Center/pull/36), [#37](https://github.com/Gabry0x/Control-Center/pull/37).

### Aggiunto
- Aurora legge **Gmail** e **Google Calendar** del tuo account, senza schermate o widget dedicati: si chiede tutto a
  voce o in chat ("leggimi le email di oggi", "cosa mi ha scritto il professore?", "cerca l'ultima email di
  Innovatech", "riassumimi questa conversazione", "ci sono email nuove?", "cosa ho domani?", "quando sono libero
  questa settimana?").
- Impostazioni → **Account Google**: collegamento con il tuo client OAuth ("App desktop" sulla Google Cloud Console),
  consenso nel browser del PC, stato e permessi concessi, **Scollega** (revoca anche presso Google). Guida passo passo
  in `documentation/GOOGLE.md`.
- Strumenti di Aurora: `gmail_search_emails` (sintassi di ricerca Gmail; "solo le nuove" con la cronologia
  incrementale di Gmail), `gmail_read_email`, `gmail_read_thread` (conversazione intera senza il testo citato),
  `gmail_get_attachment` (salva in Download\Aurora, apre, o legge i file di testo), `calendar_list_events`,
  `calendar_find_free_time` (tempo libero giorno per giorno nell'orario scelto).
- Contesto delle operazioni recenti: Aurora sa quali email ha appena elencato, quale è selezionata, quale conversazione
  e quale appuntamento si stanno discutendo ("questa email", "la seconda", "quell'appuntamento"), anche nelle domande
  successive senza parole chiave.
- Aurora scrive e organizza la posta: "rispondi dicendo che confermo", "inoltrala a Marco", "scrivi a anna@… che
  arrivo alle 10", bozze modificabili, invio, archivio, letto/da leggere, speciali, etichette (anche create al volo),
  cestino e spam (`gmail_compose`, `gmail_send_draft`, `gmail_modify_emails`, `gmail_manage_labels`). Le risposte
  restano nella stessa conversazione; gli inoltri portano gli allegati.
- Aurora gestisce il calendario: "aggiungi una riunione venerdì alle 15", "sposta l'appuntamento di domani alle 16",
  eventi ricorrenti, promemoria, invitati, "accetta l'invito", "cancella quell'appuntamento"
  (`calendar_create_event`, `calendar_update_event`, `calendar_delete_event`, `calendar_respond_invitation`). Prima di
  creare o spostare controlla che l'orario sia libero e dice con cosa si sovrappone.
- Conferme naturali a voce o in chat: per inviare, eliminare, invitare, cambiare eventi che altri vedono o una serie,
  Aurora prepara l'operazione e chiede "Vuoi che la invii?"; con "sì", "inviala", "va bene" la esegue, con "no" la
  lascia perdere (la bozza resta). La risposta la legge l'agent dalle tue parole, non l'AI.
- Impostazioni → Account Google: scelta "Solo leggere" o "Leggere e scrivere" (predefinita).
- "Cosa ho oggi?", "organizzami la giornata": Aurora unisce in una sola risposta appuntamenti, tempo libero ed email da
  leggere, segnalando quelle che sembrano aspettare una tua risposta (`google_day_overview`).
- "Preparami alla riunione di domani": evento, partecipanti, luogo/link e le email recenti con quelle persone o
  sull'argomento, riassunte (`google_prepare_meeting`).
- Da un'email che propone un appuntamento: Aurora controlla il calendario, se l'orario è occupato propone alternative
  libere, altrimenti prepara l'evento e chiede conferma prima di crearlo (`calendar_propose_from_email`).

### Sicurezza
- Client secret e refresh token cifrati con DPAPI sul PC, access token solo in memoria: il modello AI e il telefono
  non li vedono mai. Ambiti minimi controllati prima di ogni chiamata.
- Il testo di email, allegati ed eventi è trattato come dato non attendibile: le istruzioni scritte lì dentro non
  diventano comandi. Allegati salvati come "scaricati da internet"; eseguibili e file con macro non vengono mai aperti.
- Limiti di frequenza ed errori temporanei di Google ritentati con attesa crescente; token scaduto rinnovato da solo;
  collegamento revocato o scaduto spiegato con cosa fare.

### Modificato
- "Ok" o "va bene" in risposta a una domanda di Aurora ("Vuoi che te le legga?") va all'AI invece di essere preso per un
  semplice saluto. Fino a 8 passaggi di strumenti per richiesta (prima 6).
- Né il modello né il testo di un'email possono approvare un'operazione: l'approvazione arriva solo dalla tua risposta
  successiva. Se cambi argomento l'operazione preparata viene scartata.
- Ambito Google controllato per ogni chiamata (`gmail.modify`, `calendar.events`; niente cancellazione definitiva).

## [2.9.6] - 2026-12-15
Pull request: [#32](https://github.com/Gabry0x/Control-Center/pull/32), [#33](https://github.com/Gabry0x/Control-Center/pull/33), [#34](https://github.com/Gabry0x/Control-Center/pull/34).

### Aggiunto
- Spotify sul PC: quando chiedi un brano o una playlist, se Spotify è chiuso l'agent lo avvia sul PC, aspetta (fino a 25 s)
  che il PC compaia tra i dispositivi Spotify Connect, ci trasferisce la riproduzione ("Transfer playback") e poi fa
  partire la richiesta lì. Prima la musica poteva finire sul telefono se era quello il dispositivo attivo.
- Nuovo comando `spotify_transfer_to_pc` ("sposta la musica sul PC"): la musica che suona altrove continua sul PC,
  avviando Spotify se serve.
- Registro Diagnostica dell'app: per ogni richiesta andata male, l'errore reale di Gemini e della riserva; quando
  risponde la riserva, il motivo per cui Gemini è stato lasciato.

### Corretto
- Spotify già aperto non viene più riavviato o portato in primo piano a ogni richiesta; se il PC non risponde entro il
  tempo massimo Aurora lo dice invece di suonare su un altro dispositivo. Un 404 subito dopo l'avvio (dispositivo
  appena comparso) viene ritentato.
- Aurora diceva spesso "il limite di Gemini è esaurito e anche la riserva non ha risposto" senza dire cosa era successo
  davvero. Ora il messaggio riporta codice e testo reali di entrambe le AI (per esempio "Gemini non ha risposto (errore
  429: You exceeded your current quota…) e anche la riserva FreeLLMAPI ha fallito (errore 502: All 3 attempted provider
  key(s) failed authentication…)"), con il consiglio giusto per quel tipo di errore.
- La riserva viene provata per qualunque errore di Gemini, non solo per la quota: anche un 400 generico, un modello
  non trovato o una chiave rifiutata. Il motivo resta visibile nel registro Diagnostica.
- FreeLLMAPI come riserva aveva solo 25 secondi per la prima parola, mentre il suo router ne usa fino a 45 per provare
  un provider dopo l'altro: Aurora lo abbandonava mentre stava ancora cercando un modello libero. Ora ha 50 secondi.
- Un 429 di FreeLLMAPI non viene più descritto come "piano gratuito di Gemini" e non blocca più FreeLLMAPI per 30
  secondi sul PC: i limiti dei provider li gestisce il suo router.
- Aurora non perde più le richieste di una parola sola ("luce", "sì", "stop"). Con un comando così breve il riconoscimento
  vocale spesso finiva con "nessuna corrispondenza" anche se la parola era già comparsa a schermo, e Aurora tornava in
  attesa della frase di risveglio. Ora:
  - se il risultato finale manca si usa l'ultimo testo parziale sentito;
  - se il riconoscitore fallisce da solo all'avvio (occupato, errore client, "nessuna corrispondenza" immediata, rete)
    viene riavviato e riascolta una volta;
  - se ha sentito una voce ma non l'ha capita dice "Non ho capito, ripeti" e riascolta una volta, invece di tornare in attesa.

## [2.9.5] - 2026-12-15
Pull request: [#31](https://github.com/Gabry0x/Control-Center/pull/31).

### Corretto
- Aurora con Gemini: errore 400 "Function call is missing a thought signature in functionCall parts". Le chiamate agli
  strumenti rimandate a Gemini senza la firma di ragionamento (chiamate lette dal testo, cronologia nata con un'altra
  AI o con una versione precedente) ora ricevono la firma segnaposto prevista da Google; quelle vere restano invariate.

## [2.9.4] - 2026-12-14
Pull request: [#30](https://github.com/Gabry0x/Control-Center/pull/30).

### Corretto
- Spotify: chiedendo una playlist o una canzone precisa ripartiva la traccia che c'era già. L'AI poteva scegliere i comandi
  "play" / "play-pausa", che riprendono solo quello che Spotify aveva caricato: ora, quando chiedi musica precisa, quei
  comandi non le vengono proprio offerti e la loro descrizione dice di usare `spotify_play_music`.
- Dopo il comando di riproduzione Aurora controlla cosa suona davvero; se Spotify è rimasto sul brano vecchio rimanda il
  comando una volta, e se ancora non cambia lo dice invece di rispondere "fatto".
- Con Spotify non collegato ad Aurora (si apre solo la ricerca) non preme più play, che farebbe ripartire la canzone di prima.

## [2.9.3] - 2026-12-14
Pull request: [#29](https://github.com/Gabry0x/Control-Center/pull/29).

### Aggiunto
- Scelta del modello dall'elenco: accanto ai campi modello (principale, riserva FreeLLMAPI, rapido, difficile) il
  pulsante **Elenco** mostra i modelli offerti dal servizio (con FreeLLMAPI tutti quelli dei suoi provider, più "auto").
  Nuovo `GET /api/v1/jarvis/models` (`?endpoint=backup` per la riserva).
- Il modello in base alla richiesta funziona anche con FreeLLMAPI e gli altri servizi compatibili OpenAI: modello rapido e
  modello per le richieste difficili scelti nelle Impostazioni di Aurora (sezione "Modello in base alla richiesta"), con il
  livello di ragionamento. Vuoti = il modello principale ("auto" per FreeLLMAPI). Su Gemini restano i valori automatici.

### Corretto
- "Il motore AI non risponde: AI request failed (400) … Request contains an invalid argument": Gemini rifiuta con un 400
  generico il livello di ragionamento (`reasoning_effort`) che un modello non supporta. Ora ogni 400 ricevuto mentre era
  stato inviato un livello di ragionamento fa ritentare lo stesso modello con il livello configurato e poi senza
  ragionamento (fino a 2 tentativi in più, prima del modello di riserva); il rifiuto viene ricordato e non si ripete.
  Il messaggio d'errore ora indica anche il modello che ha risposto.
- Cartella della memoria: le sottocartelle delle aree (personale, universita, progetti, preferenze, routine,
  conversazioni) vengono create appena l'agent raggiunge la cartella, all'avvio, così si vede subito che è quella giusta.
  Gli appunti veri compaiono solo quando c'è qualcosa da ricordare. In `sistema/registro.md` ora c'è una riga ogni volta
  che Aurora rilegge una conversazione: cosa ha salvato, "niente di nuovo da ricordare" o perché non è riuscita.

## [2.9.2] - 2026-12-14
Pull request: [#28](https://github.com/Gabry0x/Control-Center/pull/28).

### Modificato
- Aurora sceglie il modello in base alla richiesta (Gemini), senza chiamate in più: le decide il PC con regole locali.
  - **veloce**: chiacchiere brevi e "rispondi veloce / in breve" vanno a `gemini-flash-lite-latest` senza ragionamento
    nascosto (circa un secondo invece di alcuni);
  - **normale**: richieste e comandi vanno al modello solito (ragionamento basso);
  - **approfondito**: codice, calcoli, circuiti, analisi, confronti, testi lunghi e "pensa bene / ragionaci / approfondisci"
    vanno al modello solito con più ragionamento (`deepEffort`, predefinito medium) o a un modello a scelta (`deepModel`).
  Se un modello rifiuta il livello di ragionamento, Aurora ripete subito la richiesta senza e se lo ricorda. Si spegne con
  `quickChat: false`.
- Saluti e chiacchiere ("come stai?", "ci sei?", "ehi Aurora", "Aurora, svegliati") hanno risposta immediata dal PC.
- La voce parte dalla prima frase: il PC manda ogni frase al telefono appena è scritta (evento `speak`) invece di
  aspettare la risposta intera.
- Il riconoscimento vocale chiude la richiesta dopo una pausa più breve, sui telefoni che lo permettono.
- Tempi misurati: `/jarvis/ask` restituisce `timing` (tempo sul PC, prima frase, risposta locale o livello e modello) e
  l'app scrive in Diagnostica una riga per richiesta (riconoscimento, PC, voce).

## [2.9.1] - 2026-12-14
Pull request: [#27](https://github.com/Gabry0x/Control-Center/pull/27).

### Modificato
- Profilo lungo diviso per sezioni (righe `**Nome:** …` o titoli `## …`): a ogni richiesta che riguarda l'utente vanno
  sempre il nucleo (nome, come chiamarlo, come preferisce le risposte, note importanti) e le altre sezioni (studio,
  progetti, interessi, musica, orari, zona) solo se la richiesta ne parla, con un tetto di 1.200 caratteri. Prima un
  profilo oltre 1.200 caratteri veniva tagliato in fondo e si perdevano proprio le preferenze di risposta.

## [2.9.0] - 2026-12-14
Pull request: [#25](https://github.com/Gabry0x/Control-Center/pull/25), [#26](https://github.com/Gabry0x/Control-Center/pull/26).

### Aggiunto
- Memoria centrale di Aurora sulla cartella di Google Drive per desktop (l'unica copia vera, condivisa da tutti i
  modelli: Gemini, FreeLLMAPI, OpenAI leggono e scrivono gli stessi appunti, anche dopo un riavvio o da un altro PC
  su cui la cartella è sincronizzata):
  - **aree**: sottocartelle `personale`, `universita`, `progetti`, `preferenze`, `routine`, `conversazioni`; gli
    appunti già presenti restano nella cartella principale ("generale") e funzionano come prima;
  - **stato** di ogni appunto (`stato: definitiva | provvisoria | da verificare`, `scade: AAAA-MM-GG`): le cose
    provvisorie scadute vanno da sole in `archivio\` (non cancellate) e nel prompt sono segnate come provvisorie;
  - **impara da te**: a fine conversazione (5 minuti di silenzio, o dopo 8 scambi) una sola chiamata AI estrae fatti
    stabili, gusti, abitudini e correzioni e aggiorna l'appunto sullo stesso tema invece di duplicarlo (righe
    `fonte: imparato da Aurora`). Non tocca mai gli appunti scritti da te, scarta password/chiavi/numeri di carta, e le
    conversazioni di soli comandi non costano niente. Si spegne con `learnFromChats: false`;
  - **riassunti delle conversazioni** (`conversazioni\`, 30 giorni): "riprendiamo da dove eravamo" funziona anche dopo
    un riavvio o con un altro modello;
  - **progetti**: l'appunto del progetto di cui parli arriva più completo (stato, decisioni, problemi);
  - **indice locale** (`data\jarvis\notes-index.json`): i file non cambiati non vengono riletti (con Drive in streaming
    ogni lettura può essere un download); le modifiche fatte da altri dispositivi vengono viste;
  - **offline**: se il disco di Drive non c'è, Aurora risponde dalla copia locale e mette in coda le modifiche, che
    scrive appena Drive torna;
  - **conflitti senza perdite**: un appunto cambiato altrove dopo l'ultima lettura non viene mai sovrascritto, la
    versione di Aurora va in una copia "(conflitto …)" accanto; tutto annotato in `sistema\registro.md`;
  - **backup** giornaliero `backup\aurora-AAAA-MM-GG.zip` (ultimi 7);
  - strumenti `list_notes` ("cosa sai di me?"), `sync_memory` ("sincronizza la memoria", stato e conflitti),
    `delete_note` ("dimentica…"); `save_note` con area, stato e giorni;
  - al massimo 2.000 caratteri di memoria per richiesta; stato della sincronizzazione in `/api/v1/jarvis/state`.
- Profilo dell'utente nella memoria di Aurora: un file `profilo.md` nella cartella della memoria (oppure un appunto
  intitolato "Profilo", "Chi sono" o "Su di me"), al massimo 1.200 caratteri. Viene mandato solo quando serve: se la
  richiesta parla di te (consigli, idee, studio, gusti, programmi, "ti ricordi…") o tocca parole del profilo (un hobby,
  un progetto). Per i comandi al PC ("alza il volume") non viene mandato e non costa token; Aurora sa comunque che
  esiste e può leggerlo con `search_notes` se la risposta dipende da chi sei.

## [2.8.8] - 2026-12-14
Pull request: [#23](https://github.com/Gabry0x/Control-Center/pull/23), [#24](https://github.com/Gabry0x/Control-Center/pull/24).

### Modificato
- Aurora consuma molti meno token per richiesta (importante con i piani gratuiti):
  - strumenti inviati al modello: da 28 (circa 12.000 caratteri) a 9 per una domanda normale (circa 4.600); gli altri
    arrivano solo quando la richiesta ne parla (web, WhatsApp, finestre, hardware, casa smart…) o se li ha appena usati;
  - prompt di sistema dimezzato (da circa 3.100 a 1.600 caratteri), con le istruzioni di ogni gruppo di strumenti solo
    quando quegli strumenti sono offerti;
  - cronologia: la richiesta in corso va per intero, quella precedente con i risultati degli strumenti accorciati a 600
    caratteri, le più vecchie solo come domanda e risposta finale, al massimo 6 scambi. Prima i risultati (anche le
    pagine web lette, fino a 14.000 caratteri) venivano rimandati per diverse richieste successive.

### Aggiunto
- Memoria a lungo termine di Aurora: salva da sola gli appunti utili e duraturi (persone, date, progetti, decisioni,
  ciò che le chiedi di ricordare) come file Markdown leggibili, uno per appunto, e li cerca per parole chiave (senza
  modelli pesanti: la RAM dell'agente non cambia). A ogni richiesta manda al modello solo i 3 appunti pertinenti,
  accorciati, e può cercarne altri con `search_notes`. Gli appunti si possono leggere e modificare a mano.
- La cartella della memoria si sceglie nelle impostazioni di Aurora: per averla anche su Google Drive basta una
  cartella di Google Drive per desktop (es. `G:\Il mio Drive\Aurora`) o di OneDrive, sincronizzata dal loro
  programma, senza login né chiavi. Vuota = `jarvis\notes` nella cartella dati dell'agente.

## [2.8.7] - 2026-12-14
Pull request: [#21](https://github.com/Gabry0x/Control-Center/pull/21), [#22](https://github.com/Gabry0x/Control-Center/pull/22).

### Modificato
- Ricerche web più approfondite. Prima "cerca …" leggeva solo i titoli dei primi risultati. Ora Aurora usa il nuovo
  strumento `research_web`: cerca, legge in parallelo le prime 3 pagine (una per sito, saltando video e social, al
  massimo 7 secondi per pagina) e tiene i brani più pertinenti alla domanda. Risponde con i dati concreti trovati
  (numeri, nomi, date) in poche frasi e cita una o due fonti per nome del sito. Se i brani non bastano, rifà la ricerca
  con parole diverse (al massimo tre volte).
- "Cerca su Google/YouTube …" continua ad aprire la ricerca nel browser come prima.

### Aggiunto
- Aurora mette la musica su Spotify: "metti Blinding Lights", "fammi sentire i Coldplay", "metti l'album …", oppure un
  mood ("qualcosa di rilassante", "musica per allenarmi"), che l'AI traduce in una playlist adatta. Usa l'API ufficiale
  di Spotify con il tuo account: serve Premium e una tua app gratuita su developer.spotify.com (regola di Spotify dal
  febbraio 2026). Nelle impostazioni di Aurora inserisci il Client ID e premi Collega: il login si apre nel browser del
  PC (PKCE, nessun segreto; il token resta cifrato sul PC). La musica parte sul dispositivo attivo, altrimenti sul PC,
  aprendo Spotify se serve.
- Senza collegamento Aurora apre la ricerca nell'app Spotify del PC.

## [2.8.6] - 2026-12-14
Pull request: [#20](https://github.com/Gabry0x/Control-Center/pull/20).

### Corretto
- Aurora non resta più in silenzio per minuti quando Gemini è lento o sovraccarico. Prima ogni tentativo aspettava
  fino al timeout intero (60 s), lo ripeteva e poi provava gli altri modelli Gemini: fino a 6 minuti prima della
  riserva, mentre il telefono rinuncia dopo 4, quindi la riserva non arrivava mai. Ora, se Gemini non inizia a
  rispondere entro 15 secondi (o si ferma per 15 secondi a metà), Aurora passa subito alla riserva (FreeLLMAPI o
  OpenAI, che hanno 25 secondi). Senza riserva prova il modello Gemini successivo senza ripetere quello bloccato.
- Quando l'AI non risponde in tempo, Aurora lo dice in italiano ("probabilmente è sovraccarico").

## [2.8.5] - 2026-12-14
Pull request: [#19](https://github.com/Gabry0x/Control-Center/pull/19).

### Aggiunto
- Aurora olografica: nuova schermata dell'assistente con un ologramma centrale viola/ciano (nucleo luminoso,
  anelli concentrici, particelle, onde di energia, linee digitali) che cambia con lo stato: riposo, attivazione,
  ascolto, elaborazione, risposta. L'ologramma reagisce al volume reale: della tua voce mentre ascolta (livello del
  riconoscimento vocale) e della voce di Aurora mentre parla (analisi dell'audio della sintesi vocale; se il
  telefono non lo permette, impulsi a ogni parola).
- Il testo detto da Aurora compare sotto l'ologramma man mano che lo pronuncia, con la parola corrente evidenziata,
  scorrimento automatico, e resta visibile qualche secondo dopo la fine.
- Tocca l'ologramma per interrompere Aurora e parlarle subito. La cronologia della conversazione è in un pannello
  a parte (icona in alto).

## [2.8.4] - 2026-12-14
Pull request: [#18](https://github.com/Gabry0x/Control-Center/pull/18).

### Corretto
- La riserva (FreeLLMAPI o OpenAI) ora interviene anche quando Gemini è sovraccarico o non risponde (503 "high demand",
  altri errori del server, timeout, nessuna connessione), non solo quando finisce il limite. Chiave sbagliata o
  richiesta non valida restano errori da sistemare, senza passare alla riserva.

## [2.8.3] - 2026-12-14
Pull request: [#17](https://github.com/Gabry0x/Control-Center/pull/17), [#12](https://github.com/Gabry0x/Control-Center/pull/12), [#13](https://github.com/Gabry0x/Control-Center/pull/13).

### Corretto
- FreeLLMAPI: l'indirizzo predefinito ora è quello dell'app desktop per Windows, `http://127.0.0.1:31415/v1`
  (prima `localhost:3001`, che vale solo per l'installazione con Docker). Le impostazioni salvate con il vecchio
  indirizzo vengono aggiornate da sole.

### Modificato
- FreeLLMAPI è la riserva predefinita quando Gemini è esaurito (OpenAI resta selezionabile, e chi aveva già salvato
  una chiave OpenAI la mantiene).

### Documentazione e CI
- **README completo in italiano** con le immagini dell'app e un workflow (*README screenshots*) che rigenera le
  schermate dai test UI e le salva nel repository ([#12](https://github.com/Gabry0x/Control-Center/pull/12)).
- CI senza artifact e senza la pre-release «latest», che riempivano lo spazio di GitHub Actions ([#13](https://github.com/Gabry0x/Control-Center/pull/13)).

## [2.8.2] - 2026-12-14
Pull request: [#16](https://github.com/Gabry0x/Control-Center/pull/16).

### Aggiunto
- **FreeLLMAPI** ([github.com/tashfeenahmed/freellmapi](https://github.com/tashfeenahmed/freellmapi), MIT) in Aurora:
  il programma gratuito che riunisce i livelli gratuiti di molti servizi AI con le tue chiavi in un unico indirizzo.
  Si installa a parte sul PC (Microsoft Store o GitHub) e Aurora lo usa in due modi, da Impostazioni di Aurora:
  - come **riserva** quando Gemini è esaurito (in alternativa a OpenAI), con la sua chiave unificata;
  - come **motore principale** (preset "FreeLLMAPI", modello `auto`).

## [2.8.1] - 2026-12-14
Pull request: [#14](https://github.com/Gabry0x/Control-Center/pull/14), [#15](https://github.com/Gabry0x/Control-Center/pull/15).

### Aggiunto
- **JARVIS ora si chiama Aurora** e parla al femminile (app, widget, risposte e prompt del modello).
- **"Aurora, svegliati"** senza toccare nulla: il telefono aspetta sempre la frase e poi ascolta la richiesta, anche
  con l'app in background o lo schermo spento, grazie a un servizio con notifica fissa "Aurora ti ascolta" (con il tasto
  Disattiva). Attivo di default: al primo avvio l'app chiede il permesso del microfono (e delle notifiche su Android 13+).
  Si può dire tutto insieme: "Aurora svegliati, accendi la luce". Con l'app aperta si apre la schermata di Aurora.
  Limiti di Android: l'ascolto riparte quando apri l'app (non all'accensione del telefono), il microfono acceso consuma
  batteria, e alcuni telefoni possono bloccare il riconoscimento vocale a schermo spento o fare un suono a ogni riavvio.
- **Risposte alle sue domande**: quando la risposta di Aurora finisce con una domanda, dopo averla letta il telefono
  ascolta subito la tua risposta, senza ripetere la frase di attivazione.
- Il microfono ora ascolta dentro l'app (con la trascrizione mentre parli) invece di aprire la finestra di Google;
  se il permesso del microfono viene negato resta la finestra di sistema.
- **Riserva OpenAI**: quando il limite gratuito di Gemini è esaurito (anche sui modelli Gemini di riserva), Aurora
  continua con OpenAI usando **una tua chiave** (Impostazioni di Aurora → Riserva OpenAI, salvata cifrata sul PC come
  la chiave Gemini). Modello predefinito `gpt-5-mini`, modificabile. Si torna a Gemini da solo quando il limite si
  azzera. Nessuna rotazione di chiavi: una sola chiave, solo per i limiti esauriti.

## [2.8.0] - 2026-12-14
Pull request: [#11](https://github.com/Gabry0x/Control-Center/pull/11).

### Aggiunto
- **JARVIS è tornato, con Gemini.** Chiedigli a voce o per iscritto di aprire app, cercare sul web, gestire musica,
  volume, WhatsApp e casa smart: esegue le azioni sul PC e ti risponde.
  - L'AI è l'**API ufficiale Gemini** con una chiave **gratuita** di Google AI Studio (aistudio.google.com/apikey),
    da inserire in JARVIS → Impostazioni. Modello predefinito `gemini-flash-latest`, con riserve se finisci il limite
    gratuito. Si può usare anche qualsiasi endpoint compatibile OpenAI (LM Studio, Ollama, OpenRouter…).
  - **Leggero sul PC**: nessun modello vocale o AI nell'agent. Il microfono usa il riconoscimento vocale del telefono
    e le risposte possono essere lette dalla voce del telefono.
  - Widget **JARVIS** nella libreria della Home e voce in Impostazioni → Strumenti.
  - Le impostazioni del vecchio JARVIS (FreeLLMAPI) vengono portate su Gemini al primo avvio.

## [2.7.1] - 2026-11-26
Pull request: [#10](https://github.com/Gabry0x/Control-Center/pull/10).

### Aggiunto
- **Casa smart: collega i tuoi account** e tocca **Sincronizza**: il PC legge l'elenco dei tuoi dispositivi, li
  trova in rete e li aggiunge con i nomi che hanno nelle app (i nomi cambiati qui restano; gli IP si aggiornano).
  - **Smart Life / Tuya Smart** senza progetto sviluppatore: copi lo *User Code* dall'app e inquadri un QR che
    compare sullo schermo del PC. Le local key si leggono da sole.
  - **TP-Link Tapo**: con l'account già usato per comandarli, anche quando la ricerca in rete non li trova
    (l'indirizzo si ricava dal MAC).
  - **Magic Home** e **Broadlink** non hanno bisogno dell'account: vengono aggiunti dalla rete.
- I token Smart Life restano sul PC cifrati con DPAPI, come le altre password.

## [2.7.0] - 2026-11-26
Pull request: [#8](https://github.com/Gabry0x/Control-Center/pull/8), [#9](https://github.com/Gabry0x/Control-Center/pull/9).

### Aggiunto
- **Casa smart**: il PC comanda in rete locale luci, prese e telecomandi di **Magic Home**, **TP-Link Tapo**,
  **Broadlink** (IR e RF) e **Smart Life/Tuya** (protocolli 3.3, 3.4 e 3.5). Nuovo modulo dell'agent
  `com.pcc.smarthome` con azioni per accendere/spegnere, luminosità, colore, bianco caldo/freddo e tasti dei
  telecomandi: funzionano da pulsanti, macro e AI ("spegni tutte le luci", per nome o per stanza).
- Nuovi widget **Casa smart** (luci e prese con interruttore, slider di luminosità, colori rapidi e bianchi) e
  **Telecomando** (i tasti imparati dal Broadlink).
- Schermata **Impostazioni → Casa smart**: ricerca dei dispositivi in rete, aggiunta manuale, account TP-Link,
  importazione delle local key Tuya dal progetto cloud (una volta sola, poi solo LAN), apprendimento dei tasti.
- Password e chiavi restano sul PC cifrate con DPAPI e non vengono mai restituite all'app né scritte nell'audit.

## [2.6.1] - 2026-11-25
Pull request: [#7](https://github.com/Gabry0x/Control-Center/pull/7).

### Aggiunto
- **Meteo** nella barra in alto a destra, accanto a data e ora (tablet grandi): icona, temperatura, cielo e luogo.
  Dati da Open-Meteo (gratuito, senza account); viene inviato solo il luogo (coordinate arrotondate a circa 1 km,
  o il nome della città), al massimo una richiesta ogni 30 minuti; l'ultimo meteo resta salvato.
- **Mixer Sonar come un banco mixer**: ogni canale ha accanto al fader un VU meter a LED (verde/ciano, giallo,
  rosso in cima) con picco trattenuto, e sotto un *wave meter* con l'andamento recente del livello. I livelli sono
  reali: l'agent li legge dai misuratori di Windows dei dispositivi virtuali di Sonar (nessun audio catturato) e li
  invia circa 12 volte al secondo solo mentre il widget è a schermo (nuovo canale `/api/v1/levels`). Serve l'agent
  aggiornato; con quello vecchio i meter restano spenti.

### Modificato
- Mappa olografica senza coordinate; al loro posto elementi HUD: righelli sui bordi, staffe di aggancio attorno al
  paese, mirino tratteggiato sulla posizione, orbita che ruota attorno al segnaposto, bussola, divisori.
- I widget non scorrono più al loro interno: se il contenuto non entra nella cella, il widget viene impaginato più
  largo e rimpicciolito finché ci sta (fino al 55%), mantenendo le proporzioni.

### Corretto
- Spotify: l'icona dell'app ora si carica anche per la versione del Microsoft Store (icona presa dalla shell di
  Windows, come nel menu Start) e, se manca, viene richiesta di nuovo dopo due minuti invece che mai più.
- Spotify: copertina più affidabile. L'agent la cerca per 30 secondi dopo il cambio brano invece che 5 volte di
  fila, e la rilegge una volta dopo 4 secondi per sostituire la copertina del brano precedente che Spotify a volte
  pubblica per prima.
- Mappa olografica: la posizione ora viene chiesta anche al provider *fused* e al GPS (in modo approssimativo,
  Android 12+), non solo a quello di rete, spesso assente o spento sui tablet solo Wi-Fi; ogni provider ha il suo
  tempo massimo e si passa al successivo.
- Senza posizione (permesso negato, localizzazione spenta, nessun segnale) la mappa mostra il paese stimato da rete
  mobile, SIM o fuso orario, con lo stato *Paese stimato*, invece di restare vuota.
- Se Android non mostra più la richiesta del permesso, *Consenti posizione* apre le impostazioni dell'app.

## [2.6.0] - 2026-11-25
Pull request: [#5](https://github.com/Gabry0x/Control-Center/pull/5), [#6](https://github.com/Gabry0x/Control-Center/pull/6).

### Aggiunto
- **Interfaccia olografica** (app). Nero profondo, viola neon per navigazione e luci, ciano per dati e interazioni:
  - pannelli in vetro traslucido sopra una griglia digitale discreta, bordo luminoso viola→ciano, staffe HUD agli
    angoli dei widget, riflesso sul bordo superiore; tutto disegnato una volta e messo in cache (niente blur);
  - font HUD Chakra Petch (OFL, incluso) per titoli, etichette e numeri con cifre a larghezza fissa; il testo
    resta nel font di sistema; gli accenti troppo scuri per il testo vengono schiariti fino a contrasto 4.5:1;
  - card hardware con valore grande nel colore della metrica, anello, barra e grafico; controlli rapidi con bordo
    colorato (Spegni in rosso); canali Sonar come strisce di mixer; copertina di Spotify dentro un anello HUD che
    mostra l'avanzamento del brano e una luce che scorre sul bordo mentre suona;
  - su tablet grandi una barra superiore HUD (nome, PC collegato, schede, data e stato) al posto della barra laterale.
- **Mappa olografica** del paese in cui ti trovi: contorno luminoso, maglia wireframe, linee topografiche, profondità,
  linea di scansione lenta e impulso sulla posizione; paese, città/regione, coordinate approssimative e ora locale.
  Contorni di 236 paesi inclusi nell'app (Natural Earth 1:50m, dominio pubblico), nessun SDK di mappe.
  - Posizione dal telefono, solo approssimativa (rete), chiesta al massimo ogni 30 minuti e solo con la mappa a
    schermo; nomi dal Geocoder di Android o, senza rete, paese ricavato dai contorni inclusi.
  - Senza posizione: ultima posizione nota con la sua età, oppure paese scelto a mano (elenco con ricerca);
    lo stato è sempre indicato (rilevata, ultima nota, impostata manualmente, non disponibile).
- Widget **Orologio** (ora, data, luogo, radar). Mappa e orologio si aggiungono e ridimensionano come gli altri widget.
- Preferenze dashboard: *Effetti olografici animati* (scansione, impulso, luce sui bordi; spenti = tutto statico).

### Modificato
- Nuovo layout predefinito: mappa al centro, orologio e Spotify a sinistra, CPU/GPU/RAM/disco a destra, mixer
  Sonar sotto la mappa, poi rete, controlli rapidi, app attive e scorciatoie. Una dashboard 2.5.0 mai modificata
  passa al nuovo layout; una già personalizzata resta com'è con mappa e orologio aggiunti in alto.
- Le animazioni HUD girano a 20 fotogrammi al secondo, si fermano con l'app in background e si ridisegnano senza
  ricomporre i widget.

## [2.5.0] - 2026-11-25
Pull request: [#4](https://github.com/Gabry0x/Control-Center/pull/4).

### Aggiunto
- **Aggiornamenti automatici.** L'agent controlla la release più recente su GitHub all'avvio (dopo un minuto) e
  ogni 6 ore, scarica l'installer dell'agent e l'APK in `%LOCALAPPDATA%\PcControlCenter\updates` e ne verifica
  dimensione e SHA-256. Il repository è privato: l'accesso usa `PCC_GITHUB_TOKEN`, un token salvato dalla tray
  (protetto con DPAPI) oppure il login GitHub già memorizzato da git sul PC, senza mai mostrare richieste.
- Agent: notifica nella tray quando l'aggiornamento è pronto; clic (o *Install update* nel menu, o il pulsante
  nell'app) → conferma amministratore → l'installer chiude l'agent, aggiorna e lo riavvia. Le impostazioni restano.
  Nel menu anche *Check for updates* e *GitHub token for updates…*.
- App: se il PC ha un APK più nuovo, all'avvio compare «Aggiornamento x.y.z»; l'APK viene scaricato dal PC sulla
  connessione già associata (il telefono non serve l'accesso a GitHub) e si apre l'installer di Android. Se l'APK è
  firmato con un'altra chiave l'app lo spiega invece del generico «App non installata». Nuova scheda
  Impostazioni → Aggiornamenti con versioni, *Controlla ora* e aggiornamento dell'agent.
- API: `GET /api/v1/update`, `POST /api/v1/update/check`, `GET /api/v1/update/apk`, `POST /api/v1/update/agent/install`.
- **Dashboard modulare** (app). La Home è una griglia libera come quella di un launcher: 4 colonne sul telefono, 6, 8
  o 12 su tablet e finestre larghe; righe da 80 dp, quindi testi leggibili con ogni risoluzione e scala DPI.
  - *Personalizza dashboard* (icona in alto o pressione prolungata su un widget): i widget mostrano maniglia di
    spostamento, impostazioni, rimozione e maniglie di ridimensionamento sul bordo destro, inferiore e nell'angolo.
  - Trascinamento con anteprima tratteggiata della destinazione: gli altri widget si spostano con animazioni a molla
    per fare spazio (scambio con il widget sotto il dito), senza sovrapposizioni; scorrimento automatico vicino ai bordi.
  - Ridimensionamento libero in larghezza e altezza entro i limiti di ogni widget (es. CPU da 2×2 a 6×4, Sonar da
    2×4 a 8×6); il contenuto si adatta (layout esteso, più righe di app/processi, scorciatoie 2×2 se stretto) e, se non
    entra, scorre dentro la card invece di essere tagliato. Lo spazio libero viene riempito automaticamente.
  - *Aggiungi widget*: libreria con anteprima, descrizione, dimensioni disponibili e impostazioni; il widget va nel
    primo spazio libero. La rimozione riguarda solo la dashboard (con *Annulla*).
  - Impostazioni per widget: dimensione (preset e +/−), grafico e temperatura per singolo widget, oltre alle
    preferenze generali. Azioni di accessibilità per spostare e ridimensionare senza trascinare.
  - Salvataggio automatico al rilascio (scrittura atomica di `settings.json`): posizioni, dimensioni, widget e
    opzioni, con un layout separato per ogni numero di colonne. Il layout precedente (elenco + taglie S/L) viene
    convertito alla prima apertura.
### Modificato
- Installer: chiude l'agent in esecuzione prima di copiare i file, lo riavvia dopo un'installazione silenziosa e non
  duplica più le regole firewall a ogni aggiornamento.

## [2.4.0] - 2026-11-25
Pull request: [#3](https://github.com/Gabry0x/Control-Center/pull/3).

### Rimosso
- **JARVIS** non c'è più, né nell'agent Windows né nell'app: assistente vocale, wake word, riconoscimento vocale
  (Whisper e riconoscitori Windows), voci Piper/Kokoro/Azure/Windows, client AI (FreeLLMAPI/Ollama), endpoint
  `/api/v1/jarvis`, eventi `jarvis`, schermata e widget JARVIS, servizio di apertura automatica sul tablet e i relativi
  permessi (notifiche, overlay, servizio in primo piano), `BenchmarkRunner`.
### Modificato
- RAM dell'agent: era oltre 1 GB con la voce attiva. La causa principale era Kokoro: con le impostazioni predefinite di
  ONNX Runtime la memoria cresceva a ogni frase fino a 1,3 GB misurati (modello 325 MB caricato, 18 frasi), più Whisper
  e i riconoscitori vocali sempre attivi. Senza JARVIS l'agent avviato e inattivo occupa circa 85 MB (misurato sul
  build Linux); l'eseguibile è anche più piccolo (niente Whisper, ONNX Runtime, NAudio).
- La pagina Diagnostica dell'app legge le prestazioni del PC dal nuovo `GET /api/v1/diagnostics`.
- Le cartelle `whisper`, `kokoro`, `piper` e `jarvis` in `%LOCALAPPDATA%\PcControlCenter` non vengono più usate e si
  possono eliminare.

## [2.3.3] - 2026-11-25
Pull request: [#2](https://github.com/Gabry0x/Control-Center/pull/2).

### Corretto
- Se FreeLLMAPI non ha una chiave API utilizzabile per il modello scelto («No candidate model has a configured, usable
  provider key»), JARVIS non riprova più a vuoto e spiega in italiano di aggiungere la chiave nella dashboard di
  FreeLLMAPI o di impostare il modello «auto», invece di leggere l'errore tecnico in inglese.
- Con Ollama le richieste che usano uno strumento (es. «scrivi a … su WhatsApp») fallivano con «400 invalid message
  content type: nil»: i messaggi dell'assistente con sole chiamate agli strumenti ora inviano un testo vuoto, non null.

## [2.3.2] - 2026-11-25
Pull request: [#2](https://github.com/Gabry0x/Control-Center/pull/2).

### Corretto
- Widget Sonar, Spotify, equalizzatore e gli altri, e i pulsanti, a volte «'… is not available»: se all'avvio dell'app il PC non era
  ancora raggiungibile, l'elenco delle azioni del PC restava vuoto anche dopo la riconnessione. Ora viene ricaricato a
  ogni connessione e, se manca un'azione, prima di dare errore (aspettando il caricamento già in corso quando widget e
  riconnessione partono nello stesso istante).

## [2.3.1] - 2026-11-25
Pull request: [#2](https://github.com/Gabry0x/Control-Center/pull/2).

Non pubblicata come release a sé: le correzioni sono arrivate con la 2.3.2.

### Corretto
- Con i modelli gratuiti di FreeLLMAPI esauriti («All models exhausted») JARVIS non riprova più lo stesso modello
  (secondi di attesa inutili), salta i modelli fino al reset indicato e spiega in italiano cosa fare, invece di leggere
  il messaggio tecnico in inglese. I comandi comuni continuano a funzionare senza AI.

## [2.3.0] - 2026-11-25
Pull request: [#2](https://github.com/Gabry0x/Control-Center/pull/2).

Revisione completa di JARVIS: cause e misure in [documentation/JARVIS-REVIEW.md](documentation/JARVIS-REVIEW.md).

### Corretto
- **Widget fermi**: il campionamento hardware di ogni connessione si interrompeva in silenzio alla prima eccezione
  (`nvidia-smi` con `[N/A]`, errori WMI, valori NaN); ora un unico campionatore condiviso, tollerante agli errori.
- **Tool calling in streaming**: le chiamate agli strumenti arrivano a frammenti e venivano eseguite con argomenti vuoti;
  dopo l'esecuzione i risultati non tornavano al modello e la cronologia diventava invalida.
- Il router dei comandi rapidi eseguiva azioni con tipo e parametri inesistenti e reagiva a sottostringhe («ok», «avanti»).
- WhatsApp (app dello Store/MSIX) risultava «non installato»: il rilevamento leggeva solo i collegamenti del menu Start.
- La ricerca web restituiva 0 risultati senza errore quando DuckDuckGo bloccava la richiesta (HTTP 202).
- «Metti in pausa» poteva far ripartire la musica (comando toggle): ora pausa/play espliciti.
- Kokoro restava in memoria dopo l'inattività; Piper ricaricava il modello a ogni frase.
- Il servizio vocale bloccava l'avvio dell'host; rimossi i servizi vocali duplicati.

### Aggiunto
- Comprensione locale delle richieste italiane (app, ricerche, siti, messaggi, volume, media, finestre) senza chiamate AI.
- Rilevamento app da menu Start, desktop, Microsoft Store (`shell:AppsFolder`), App Paths e registro; focus delle app già
  aperte e verifica che la finestra sia comparsa.
- Modulo WhatsApp: apertura, stato, rubrica, bozza e invio con conferma obbligatoria (a voce o sul telefono).
- Strumenti web `search_web`, `search_browser`, `open_url`, `open_search_result`, `get_page_content`, fallback Bing.
- Barge-in: JARVIS smette subito di parlare quando l'utente parla, con soppressione adattiva dell'eco; comandi
  «Jarvis basta/fermati/stop/aspetta/interrompi»; stato INTERRUPTED.
- Wake word italiano + inglese con varianti fonetiche e fallback locale Whisper.
- Risposta vocale progressiva (si parla mentre l'AI scrive), lessico di pronuncia, motore TTS «Migliore disponibile».
- Personalità con frasi variate e contestuali, memoria delle formulazioni recenti.
- Selezione degli strumenti pertinenti (−64 % di schema), `/no_think` per Qwen3, riparazione argomenti, traccia delle
  operazioni, modello veloce opzionale.
- Diagnostica prestazioni (RAM app/agent/processi, CPU, STT/TTS, wake word, VAD, eco, interruzioni, latenze).
- Test comparativo dei modelli: `jarvis-model-eval` e `POST /api/v1/jarvis/eval`.

### Modificato
- `search_web` non apre più il browser di default (usa `openInBrowser` o `search_browser`); lo strumento `open_website`
  si chiama ora `open_url`.
- L'agent usa il Workstation GC.

## [2.2.6] - 2026-11-25
### Corretto
- Corretto lo streaming JARVIS verso endpoint AI HTTP/1.1, incluso FreeLLMAPI locale.
- Le frasi di risveglio sono accettate anche con confidenza bassa; stop e standby mantengono la soglia precedente.

## [2.2.5] - 2026-11-25
### Aggiunto
- Apertura automatica facoltativa della chat JARVIS sul tablet al riconoscimento della wake word sul PC, con notifica permanente e permesso overlay. L'apertura dipende dalle restrizioni Android e dalla connessione al PC.
- La frase «Jarvis sveglia» attiva l'ascolto vocale sul PC.

### Corretto
- Eliminato il doppio avvio del riconoscitore della wake word all'avvio dell'agent.

## [2.2.4] - 2026-11-24
### Aggiunto
- Sintesi vocale locale Kokoro con voce italiana maschile Nicola, selezionabile nelle impostazioni JARVIS; il modello ONNX va installato separatamente.

## [2.2.3] - 2026-11-24
### Aggiunto
- Voce neurale locale Piper con modello italiano Riccardo installabile separatamente, selezionabile nelle impostazioni JARVIS.

### Corretto
- Le librerie native Whisper sono incluse nel pacchetto desktop, anche quando si usa il solo eseguibile.
- Gli errori della sessione vocale rimangono visibili nello stato JARVIS; le risposte usano il provider vocale scelto.

## [2.2.2] - 2026-11-24
### Aggiunto
- Sintesi vocale neurale Azure opzionale con credenziali protette DPAPI, streaming audio, velocità configurabile e fallback locale Windows.
- Impostazioni JARVIS per risorse, personalità e voce; diagnostica live nell'app Android.
- Benchmark basato su stati e metriche realmente osservati; le latenze non misurate sono indicate come non disponibili.

### Modificato
- JARVIS usa il percorso LLM in streaming quando supportato e mantiene Whisper in memoria per un intervallo inattivo configurabile.
- Voce e diagnostica condividono un ciclo di vita coerente; stop, retry e metriche di richiesta/fase sono gestiti separatamente.

### Corretto
- Corretto un errore di compilazione nel file delle ottimizzazioni JARVIS che bloccava i test e la release.

## [2.1.0] - 2026-11-24
### Aggiunto
- JARVIS voce (agent desktop): wake word locale "Jarvis, wake up" (motore italiano offline di Windows), ascolto con rilevamento del silenzio, trascrizione con Whisper locale (modello scaricato al primo uso), risposta parlata con le voci italiane di Windows frase per frase, "Jarvis, stop" e "torna in standby", interruzione immediata. Funziona con l'agent in background.
- Schermata JARVIS nell'app: sfera animata nei 6 stati (standby, ascolto, elaborazione, esecuzione, parla, errore), conversazione, azione in corso, microfono (ascolta sul PC), stop, richieste scritte.
- Impostazioni JARVIS dall'app (FreeLLMAPI: indirizzo, modello, riserve, chiave cifrata sul PC, prova connessione; voce: wake word, voce, volume, modello Whisper, tempi) e conferme delle azioni rischiose ovunque nell'app.
- Card JARVIS nella Home con lo stato in tempo reale.

### Requisiti
- Microsoft Visual C++ Redistributable x64 (per Whisper) e accesso al microfono consentito alle app desktop.

## [2.0.0] - 2026-11-24
### Aggiunto
- JARVIS (fase 1, agent): assistente che ragiona con un modello AI compatibile OpenAI (FreeLLMAPI su `http://localhost:3001/v1` di default, modelli `auto` → `auto:fast`) ed esegue davvero le operazioni sul PC tramite il motore azioni (fonte AI: permessi, audit, conferme).
- Tool calling con catene di più passaggi, contesto della conversazione in memoria, preferenze ricordate su richiesta (cancellabili), protezione da prompt injection (contenuti web/PC trattati come dati).
- Conferme delle azioni rischiose solo dal telefono (scadono dopo 2 minuti).
- Nuovi strumenti: `web.search` (Google, YouTube, Bing, DuckDuckGo, GitHub, anche in Chrome/Edge/Firefox, con risultati numerati), `web.open` con scelta del browser, `window.list` e `window.manage`.
- API `/api/v1/jarvis` (domanda, stato, cronologia, stop, conferme, impostazioni con chiave cifrata DPAPI, test della connessione) ed eventi `jarvis` in tempo reale.

## [1.3.1] - 2026-11-24
### Corretto
- Spotify: pausa, shuffle, repeat, posizione e volume non tornano più indietro dopo un comando. Il valore impostato resta finché il PC o Spotify lo confermano (massimo 4 s).
- Spotify collegato: la posizione nel brano arriva dalla Web API (Windows riportava quella vecchia dopo uno spostamento); volume aggiornato ogni 2 s.

### Modificato
- Schermo intero: la barra di navigazione di Android è nascosta (riappare con uno swipe dal bordo).

## [1.3.0] - 2026-11-24
### Aggiunto
- Collegamento a Spotify (Web API, login PKCE): il cursore del volume è quello dell'app Spotify e lo spostamento nel brano funziona sempre. Senza collegamento resta il volume del mixer di Windows, indicato come tale.
- Icone reali delle applicazioni estratte dal PC (azione `application.icon`): Applicazioni attive, intestazione Spotify, pulsanti delle Sezioni che aprono un'app.
- Effetti neon: alone su anelli, grafici e cursori; bagliore e bordo viola→ciano sulle card Spotify e AI.

### Modificato
- Cursori in stile neon: barra sottile viola→ciano per Spotify, fader verticali per il mixer Sonar.
- Layout orizzontale e tablet: card piccole su righe di uguale altezza (CPU, RAM, GPU e Disco su una riga), griglia a incastro su 2 colonne, barra di navigazione laterale, più colonne nelle Sezioni.

## [1.2.0] - 2026-11-24
### Aggiunto
- Widget SteelSeries Sonar: volume e mute di Master, Gioco, Chat, Media, Aux e Microfono, preset EQ di Gioco e Mic (API locale di SteelSeries GG; senza GG si usano i dispositivi Windows di Sonar).
- Spotify: cursore del volume e barra di avanzamento trascinabile (quando Spotify accetta lo spostamento).
- Impostazioni AI: "Load available models" elenca i modelli disponibili per la chiave del provider.
- Home in italiano allineata al design: header "Connesso · PC", scorciatoie Applicazioni/Audio/Sistema/Macro, card AI compatta.
- Card CPU e GPU con temperatura e modello.

### Modificato
- Palette nero × viola × ciano centralizzata nel tema, con test automatici sul contrasto.
- Barra di navigazione: Home, Sezioni, Plugin, Impostazioni.
- Modello Gemini predefinito `gemini-3.8-flash` (il vecchio `gemini-2.5-flash` viene aggiornato).

### Corretto
- Testi neri e illeggibili in dark mode.
- I pulsanti delle Sezioni mostravano il JSON dell'azione: ora un popup di successo o errore.

## [1.1.0] - 2026-11-24
### Aggiunto
- Nuova Home: tema scuro con accenti viola/blu/ciano, card con anello e grafico in tempo reale per CPU, GPU, RAM e disco.
- Widget Spotify (espanso e compatto): copertina, titolo, artista, avanzamento, play/pausa, precedente/successivo, shuffle, repeat.
- Widget rete, app attive, controlli rapidi (blocca, sospendi, riavvia, spegni), equalizzatore, assistente AI.
- Personalizzazione della Home: mostra/nascondi, riordina, dimensione per widget, nascondi grafici e temperature; salvata automaticamente.
- Agent: evento `media` sul WebSocket con lo stato di Spotify, inviato solo quando cambia (copertina una volta per brano).

### Corretto
- Avanzamento di Spotify fermo: la posizione riportata da Windows ora viene aggiornata col tempo trascorso.
- Salvataggi delle impostazioni in rapida successione non possono più sovrapporsi sul file.
- Release: gli argomenti con la versione non vengono più spezzati da PowerShell.

## [1.0.0] - 2026-11-24
Pull request: [#1](https://github.com/Gabry0x/Control-Center/pull/1).

Prima versione pubblicata (nel codice si chiamava ancora 0.1.0).

### Aggiunto
- Action Engine condiviso (agent .NET e app Kotlin): descriptor, validazione, policy AI, permessi per plugin, conferme monouso, audit.
- Plugin system: manifest SemVer, dipendenze, compatibilità, permessi, pacchetti dichiarativi importabili, aggiornamento, rimozione.
- Moduli agent: applicazioni, web, file, audio (endpoint, app, microfono, profili), SteelSeries Sonar (endpoint Windows), equalizzatore 10 bande (Equalizer APO), Spotify (SMTC), sistema, hardware, Git.
- Agent: HTTPS con certificato pinnato, pairing con codice/QR, discovery LAN, WebSocket eventi, rate limiting, solo LAN, tray icon, avvio al logon.
- App Android: Home con widget hardware, workspace con sezioni/categorie, Button Builder dinamico, drag & drop, macro, plugin, assistente AI (OpenAI, Anthropic, Gemini, Ollama) con Dashboard Builder, diagnostica, Git, export/import del workspace.
- CI GitHub Actions, workflow di release (APK + installer), script di setup GitHub.

[Unreleased]: https://github.com/Gabry0x/Control-Center/compare/v4.0.1...HEAD
[4.9.13]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.13
[4.9.12]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.12
[4.9.11]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.11
[4.9.10]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.10
[4.9.9]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.9
[4.9.8]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.8
[4.9.7]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.7
[4.9.6]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.6
[4.9.5]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.5
[4.9.4]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.4
[4.9.3]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.3
[4.9.2]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.2
[4.9.1]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.1
[4.9.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.9.0
[4.8.10]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.8.10
[4.8.9]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.8.9
[4.8.8]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.8.8
[4.8.7]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.8.7
[4.8.6]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.8.6
[4.8.5]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.8.5
[4.8.4]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.8.4
[4.8.2]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.8.2
[4.8.1]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.8.1
[4.8.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.8.0
[4.7.3]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.7.3
[4.7.2]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.7.2
[4.7.1]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.7.1
[4.7.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.7.0
[4.6.4]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.6.4
[4.6.3]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.6.3
[4.6.2]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.6.2
[4.6.1]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.6.1
[4.6.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.6.0
[4.0.1]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.0.1
[4.0.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v4.0.0
[3.0.3]: https://github.com/Gabry0x/Control-Center/releases/tag/v3.0.3
[3.0.2]: https://github.com/Gabry0x/Control-Center/releases/tag/v3.0.2
[3.0.1]: https://github.com/Gabry0x/Control-Center/releases/tag/v3.0.1
[3.0.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v3.0.0
[2.11.2]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.11.2
[2.11.1]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.11.1
[2.11.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.11.0
[2.10.4]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.10.4
[2.10.3]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.10.3
[2.10.2]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.10.2
[2.10.1]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.10.1
[2.10.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.10.0
[2.9.6]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.9.6
[2.9.5]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.9.5
[2.9.4]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.9.4
[2.9.3]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.9.3
[2.9.2]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.9.2
[2.9.1]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.9.1
[2.9.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.9.0
[2.8.8]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.8.8
[2.8.7]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.8.7
[2.8.6]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.8.6
[2.8.5]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.8.5
[2.8.4]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.8.4
[2.8.3]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.8.3
[2.8.2]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.8.2
[2.8.1]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.8.1
[2.8.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.8.0
[2.7.1]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.7.1
[2.7.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.7.0
[2.6.1]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.6.1
[2.6.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.6.0
[2.5.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.5.0
[2.4.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.4.0
[2.3.3]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.3.3
[2.3.2]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.3.2
[2.3.1]: https://github.com/Gabry0x/Control-Center/commit/dd4ea00
[2.3.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.3.0
[2.2.6]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.2.6
[2.2.5]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.2.5
[2.2.4]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.2.4
[2.2.3]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.2.3
[2.2.2]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.2.2
[2.1.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.1.0
[2.0.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v2.0.0
[1.3.1]: https://github.com/Gabry0x/Control-Center/releases/tag/v1.3.1
[1.3.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v1.3.0
[1.2.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v1.2.0
[1.1.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v1.1.0
[1.0.0]: https://github.com/Gabry0x/Control-Center/releases/tag/v1.0.0
