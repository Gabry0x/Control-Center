# ChatGPT come primo modello di Aurora

Da 2.11.0 Aurora può usare il **tuo abbonamento ChatGPT** (anche Free o Go) come se fosse una chiave API: niente
API a consumo, niente costi in più oltre all'abbonamento. L'ordine è automatico:

1. **ChatGPT** con il tuo piano (Go, Plus… o Free quando l'abbonamento finisce);
2. quando ChatGPT arriva al limite del piano, è lento o non risponde → **Gemini** (chiave gratuita di AI Studio);
3. quando anche Gemini non risponde → la riserva **FreeLLMAPI** (anche in parallelo, come prima).

Appena il limite di ChatGPT si azzera Aurora torna da sola a ChatGPT. Non devi cambiare niente a mano.

## Come funziona

- L'agent sul PC parla direttamente con ChatGPT usando lo stesso accesso di **Codex** (l'assistente di OpenAI per
  programmatori, incluso in tutti i piani ChatGPT, anche Free e Go). Non c'è nessun proxy o programma in più: zero RAM
  aggiuntiva.
- Il login si fa una volta dall'app: la pagina di OpenAI si apre **nel browser del PC** e la password la scrivi solo
  lì. Sul PC restano, cifrati con DPAPI (`%LOCALAPPDATA%\PcControlCenter\chatgpt\secrets.bin`), il token di rinnovo,
  l'e-mail e il piano. Il telefono non riceve mai nessun token.
- Il piano si aggiorna da solo a ogni rinnovo del token (ogni ora): quando Go scade l'account torna Free e Aurora
  continua con i limiti e i modelli del piano Free. Se il modello scelto non c'è più nel piano, Aurora prende il
  primo disponibile.
- Il modello, se lo lasci vuoto, è il primo che il tuo piano offre. Le chiacchiere usano il ragionamento più leggero
  del modello, le richieste normali "low", quelle difficili ("pensaci bene") il livello scelto nelle impostazioni.

> **Attenzione:** usare l'abbonamento ChatGPT da un programma che non è Codex non è un'integrazione ufficiale di
> OpenAI. OpenAI potrebbe bloccare l'accesso o, nel caso peggiore, l'account. È una scelta che hai fatto sapendolo.
> Se un giorno smette di funzionare, Aurora passa da sola a Gemini e FreeLLMAPI.
> Esiste anche un accesso ufficiale ("Sign in with ChatGPT" per app open source), ma vale solo per i piani Plus e Pro.

## Abbonarsi e collegare ChatGPT (una volta sola)

1. **Abbonamento** (facoltativo): su <https://chatgpt.com> → menu del profilo → passa a un piano superiore (upgrade) → scegli
   **Go** (il piano a pagamento più economico). Puoi anche provare prima con l'account **Free**: funziona allo stesso
   modo, con limiti più bassi.
2. **Addestramento disattivato** (consigliato): su <https://chatgpt.com> → *Impostazioni* → *Controlli dati* →
   spegni **"Migliora il modello per tutti"**. Così le conversazioni del tuo account non vengono usate per addestrare
   i modelli. (L'interruttore è dell'account; OpenAI non dice esplicitamente se valga in ogni caso anche per Codex.)
3. **Aggiorna l'agent e l'app** alla 2.11.0.
4. Sul telefono: Aurora → ⚙️ *Impostazioni Aurora* → sezione **ChatGPT (il tuo abbonamento)** → **Accedi a ChatGPT**.
   Sul PC si apre il browser con la pagina di OpenAI: accedi e conferma. La pagina dice "ChatGPT è collegato ad
   Aurora" e l'app mostra e-mail e piano.
   - Se compare "porta 1455 occupata": chiudi Codex se lo hai aperto in un terminale e riprova.
   - Il login deve avvenire sul PC (la pagina torna a `localhost:1455` del PC), non sul telefono.
5. Lascia acceso **Usa ChatGPT per primo**. Gemini e FreeLLMAPI restano configurati come prima, come riserve.

Per scollegare: *Esci da ChatGPT* nella stessa sezione. Puoi anche revocare l'accesso da chatgpt.com →
*Impostazioni* → *Sicurezza*.

## Limiti

Il piano ha limiti di utilizzo (finestre di qualche ora e settimanali, più bassi su Free). Quando ChatGPT risponde
"limite raggiunto", Aurora va in pausa con ChatGPT fino all'ora di ripristino indicata da OpenAI (15 minuti se non la
indica) e nel frattempo usa Gemini. Lo vedi in *Impostazioni Aurora* ("In pausa: limite del piano Go raggiunto…") e
nella Diagnostica dell'app. Anche le attività in background (memoria, ricerche approfondite) consumano il limite.

## Dati sensibili

Gemini con la chiave gratuita e i servizi gratuiti di FreeLLMAPI possono usare le richieste per migliorare i loro
modelli. Per questo, quando una richiesta contiene **dati sensibili** e ChatGPT non è disponibile, Aurora **non passa
da sola** agli altri servizi: ti chiede conferma sul telefono (notifica "Aurora: dati sensibili" e finestra nell'app,
con *Manda comunque* o *Fermati*). Se non rispondi entro 2 minuti si ferma. Quando ChatGPT è disponibile non chiede
niente.

Il riconoscimento è locale (nessun modello viene interpellato) e, di base, scatta **solo per dati con un formato
preciso**, così i falsi allarmi sono rari:

- IBAN (con cifre di controllo valide), numeri di carta (controllo Luhn), codice fiscale;
- password, PIN o codici scritti con il loro valore ("la password del wifi è Gatto2024!"; non "la password è
  sbagliata");
- chiavi API e token (sk-…, AIza…, ghp_…);
- numeri di documenti (passaporto, carta d'identità, patente, tessera sanitaria);
- referti e diagnosi esplicite ("mi hanno diagnosticato…", "referto", "esami del sangue").

Nomi, indirizzi o numeri di telefono da soli non fanno scattare niente. In *Impostazioni Aurora* puoi:

- spegnere la protezione;
- scegliere **Anche menzioni** per contare anche parole di salute (farmaci, sintomi…) e PIN o CVV senza valore;
- decidere se il tuo sì vale **per tutta la conversazione** (predefinito) o solo per quel messaggio.
