# JARVIS — revisione 2.3.0: cause trovate, interventi, misure

Questo documento descrive le cause effettive dei problemi segnalati, cosa è stato cambiato e cosa è stato misurato.
Le misure riportate sono reali; quello che non è stato possibile misurare in questo ambiente (Linux, senza
microfono, altoparlanti, GPU o FreeLLMAPI) è indicato esplicitamente come **da verificare sul PC**.

## 1. Cause principali individuate nel codice

| # | Sintomo | Causa reale | Intervento |
|---|---|---|---|
| 1 | Qwen «non capisce», i comandi falliscono | **Tool calling in streaming rotto**: i server OpenAI-compatibili inviano nome e argomenti di un tool call in molti frammenti (`index`); il parser trattava ogni frammento come una chiamata completa, scartava i frammenti senza nome ed eseguiva lo strumento con argomenti vuoti `{}` → `launch_application` senza applicazione. | `StreamAccumulator` ricompone le chiamate per `index` (`LlmClient.cs`). Test con stream frammentato reale. |
| 2 | Dopo un'azione JARVIS non rispondeva / risposte troncate | Nel loop di streaming, dopo l'esecuzione degli strumenti, un `continue` riprendeva **lo stesso stream** invece di inviare i risultati al modello; il messaggio dell'assistente con `tool_calls` non veniva salvato nella cronologia mentre i messaggi `tool` sì → cronologia invalida (molti server rispondono 400 al turno successivo). | Loop riscritto (`JarvisAssistant.RunAiAsync`): ogni giro invia i risultati e salva in cronologia coppie coerenti. Test dedicato. |
| 3 | Comandi semplici sempre falliti | Il router "deterministico" eseguiva le azioni con `Type = "jarvis"` (tipo inesistente) e parametri sbagliati (`name` invece di `application`, `title_contains`, `relative`), recuperando il motore via reflection; inoltre usava `Contains` su sottostringhe («avanti», «ok», «bene», «alza») scatenando azioni casuali; «Aprimi WhatsApp» diventava l'app «mi whatsapp». | Sostituito da `IntentRouter` (italiano naturale, nessuna sottostringa ambigua) che esegue gli strumenti tramite l'Action Engine con gli stessi controlli di sicurezza. |
| 4 | Ragionamento lento | Qwen3 «pensa» prima di rispondere (`<think>`): latenza doppia/tripla e testo di ragionamento potenzialmente letto ad alta voce. | `/no_think` per i modelli Qwen3 (disattivabile), filtro `<think>` anche se spezzato tra i frammenti. |
| 5 | Modello confuso | Al modello venivano inviati **79 strumenti, 26,2 kB di schema** a ogni richiesta. | Selezione degli strumenti pertinenti: in media **25 strumenti, 9,5 kB** (−64 %), misurato. |
| 6 | «WhatsApp non è installato» | La scansione leggeva solo i collegamenti `.lnk` del menu Start; WhatsApp Desktop è un'app MSIX dello Store e **non ha alcun file di collegamento**. | `AppDiscovery`: menu Start (`.lnk/.url/.appref-ms`), desktop utente e pubblico, app Store/MSIX tramite `shell:AppsFolder` (AUMID), chiavi `App Paths`, chiavi di disinstallazione; finestre aperte. Prima di dichiarare un'app assente l'elenco viene riscansionato. |
| 7 | Ricerca web «non funziona» | DuckDuckGo risponde alle richieste automatiche con **HTTP 202 + pagina di verifica**: considerato successo, venivano restituiti 0 risultati senza errore. | Rilevamento del blocco, fallback su Bing (decodifica dei link `ck/a?u=a1…`), strumenti separati `search_web` / `search_browser` / `open_url` / `open_search_result` / `get_page_content`. |
| 8 | **Nessun widget funziona** | Ogni connessione WebSocket dell'app aveva un proprio loop hardware senza gestione errori: alla prima eccezione (es. `nvidia-smi` che stampa `[N/A]` → `FormatException`, errori WMI, valori `NaN` che fanno fallire la serializzazione JSON) il task moriva in silenzio. La connessione restava aperta ma non arrivavano più dati: tutti i widget hardware fermi. | `HardwareHub`: un solo campionatore condiviso, errori isolati e registrati, nuovo tentativo al giro successivo; `nvidia-smi`, WMI e ACPI con cache/limitazione; valori non finiti convertiti in «non disponibile». Test con monitor che fallisce. |
| 9 | Voce artificiale, pronuncia | Voce Windows di default; nessuna normalizzazione del testo (markdown, URL, emoji, termini inglesi). Piper avviava **un processo per frase** (ricaricando il modello ogni volta). | Normalizzazione + lessico fonetico; Piper persistente; Azure con SSML e pause; scelta «Migliore disponibile». |
| 10 | Nessuna interruzione | Nessun ascolto del microfono durante il parlato. | Barge-in con rilevamento dell'eco adattivo (sezione 5). |
| 11 | Frasi ripetitive | Liste fisse con `Random` puro e, con l'ironia attiva, la stessa frase («anche i circuiti ogni tanto fanno una bella figura») aggiunta a caso. | `ResponseComposer` (sezione 6). |
| 12 | «Jarvis, svegliati» non riconosciuto | Un solo riconoscitore in italiano: la grammatica non conteneva il modo in cui un riconoscitore italiano «sente» il nome (Giarvis/Iarvis) e l'inglese «wake up» era riconosciuto male; se il pacchetto vocale italiano non era installato il riconoscimento ripiegava sulla lingua di sistema senza le frasi corrette. | Due riconoscitori (it + en) con varianti fonetiche, matcher tollerante, fallback locale Whisper (sezione 4). |

