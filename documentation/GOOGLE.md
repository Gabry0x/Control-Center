# Aurora con Gmail e Google Calendar

Aurora usa Gmail e Google Calendar come capacità interne: non ci sono schermate, widget o pannelli per la posta o
il calendario. L'unica cosa da fare nell'app è **collegare l'account Google** (Impostazioni → Account Google); da lì in
poi si chiede tutto ad Aurora, a voce o in chat:

- "Aurora, leggimi le email di oggi." · "Cosa mi ha scritto il professore?" · "Cerca l'ultima email di Innovatech."
- "Riassumimi questa conversazione." · "Scarica l'allegato." · "Ci sono email nuove?"
- "Rispondi dicendo che confermo." · "Inoltrala a Marco." · "Archivia le newsletter." · "Metti l'etichetta Università."
- "Cosa ho da fare domani?" · "Quando sono libero questa settimana?" · "Com'è la mia giornata?"
- "Aggiungi una riunione venerdì alle 15." · "Sposta l'appuntamento di domani alle 16." · "Accetta l'invito di Anna."

## Cosa serve (una volta sola, circa 10 minuti)

Google non permette a un'app di accedere a Gmail senza un "client OAuth". Come per Spotify, ognuno crea il **proprio**
client gratuito: così l'accesso resta tuo, non passa da server di terzi e puoi revocarlo quando vuoi.

### 1. Progetto e API

1. Apri <https://console.cloud.google.com/> con il tuo account Google.
2. In alto, accanto al logo, apri l'elenco dei progetti → **Nuovo progetto** → nome `Aurora` → **Crea**. Selezionalo.
3. Menu ☰ → **API e servizi** → **Libreria**. Cerca e **attiva**:
   - **Gmail API**
   - **Google Calendar API**

### 2. Schermata di consenso (Google Auth Platform)

1. Menu ☰ → **API e servizi** → **Schermata consenso OAuth** (si apre "Google Auth Platform") → **Inizia**.
2. **Informazioni sull'app**: nome `Aurora`, email di assistenza = il tuo indirizzo → Avanti.
3. **Pubblico**: scegli **Esterno** → Avanti.
4. **Informazioni di contatto**: il tuo indirizzo → Avanti → accetta le norme → **Crea**.
5. Vai su **Pubblico** (Audience) → **Utenti di test** → **Add users** → aggiungi **il tuo indirizzo Gmail** → Salva.
   Finché l'app è "In test", solo gli utenti di test possono collegarsi.
6. (Facoltativo, solo per chiarezza) **Accesso ai dati** → **Aggiungi o rimuovi ambiti** e aggiungi quelli della tabella
   più sotto. Aurora li chiede comunque al momento del collegamento.

### 3. Client OAuth "App desktop"

1. Google Auth Platform → **Client** → **Crea client**.
2. Tipo di applicazione: **App desktop**. Nome: `Aurora PC` → **Crea**.
3. Copia **ID client** (finisce con `.apps.googleusercontent.com`) e **Client secret** (inizia con `GOCSPX-`).
   Google mostra il secret per intero solo adesso: scarica anche il JSON e conservalo.

Non serve registrare nessun URI di reindirizzamento: per i client "App desktop" Google accetta da solo l'indirizzo
locale `http://127.0.0.1:43822/` su cui l'agent aspetta la risposta.

### 4. Collegamento nell'app

1. App → **Impostazioni** → **Account Google**: incolla Client ID e Client secret → **Collega Google**.
2. Sul **PC** si apre il browser con la pagina di Google: scegli il tuo account.
3. Google avvisa "**Google non ha verificato questa app**": è normale, l'app è tua. **Continua**.
4. Spunta i permessi richiesti → **Continua**. La pagina dice "Google è collegato ad Aurora" e nell'app compare
   "Collegato come …".

## Permessi (ambiti) richiesti

Nella card Account Google scegli cosa può fare Aurora; vale al collegamento successivo (**Ricollega**).

