# Aurora con Gmail e Google Calendar

Aurora usa Gmail e Google Calendar come capacità interne: non ci sono schermate, widget o pannelli per la posta o
il calendario. L'unica cosa da fare nell'app è **collegare l'account Google** (Impostazioni → Account Google); da lì in
poi si chiede tutto ad Aurora, a voce o in chat:

- "Aurora, leggimi le email di oggi." · "Cosa mi ha scritto il professore?" · "Cerca l'ultima email di Innovatech."
- "Riassumimi questa conversazione." · "Scarica l'allegato." · "Ci sono email nuove?"
- "Cosa ho da fare domani?" · "Quando sono libero questa settimana?" · "Com'è la mia giornata?"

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

| Ambito | A cosa serve |
| --- | --- |
| `gmail.readonly` | cercare e leggere email, conversazioni e allegati |
| `calendar.events.readonly` | leggere appuntamenti e calcolare il tempo libero |

Aurora chiede solo questi. Se in futuro servono permessi in più (per esempio per scrivere bozze o creare eventi),
l'app lo dice e basta premere **Ricollega**. Se un permesso manca, Aurora risponde "non ho il permesso Google per
questa operazione" invece di provare.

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
| Gmail Tools | `Plugins/Google/GmailTools.cs`, `GmailMessage.cs` | ricerca (anche solo le nuove, con la cronologia incrementale di Gmail), lettura, conversazioni, allegati |
| Calendar Tools | `Plugins/Google/CalendarTools.cs` | eventi in un periodo o per parole, tempo libero giorno per giorno |
| Context Manager | `Plugins/Google/GoogleContext.cs` | email elencate/selezionata, conversazione, evento in discussione, operazioni fatte |
| AI Tool Calling | `Core/Jarvis/JarvisAssistant.cs`, `JarvisTools.cs` | gli strumenti Google sono azioni dell'Action Engine; `ToolSelector` li offre quando la richiesta parla di posta o appuntamenti, o subito dopo averli usati |

Gli strumenti esposti al modello sono `gmail_search_emails`, `gmail_read_email`, `gmail_read_thread`,
`gmail_get_attachment`, `calendar_list_events`, `calendar_find_free_time`. Il contesto ("questa email", "la seconda",
"quell'appuntamento") viene mostrato al modello con gli id reali, così le richieste successive non confondono email o
eventi diversi.

## Test

`windows-agent/tests/PcControlCenter.Tests/GoogleReadTests.cs` esegue gli strumenti veri contro un Google simulato
(`GoogleFakes.cs`) con gli stessi endpoint e JSON delle API ufficiali: token e rinnovo, retry, permessi mancanti,
cronologia incrementale, conversazioni, allegati, fuso orario, tempo libero, e Aurora che sceglie gli strumenti e
mantiene il contesto tra una richiesta e l'altra. Un account Google reale non è stato provato dall'ambiente cloud.