Altri difetti corretti: servizi vocali duplicati (tre implementazioni, una morta), `ResourceManager` che scaricava solo Whisper
(Kokoro restava in memoria), avvio del servizio vocale che bloccava l'avvio dell'host, `BenchmarkRunner` che non compilava.

## 2. Modello AI (Qwen 3.5:4B su FreeLLMAPI)

**Il modello non è stato cambiato**: non è stato possibile eseguire test comparativi reali in questo ambiente (nessun
endpoint FreeLLMAPI; l'esecuzione locale di modelli è stata bloccata dalla policy della sessione). Per decidere su dati
misurati è stato aggiunto un **test comparativo reale**, eseguibile sul PC:

```powershell
# dall'app: Impostazioni JARVIS → «Confronta i modelli configurati»
# oppure dalla riga di comando:
dotnet run --project windows-agent/src/PcControlCenter.BenchmarkRunner -- --models "qwen3.5:4b,qwen3:8b,auto" --url http://localhost:3001/v1
# oppure via API: POST /api/v1/jarvis/eval {"models":["qwen3.5:4b","auto:fast"]}
```

Il test invia 14 richieste italiane rappresentative (aprire app, ricerche, messaggi, volume, finestre, hardware) con lo
schema reale degli strumenti e misura: scelta dello strumento, correttezza dei parametri, validità JSON, latenza media e
p90. Indicazioni su cui basare il confronto (da confermare con il test, non misurate qui):

- un 4B gestisce bene richieste a un solo strumento **se** riceve pochi strumenti e niente ragionamento nascosto
  (entrambe le cose ora sono attive); fatica a concatenare più strumenti;
- per questo i comandi comuni non passano più dal modello (sezione 3): il modello serve per conversazione, richieste
  composte e domande; per quelle un 7–8B (es. Qwen3 8B) o il routing `auto:smart` di FreeLLMAPI è di norma più affidabile,
  `auto:fast` più veloce. Il campo «Modello veloce» permette di usare un modello rapido per le richieste brevi.

Misure locali (reali, `jarvis-model-eval` in Release su questo container):

| Misura | Valore |
|---|---|
| Schema strumenti inviato al modello | 79 strumenti / 26,2 kB → media 25 strumenti / 9,5 kB |
| Richieste della suite risolte senza AI | 10 su 14 |
| Tempo di comprensione locale | 0,06 ms per richiesta (1,05 ms prima di aumentare la cache delle regex) |
| Frase di risposta locale variata | 0,02 ms |

## 3. Comprensione e tool calling

- **IntentRouter** (`Core/Jarvis/IntentRouter.cs`): ripulisce nome, cortesie e riempitivi («Jarvis, mi potresti aprire
  Chrome per favore?» → «apri Chrome»), riconosce apertura/focus/chiusura app, ricerca (motore esplicito o no), apertura
  nel browser con ricerca, sito ufficiale, URL, messaggi WhatsApp (con o senza destinatario/testo, completando i dati
  mancanti nel turno successivo), volume, media, finestre, ora, data, cortesie. Se non è sicuro restituisce `null` e la
  richiesta va al modello: un errore di interpretazione non viene eseguito. Le richieste composte eseguono la parte
  riconosciuta e passano il resto al modello («Apri Discord e controlla se ho messaggi»).
- **Esecuzione strumenti** (`JarvisAssistant`): riparazione degli argomenti (numeri come stringhe, `name`→`application`,
  URL senza `https://`), suggerimenti per strumenti inesistenti, stop dopo due errori identici, timeout per strumento
  (25 s), traccia delle operazioni (`GET /api/v1/jarvis/trace`), riconoscimento di tool call scritti come testo
  (`<tool_call>…`) dai modelli piccoli, connessione HTTP persistente, modello veloce opzionale.
- **Mai dichiarare riuscita un'operazione non verificata**: le risposte locali sono costruite dallo stato reale
  restituito dallo strumento (es. `launched` solo se la finestra è comparsa, altrimenti «non vedo ancora la finestra»).

## 4. Applicazioni, WhatsApp, web

- **Apertura app** (`AppLauncher`): se l'app è già aperta la porta in primo piano; altrimenti la avvia e **attende la
  finestra** (fino a 10 s). Le schede del browser (es. «WhatsApp Web – Chrome») non vengono scambiate per l'app.
  Alias italiani (blocco note, calcolatrice, esplora file, impostazioni…) e tolleranza agli errori di trascrizione.
- **WhatsApp** (`Plugins/Messaging/WhatsAppPlugin.cs`): apertura/focus, stato, rubrica (Impostazioni modulo WhatsApp →
  `contacts`, es. `{"Marco": "+39 333 1234567"}`), bozza (`whatsapp://send` apre la chat col testo **non inviato**), invio.
  L'invio è un'azione **critica**: l'Action Engine chiede sempre conferma, con il testo esatto; durante una sessione vocale
  JARVIS la chiede a voce («Invio a Marco su WhatsApp: «Arrivo tra dieci minuti». Confermi?» → «Confermo»), il telefono
  può comunque rispondere. Senza un «sì» chiaro il messaggio non parte. L'Invio viene premuto solo se la finestra in primo
  piano è WhatsApp. WhatsApp non offre API per la rubrica o per confermare la consegna: il risultato lo dichiara.
- **Web**: `search_web` (ricerca reale, risultati con titolo/URL/estratto), `search_browser` (mostra la pagina dei
  risultati), `open_url`, `open_search_result` (per numero o dominio preferito), `get_page_content` (testo leggibile di
  una pagina pubblica; rifiutati indirizzi privati/locali e redirect verso di essi).

## 5. Voce

**Wake word** — `WakeWordListener`: riconoscitore italiano + inglese (se installati in Windows), grammatica con le
varianti «Jarvis/Giarvis/Iarvis…», «wake up/svegliati/sveglia/ci sei», «ehi/hey Jarvis». Se nessun riconoscitore Windows
è disponibile (modalità «Automatico») o se si sceglie «Whisper locale», `WhisperWakeListener` trascrive **solo le frasi
brevi** (0,4–2,5 s) rilevate dal VAD con il modello Whisper *tiny* in locale: nessun audio va nel cloud. Il matcher accetta
un errore di lettera per parola e rifiuta frasi che citano solamente il nome.

**Pipeline**: wake → saluto (mentre si carica Whisper) → registrazione con VAD sul microfono condiviso → Whisper con prompt
di vocabolario (KiCad, ESP32, WhatsApp…) → risposta locale o AI in streaming → **sintesi frase per frase mentre l'AI sta
ancora scrivendo**, su un'unica uscita audio (la frase successiva si sintetizza mentre suona la precedente) → ascolto
del seguito. Se l'AI tarda più di 1,8 s JARVIS dice una sola frase di attesa.

**Barge-in** — macchina a stati `STANDBY, LISTENING, THINKING, EXECUTING, SPEAKING, INTERRUPTED, ERROR`. Durante il
parlato il microfono è monitorato da `BargeInDetector`: conosce il livello di ciò che viene riprodotto (segnale di
riferimento) e stima l'accoppiamento acustico altoparlanti→microfono; segnala l'utente solo quando il microfono supera
l'eco previsto **e** il rumore di fondo per ~220 ms. Con le cuffie l'accoppiamento è ~0 e l'interruzione è rapida (test:
200–400 ms); con gli altoparlanti la soglia sale con il volume di JARVIS (test: nessuna autointerruzione su 3 s di eco
simulato al 40 %). All'interruzione: stop immediato dell'audio, svuotamento della coda, annullamento della sintesi e della
richiesta AI, stato `INTERRUPTED`, registrazione della nuova richiesta **incluse le parole già pronunciate** (pre-roll di
0,7 s). «Jarvis basta / fermati / stop / aspetta / interrompi» fanno lo stesso tramite il riconoscitore locale.
Sensibilità regolabile (1–10). Nota: non è una cancellazione d'eco lineare completa (AEC); se il dispositivo applica
già un AEC di sistema l'accoppiamento stimato resta basso. **Da verificare sul PC** con le proprie casse e cuffie.