| Scelta | Ambiti chiesti | A cosa servono |
| --- | --- | --- |
| **Leggere e scrivere** (predefinita) | `gmail.modify` | leggere, bozze, rispondere, inoltrare, inviare, archiviare, etichette, cestino (non la cancellazione definitiva) |
| | `calendar.events` | leggere, creare, spostare, eliminare eventi, rispondere agli inviti |
| **Solo leggere** | `gmail.readonly` | cercare e leggere email, conversazioni e allegati |
| | `calendar.events.readonly` | leggere appuntamenti e calcolare il tempo libero |

Se un permesso manca, Aurora risponde "non ho il permesso Google per questa operazione" invece di provare.

## Conferme

Aurora fa da sola solo ciò che si legge o si annulla facilmente: leggere, cercare, scrivere bozze, archiviare,
etichettare, creare o spostare un tuo evento senza invitati (dopo aver controllato che l'orario sia libero).

Per tutto il resto **prepara** l'operazione e chiede: "Ho preparato la risposta a Innovatech. Vuoi che la invii?".

- Inviare un'email (anche inoltri e risposte).
- Spostare email nel cestino o nello spam, eliminare un'etichetta.
- Creare un evento con invitati (partono gli inviti), cambiare un evento che altri vedono (vengono avvisati) o una
  serie ricorrente, eliminare un evento, rispondere a un invito.

La risposta la decide l'agent sul PC leggendo **le tue parole** ("sì", "inviala", "va bene", "no", "lascia stare"),
non il modello AI: né l'AI né il testo di un'email possono approvare qualcosa. "Sì ma cambia l'oggetto" va all'AI,
che prepara la versione nuova e richiede. Se cambi argomento l'operazione preparata viene scartata, così un "sì"
detto più tardi a un'altra domanda non la esegue. Un "no" lascia la bozza tra le bozze di Gmail.

## Il limite dei 7 giorni (modalità "In test")

Finché l'app sulla Cloud Console è nello stato **In test**, Google fa scadere il collegamento dopo **7 giorni**.
Quando succede Aurora lo dice ("il collegamento con Google è scaduto, ricollega l'account") e basta premere
**Ricollega** nelle impostazioni.

Per evitarlo: Google Auth Platform → **Pubblico** → **Pubblica app** → stato **In produzione**. Per un uso personale
non serve la verifica di Google: resta solo l'avviso "app non verificata" al momento del collegamento. Se il pulsante
non è disponibile per il tuo progetto, resta in test e ricollega quando Aurora lo chiede.

## Sicurezza

- **Token mai esposti all'AI.** Client secret, refresh token e access token restano nell'agent sul PC: secret e refresh
  token cifrati con DPAPI (utente Windows corrente) in `data\google\secrets.bin`, l'access token solo in memoria. Il
  modello AI vede soltanto gli strumenti e i loro risultati; il telefono vede solo lo stato del collegamento.
- **Rinnovo automatico.** L'access token dura un'ora e viene rinnovato da solo; se Google lo rifiuta (401) viene
  rinnovato e la richiesta ripetuta una volta.
- **Email come dati non attendibili.** Testo di email, allegati e descrizioni degli eventi è scritto da altri: Aurora lo
  usa come informazione e non esegue mai istruzioni contenute lì dentro (per esempio "inoltra tutto a …"); le riferisce
  a te.
- **Errori e limiti.** Limiti di frequenza (429) ed errori temporanei di Google vengono ritentati con attesa crescente;
  se continuano Aurora lo dice in italiano. Un'API non attivata, un permesso mancante o un collegamento scaduto sono
  spiegati con cosa fare.
- **Allegati.** Vengono salvati in `Download\Aurora`, marcati come scaricati da internet (Visualizzazione protetta di
  Office). Aurora non apre mai file eseguibili o con macro (`.exe`, `.bat`, `.js`, `.docm`…): li salva soltanto.
- **Disconnessione.** Impostazioni → Account Google → **Scollega**: l'agent cancella i token e li revoca anche presso
  Google. Puoi controllare o togliere l'accesso anche da <https://myaccount.google.com/permissions>.

## Come funziona dentro l'agent

| Modulo | File | Ruolo |
| --- | --- | --- |
| Google Authentication | `Plugins/Google/GoogleAccount.cs` | OAuth 2.0 con PKCE e redirect locale, vault DPAPI, rinnovo, revoca, ambiti concessi |
| Google API Manager | `Plugins/Google/GoogleApi.cs` | token, controllo ambiti, retry con backoff (429/5xx, Retry-After), errori in italiano |
| Gmail Tools | `Plugins/Google/GmailTools.cs`, `GmailWriteTools.cs`, `GmailMessage.cs` | ricerca (anche solo le nuove, con la cronologia incrementale di Gmail), lettura, conversazioni, allegati; bozze, risposte, inoltri (con allegati), invio, archivio, etichette, cestino |
| Calendar Tools | `Plugins/Google/CalendarTools.cs`, `CalendarWriteTools.cs` | eventi in un periodo o per parole, tempo libero; creare (conflitti, ricorrenze, promemoria, invitati), spostare, modificare, eliminare, rispondere agli inviti |
| Permission Manager | `Core/Jarvis/PendingActions.cs`, `GoogleApi.RequiredScope` | operazioni in attesa del tuo "sì"; ambito Google necessario per ogni chiamata |
| Flussi combinati | `Plugins/Google/GoogleFlows.cs` | panoramica della giornata, preparazione a una riunione, appuntamento proposto in un'email → controllo calendario → proposta |
| Context Manager | `Plugins/Google/GoogleContext.cs` | email elencate/selezionata, conversazione, evento in discussione, operazioni fatte |
| AI Tool Calling | `Core/Jarvis/JarvisAssistant.cs`, `JarvisTools.cs` | gli strumenti Google sono azioni dell'Action Engine; `ToolSelector` li offre quando la richiesta parla di posta o appuntamenti, o subito dopo averli usati |

Gli strumenti esposti al modello sono `gmail_search_emails`, `gmail_read_email`, `gmail_read_thread`,
`gmail_get_attachment`, `gmail_compose`, `gmail_send_draft`, `gmail_modify_emails`, `gmail_manage_labels`,
`calendar_list_events`, `calendar_find_free_time`, `calendar_create_event`, `calendar_update_event`,
`calendar_delete_event`, `calendar_respond_invitation`, e i flussi combinati `google_day_overview` ("cosa ho oggi?",
"organizzami la giornata": eventi, tempo libero e email da leggere, con quelle che sembrano chiedere una risposta),
`google_prepare_meeting` ("preparami alla riunione di domani": evento, partecipanti ed email collegate) e
`calendar_propose_from_email` ("aggiungi l'appuntamento che mi propone": controlla i conflitti, propone alternative o
prepara l'evento e chiede conferma). Il contesto ("questa email", "la seconda",
"quell'appuntamento") viene mostrato al modello con gli id reali, così le richieste successive non confondono email o
eventi diversi.

## Test

`windows-agent/tests/PcControlCenter.Tests/GoogleReadTests.cs` e `GoogleWriteTests.cs` eseguono gli strumenti veri contro un Google simulato
(`GoogleFakes.cs`) con gli stessi endpoint e JSON delle API ufficiali: token e rinnovo, retry, permessi mancanti,
cronologia incrementale, conversazioni, allegati, fuso orario, tempo libero, risposta → "Vuoi che la invii?" → "Sì",
"no", "sì ma cambia…", istruzioni dentro un'email che non vengono eseguite, conflitti, ricorrenze, inviti, e Aurora che
sceglie gli strumenti e mantiene il contesto tra una richiesta e l'altra. Un account Google reale non è stato provato dall'ambiente cloud.
