# Aurora sul server Linux

Il server di casa resta sempre acceso ed è la "testa" di Aurora: risponde con ChatGPT, Gemini e FreeLLM API, fa le
ricerche, usa il browser, tiene memoria, promemoria e notifiche. Il PC principale, quando è acceso, fa le cose che solo
lui può fare. Telefono e tablet si collegano solo al server.

| Con il PC spento | Solo con il PC acceso |
|---|---|
| Chat e voce, ricerche, browser, Gmail, calendario, promemoria, frigo, progetti, memoria, luci e prese | Volume, Sonar, Spotify, app e finestre, macro, schermo, sensori, file, documenti, lezioni, circuiti (Qwen), Kaggle |

Il server ritrova il PC da solo quando si accende, e può accenderlo ("accendi il PC").

## Cosa serve

- Ubuntu Server (va bene con 8 GB di RAM), in casa, sulla stessa rete del PC.
- PC principale con l'agent aggiornato.
- [Tailscale](https://tailscale.com/download) sul server e sul PC, con lo stesso account: l'indirizzo del PC non cambia
  mai, quindi non serve toccare il router. Sul server:
  `curl -fsSL https://tailscale.com/install.sh | sh && sudo tailscale up`.

## Installazione (una volta)

Sul server:

Se Docker c'è già (per esempio installato da un'altra piattaforma), non installare `docker.io`: andrebbe in conflitto.
Bastano `git` e `curl`, e `docker compose version` deve rispondere.

```bash
sudo apt update && sudo apt install -y git curl
command -v docker || sudo apt install -y docker.io docker-compose-v2
git clone https://github.com/Gabry0x/Control-Center.git
cd Control-Center/server
./setup.sh
```

`setup.sh` crea la chiave che cifra i segreti (`server/secret/aurora.key`: fanne una copia al sicuro, senza la chiave
gli accessi salvati vanno rifatti), avvia Aurora e programma l'aggiornamento notturno.

### Collegare il PC e copiare le impostazioni

Sul PC, dall'icona vicino all'orologio:

1. Attiva **Access from outside home (Tailscale)**: senza, il PC rifiuta le richieste che arrivano da Tailscale.
2. Apri **Set up the Linux server…**: mostra un comando già completo, con l'indirizzo Tailscale e due codici.

Sul server, nella cartella `Control-Center/server`, esegui quel comando entro 10 minuti:

```bash
./link.sh 100.101.102.103 123456 12345678
```

Collega il PC e copia sul server, dentro la connessione cifrata: chiavi Gemini, FreeLLM API e OpenAI, accessi ChatGPT e
Google, impostazioni di Aurora, frasi, promemoria, casa smart e Firebase. Il codice di copia si ottiene solo davanti al
PC, vale una volta sola, e niente finisce nel repository o nei log. Sul PC ChatGPT viene scollegato, perché lo stesso
accesso usato da due macchine le farebbe uscire entrambe.

**Da rifare a mano:**

- gli accessi ai siti nel browser di Aurora (dalla pagina del server, vedi sotto);
- il telefono e il tablet (un QR ciascuno);
- se la casa smart smette di rispondere, ricollega quell'account.

Spotify resta sul PC e non va rifatto.

### Collegare telefono e tablet

```bash
sudo docker compose exec agent aurora pair
```

Compare un QR nel terminale: inquadralo con l'app (vale 10 minuti, un dispositivo per volta). Se il QR porta un
indirizzo sbagliato, scrivi quello del server in `server/.env` come `AURORA_HOST=192.168.1.20` e riavvia con
`sudo docker compose up -d`.

Per non ricevere notifiche doppie, su ogni telefono o tablet: scegli il PC come computer attivo, in
Impostazioni → Notifiche tocca **Non ricevere più su questo telefono**, poi subito in Impostazioni → PC collegati tocca
**Dimentica** sul PC (altrimenti alla connessione dopo si registra di nuovo).

### Accessi che si aprono nel browser (ChatGPT, Google)

Premi "Accedi" nell'app: la pagina si apre sul PC. Alla fine il browser del PC mostra un errore su un indirizzo che
inizia con `http://localhost` o `http://127.0.0.1`: è normale. Copia tutto l'indirizzo e sul server:

```bash
sudo docker compose exec agent aurora callback "INDIRIZZO_COPIATO"
```

## Google Drive (memoria di Aurora)