**TTS** — valutazione:

| Motore | Qualità italiana | Latenza prima frase | Rete | Note |
|---|---|---|---|---|
| Azure Neural `it-IT-DiegoNeural` | La migliore (maschile adulta, prosodia naturale, prestiti inglesi corretti) | bassa (streaming HTTP) | sì (testo al cloud) | piano gratuito F0 0,5 M caratteri/mese; chiave cifrata con DPAPI |
| Kokoro `im_nicola` | Buona, maschile | media (CPU) | no | modello ~300 MB in RAM: ora rilasciato in inattività |
| Piper `riccardo x_low` | Discreta, timbro artificiale | bassa (processo persistente) | no | qualsiasi voce `it_IT-*.onnx` nella cartella viene usata, preferendo `medium/high` |
| Windows (Cosimo) | Bassa | bassa | no | fallback |
| Edge TTS (Read Aloud) | Come Azure | — | sì | **non integrato**: usa un endpoint non documentato destinato a Edge, i termini d'uso non ne coprono l'uso da altre applicazioni |

Raccomandazione: Azure Diego se si accetta l'invio del testo al cloud, altrimenti Kokoro. Il lessico fonetico
(`SpeechText`) corregge per tutti i motori la lettura di WhatsApp, YouTube, Google, Chrome, ESP32, KiCad, GitHub, USB,
Wi-Fi…; markdown, emoji e URL non vengono letti; `%`, `°C`, `GB` sono espansi; le frasi non vengono spezzate su decimali
(3.5), abbreviazioni (es., Dott.) o indirizzi (www.kicad.org).

