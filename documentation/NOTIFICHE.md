# Notifiche sul telefono

Il PC manda notifiche al telefono anche con l'app chiusa e fuori casa: promemoria e timer chiesti ad Aurora, il
briefing del mattino, le ricerche lunghe finite, le domande di Aurora quando l'app è chiusa, le nuove email importanti
e gli appuntamenti che stanno per iniziare.

## Come funziona

- Le notifiche viaggiano con **Firebase Cloud Messaging** (gratis) di un progetto Firebase **tuo**: nessun server nostro,
  nessun abbonamento, nessuna RAM in più sull'agent (manda una richiesta solo quando c'è una notifica).
- Ogni notifica è **cifrata** (AES-256-GCM) con una chiave creata dal telefono e data solo al PC durante il
  collegamento: Google la trasporta ma non può leggerla. Il telefono la decifra e la mostra.
- La chiave privata dell'account di servizio resta sul PC, cifrata con DPAPI; al telefono arrivano solo gli id
  pubblici del progetto.

## Configurazione (una volta sola, circa 5 minuti)

1. Vai su [console.firebase.google.com](https://console.firebase.google.com/) e accedi con il tuo account Google.
2. **Crea un progetto** (il nome che vuoi, per esempio `control-center`). Google Analytics non serve: puoi disattivarlo.
3. Nella pagina del progetto tocca l'icona **Android** («Aggiungi app») e scrivi come nome pacchetto
   **`com.pcc.app`** (esattamente così). Il resto è facoltativo. Scarica **google-services.json** e salta gli altri
   passaggi (SDK, Gradle: non servono, l'app è già pronta).
4. Ruota dentata → **Impostazioni progetto** → scheda **Account di servizio** → **Genera nuova chiave privata** →
   conferma. Si scarica un file `.json`: è la chiave per inviare le notifiche, tienila per te.
5. Metti i due file sul telefono (per esempio nella cartella Download, o su Drive).
6. Nell'app, con il PC collegato: **Impostazioni → App → Notifiche**:
   tocca **Scegli i due file di Firebase**, apri la cartella dove li hai messi (di solito *Download*, dal menu ☰ in
   alto a sinistra del selettore) e scegli i due file `.json`, insieme (tieni premuto il primo) o uno alla volta.
   L'app li manda al PC, che li controlla e li salva cifrati. Lo stato diventa **Attive**.
7. Tocca **Invia una prova**: in pochi secondi arriva «Prova notifiche».
8. Su ogni altro telefono o tablet basta aprire l'app con il PC collegato: si registra da solo.

Dopo il passo 6 puoi cancellare i file dal telefono.

## Cosa arriva

| Notifica | Quando | Nell'orario di silenzio |
|---|---|---|
| Promemoria e timer | All'ora chiesta: «Aurora, ricordami alle 18 di chiamare Marco», «timer 10 minuti», «avvisami tra mezz'ora» | Suona comunque |
| Briefing del mattino | All'ora scelta (07:30 di base): meteo, appuntamenti, email, attività in scadenza. Se il PC si accende più di 2 ore dopo, per quel giorno salta | Aspetta |
| Ricerca pronta | Quando una ricerca approfondita è finita | Aspetta |
| Domande di Aurora | Quando Aurora aspetta il tuo sì (per esempio dati sensibili) e nessuna app è aperta | Suona comunque |
| Email importanti | Nuove email non lette che Gmail segna come importanti, niente newsletter (controllo ogni 3 minuti) | Aspetta |
| Appuntamenti | 5, 10, 15, 30 o 60 minuti prima (controllo ogni 2 minuti) | Aspetta |
| Scadenze del frigo | Una volta al giorno all'ora scelta (09:00 di base): cosa scade entro 0, 1, 2, 3 o 5 giorni e cosa è già scaduto (vedi [FRIGO.md](FRIGO.md)) | Aspetta |

Ogni tipo si accende o spegne in *Notifiche*; l'orario di silenzio di base è 23:00–07:00. Ogni tipo ha anche il suo
canale in Android (Impostazioni del telefono → App → PC Control Center → Notifiche), per scegliere suono e vibrazione.

Email e appuntamenti servono Gmail e Calendario collegati (vedi [GOOGLE.md](GOOGLE.md)). Alla prima accensione le
email già presenti vengono solo segnate come viste, così non arriva una raffica di notifiche vecchie.

## Promemoria

Aurora li crea senza chiedere conferma (servono solo a ricordarti qualcosa). Puoi chiederle «che promemoria ho?» o
«cancella il promemoria del forno», oppure vederli e cancellarli in fondo alla pagina *Notifiche*. Stanno sul PC
(`push/reminders.json` nella cartella dati dell'agent): **il PC deve essere acceso** all'ora del promemoria.

## Se non arriva niente

- *Stato* dice **Telefono non registrato**: tocca *Ricevi su questo telefono* con il PC collegato.
- *Ultimo problema* mostra l'errore di Firebase: di solito un file sbagliato o la chiave eliminata dalla console
  (rigenerala e scegli di nuovo i due file).
- Android 13 e successivi: tocca *Consenti le notifiche*, oppure abilitale dalle impostazioni del telefono.
- Alcuni telefoni (Xiaomi, Huawei, Oppo…) bloccano le app in sottofondo: togli il «risparmio energetico» per
  PC Control Center.
- Disinstallando l'app il PC smette da solo di inviare a quel telefono; revocando il telefono dalle Impostazioni
  del PC anche.