Google non ha un programma per Linux: la sincronizzazione la fa [rclone](https://rclone.org/drive/), ogni due minuti,
nei due sensi.

1. Crea le **tue** credenziali Google gratuite, seguendo
   [Making your own client_id](https://rclone.org/drive/#making-your-own-client-id) (quelle condivise di rclone smettono
   di funzionare nel 2026). Nella schermata di consenso metti l'app **In produzione**: se resta "In prova", l'accesso
   scade dopo 7 giorni. Così invece non scade.
2. In `server/.env` scrivi il percorso della cartella di Aurora nel tuo Drive: `DRIVE_FOLDER=Aurora`.
3. `./drive.sh`, poi: `n` (nuovo), nome `gdrive`, tipo `drive`, il tuo client_id e secret, accesso completo (`1`), e
   alla domanda sul browser automatico rispondi **n**. rclone mostra un comando `rclone authorize …`: eseguilo sul PC
   (con [rclone per Windows](https://rclone.org/downloads/)), accedi a Google e incolla sul server il codice che compare.

La prima sincronizzazione unisce le due parti senza cancellare niente. Per controllare:
`sudo docker compose logs drive`.

## Fuori casa

Con Tailscale già sul server, nell'app attiva **Accesso da fuori casa** e tieni Tailscale anche sul telefono (vedi
[FUORI-CASA.md](FUORI-CASA.md)).

## Browser e "fammi vedere"

Il browser di Aurora gira sul server e si chiude da solo dopo 10 minuti senza uso, ma mai mentre lo stai guardando;
accessi e carrelli restano salvati.
Per accedere a un sito (anche con Google) di' «accedi a mano a …»: la finestra che si apre non è comandata da Aurora.
Con "mandamelo sul PC" la pagina trovata si apre nel browser del tuo PC.
Con "fammi vedere" si apre sul PC la sua vista dal vivo: lì puoi risolvere un captcha, accedere a un sito o premere tu
il tasto di pagamento. La prima volta il browser del PC avvisa del certificato, che è quello del tuo server. Il link
vale due ore.

## Pagina del server: browser di Aurora o Velxio

Scegli una password (una volta sola):

```bash
sudo docker compose exec agent aurora password
```

La pagina sta all'indirizzo del server, porta 5287 (`https://INDIRIZZO-DEL-SERVER:5287`). Dopo la password scegli
**Browser di Aurora**, per accedere ai siti (gli accessi restano salvati), oppure **Velxio**. Per il secondo pulsante
scrivi in `server/.env` l'indirizzo di Velxio, per esempio `VELXIO_URL=http://INDIRIZZO-DEL-SERVER:3080`, e poi
`sudo docker compose up -d`.

Per averla con un indirizzo Tailscale senza avvisi sul certificato, senza toccare quello di Velxio:

```bash
sudo tailscale serve --bg --https=8443 https+insecure://localhost:5287
```

Non usare mai `tailscale funnel`: pubblicherebbe la pagina su Internet (Aurora comunque la rifiuta).

## Accendere il PC da spento

Attiva **Wake on LAN** nel BIOS del PC e nella scheda di rete di Windows (Proprietà → Avanzate e Risparmio energia), e
disattiva l'avvio rapido. Poi: "Aurora, accendi il PC". Il PC va collegato via cavo, sulla stessa rete di casa del
server: il segnale di accensione passa da lì, non da Tailscale (da spento il PC non ha Tailscale). Il server impara da
solo la scheda di rete del PC al collegamento.

## Aggiornamenti

App e agent del PC si aggiornano come sempre. Il server controlla ogni notte alle 5 se c'è una nuova release e si
aggiorna da solo (`server/update.log`).

Per non aspettare la notte, di' ad Aurora **"aggiorna il server"**: parte entro un minuto, il server si riavvia e quando
ha finito arriva una notifica. A mano resta `sudo ./update.sh`.

Se il server è stato installato prima di questa funzione, per attivarla esegui una volta sola
`sudo ./update.sh && sudo ./update.sh` (la prima scarica la versione nuova, la seconda attiva il controllo).

## Sicurezza

- Si accettano solo la rete di casa e, se attivo, Tailscale. Non aprire porte sul router.
- I segreti sono cifrati con la chiave in `server/secret/`, mai nell'immagine o nel repository.
- La vista dal vivo ascolta solo dentro il server ed esce attraverso l'agent, cifrata e con un link che scade.
- Il server è pensato per un solo utente: chi può accedere al server può vedere anche il browser di Aurora.
- Se nei log compare *"il sandbox del browser non è disponibile"*, Ubuntu lo sta bloccando. Per riattivarlo:
  `echo 'kernel.apparmor_restrict_unprivileged_userns=0' | sudo tee /etc/sysctl.d/60-aurora.conf && sudo sysctl --system`
  (allenta una protezione di Ubuntu per tutto il server) e poi `sudo docker compose restart`.
- Con il firewall `ufw` attivo: `sudo ufw allow 5287/tcp && sudo ufw allow 5288/udp`.