## 6. Personalità e variazione delle risposte

`ResponseComposer` genera le frasi per gli eventi semplici **senza chiamate AI**: ogni situazione ha modelli completi e
combinazioni apertura+nucleo (decine di frasi diverse per situazione). La scelta è pesata:

- penalità per le frasi e le parti usate di recente (le ultime 4 della stessa situazione sono escluse) e per frequenza;
- contesto: fascia oraria («Buonasera» mai alle 10), primo risveglio della giornata, risveglio ravvicinato, tono
  formale/informale rilevato dalla richiesta (niente ironia né frasi colloquiali con richieste formali), durata della sessione;
- coerenza: un modello è utilizzabile solo se tutti i dati richiesti sono noti; **cosa** dire (successo, errore, dato
  mancante) lo decide il risultato reale, il caso sceglie solo **come**;
- ironia leggera, al massimo una volta ogni 6 frasi, solo in situazioni adatte.

Le frasi recenti vengono passate anche al modello AI («non ripeterle»), con una descrizione stabile della personalità
(intelligente, sicuro ma non arrogante, professionale, collaborativo, ironia leggera, sintetico).

Test (reali, deterministici con seme): 30 risvegli → nessuna ripetizione a distanza 1–2, almeno 18 frasi diverse;
sessione mista di 30 interazioni → nessuna frase ripetuta entro 6 interazioni, gli errori contengono sempre il motivo;
40 iterazioni di «app non trovata» → mai una frase di successo; latenza: 30 frasi in meno di 200 ms in totale
(0,02 ms per frase in Release).

## 7. RAM e prestazioni

Misure **reali** sul build Linux dell'agent (stesso codice server, senza voce; 4 vCPU), prima → dopo:

| Stato | Prima | Dopo |
|---|---|---|
| Agent inattivo | 72,8 MB | 72,5 MB |
| Agent con 3 dashboard collegate (1 campione/s) | 113,8 MB, 23 thread | 108,6 MB, 18 thread |
| Campionamenti hardware con 3 dashboard | 3 loop indipendenti | 1 loop condiviso |

Il passaggio da Server GC a Workstation GC **non ha prodotto differenze misurabili** qui, nemmeno emulando 16 CPU.
La causa reale della crescita della RAM è stata trovata con `dotnet-counters`: il GC dimensiona il budget della
generazione 0 sulla cache della CPU (**136 MB** misurati), quindi il processo accumula fino a 136 MB di oggetti non più
usati prima di raccoglierli, mentre l'heap vivo è di 10–35 MB. Un limite sull'heap **gestito** di 512 MB
(`System.GC.HeapHardLimit`; i modelli Whisper/Kokoro sono memoria nativa e non contano) porta il budget a **41 MB**
(misurato; con 256 MB sarebbe 20 MB). Sovrascrivibile con la variabile `DOTNET_GCHeapHardLimit`.

**Test di stabilità di 30 minuti** (build Linux Release, 3 dashboard a 1 campione/s per tutto il test, una richiesta a
JARVIS ogni 10 s, RSS campionato ogni 30 s):

| Minuto | Originale (Server GC, 15 min) | Intermedia (Workstation GC) | Finale (+ limite heap) |
|---|---|---|---|
| 0 | 96,6 MB | 101,2 MB | 101,2 MB |
| 4 | 133,5 MB | 122,9 MB | 121,9 MB |
| 9 | 160,4 MB* | 149,8 MB | 142,6 MB |
| 14 | 192,6 MB* | 167,3 MB | 155,7 MB |
| 19 | — | 180,9 MB | 157,8 MB |
| 24 | — | 193,6 MB | 158,0 MB |
| 30 | — | 211,2 MB (heap gestito 92,6 MB) | **161,6 MB (heap gestito 8 MB)** |

\* tempi dell'originale ricavati dal suo CSV con passo di richiesta diverso (in quella build le richieste andavano al
modello irraggiungibile).

Build finale: RSS stabile tra 155 e 162 MB dal minuto 14 al 30, 18–21 thread, 180/180 richieste HTTP servite (le 51
segnate come "fallite" sono «apri Chrome» e «volume al 30», non eseguibili su Linux e correttamente riportate come errori),
latenza media delle richieste locali 1,8 ms, 5.399 eventi hardware ricevuti su 5.400 attesi: lo stream dei widget non si è
mai interrotto. Gli stessi valori **non** includono voce, Whisper e TTS (solo Windows): da verificare sul PC.

Dove va la memoria su Windows (da verificare con il nuovo pannello «Prestazioni»): Whisper base ≈ 150–200 MB nativi
mentre è caricato, Kokoro ≈ 300 MB+ con ONNX Runtime, riconoscitori WinRT, WinForms per la tray. Interventi: Whisper e
il modello TTS vengono **rilasciati dopo l'inattività** (prima solo Whisper), Piper non ricarica il modello a ogni
frase, un solo campionatore hardware, un solo stream microfono condiviso, nessun servizio vocale duplicato.
Il pannello segnala anche **istanze duplicate dell'agent** (es. attività pianificata + avvio manuale), che raddoppiano RAM,
microfono e wake word. L'«applicazione desktop oltre 1 GB» non corrisponde a un processo separato di questo repository:
se si tratta dell'app Android eseguita su PC (emulatore/WSA) la memoria include l'intero ambiente Android; il pannello
mostra la RAM dell'app (PSS) sul dispositivo su cui gira.

## 8. Diagnostica

`GET /api/v1/jarvis/diagnostics` e la schermata **Diagnostica** dell'app mostrano: RAM dell'app (dispositivo), RAM del
Windows Agent (working set, privata, heap gestito), RAM complessiva dei processi collegati, CPU, thread, motore STT, motore
TTS, modello AI (configurato e ultimo servito), stato della connessione e delle dashboard, latenza media e ultima,
richieste locali/AI, chiamate a strumenti non valide, numero di processi, stato wake word e rilevamenti, VAD, gestione
dell'eco e accoppiamento stimato, numero di interruzioni vocali.

## 9. Da verificare sul PC (non eseguibile in questo ambiente)

- confronto dei modelli con `jarvis-model-eval` sul proprio FreeLLMAPI;
- wake word con voce normale/bassa, distanza, rumore; barge-in con casse e cuffie (regolare la sensibilità);
- qualità vocale dei motori disponibili sul PC;
- RAM su Windows con voce attiva (pannello Prestazioni) e stabilità di 30–60 minuti con JARVIS attivo;
- apertura WhatsApp Store e invio con conferma (configurare la rubrica).
