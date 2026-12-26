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

```bash
sudo apt update && sudo apt install -y docker.io docker-compose-v2 git curl
git clone https://github.com/Gabry0x/Control-Center.git
cd Control-Center/server
./setup.sh
```

`setup.sh` crea la chiave che cifra i segreti (`server/secret/aurora.key`: fanne una copia al sicuro, senza la chiave
gli accessi salvati vanno rifatti), avvia Aurora e programma l'aggiornamento notturno.

### Collegare il PC

Sul PC, dall'icona vicino all'orologio:

1. Attiva **Access from outside home (Tailscale)**: senza, il PC rifiuta le richieste che arrivano da Tailscale.
2. Apri **Pair a phone (QR code)…** e leggi il codice e l'indirizzo alla riga *Outside home (Tailscale)* (inizia con `100.`).

Poi sul server, con quell'indirizzo:

```bash
sudo docker compose exec agent aurora link --host 100.101.102.103 --code 123456
```

### Collegare telefono e tablet

```bash
sudo docker compose exec agent aurora pair
```

Compare un QR nel terminale: inquadralo con l'app (vale 10 minuti, un dispositivo per volta). Se il QR porta un
indirizzo sbagliato, scrivi quello del server in `server/.env` come `AURORA_HOST=192.168.1.20` e riavvia con
`sudo docker compose up -d`.

Poi nell'app, con il server come PC attivo, rimetti le impostazioni di Aurora (chiave Gemini, FreeLLM API, accesso
ChatGPT), Google, casa smart e notifiche: quelle del PC restano sul PC. Togli il telefono dai dispositivi del PC, così
non ricevi le notifiche doppie.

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

Il browser di Aurora gira sul server e si chiude da solo dopo 5 minuti senza uso (accessi e carrelli restano salvati).
Con "fammi vedere" si apre sul PC la sua vista dal vivo: lì puoi risolvere un captcha, accedere a un sito o premere tu
il tasto di pagamento. La prima volta il browser del PC avvisa del certificato, che è quello del tuo server. Il link
vale due ore.

## Accendere il PC da spento

Attiva **Wake on LAN** nel BIOS del PC e nella scheda di rete di Windows (Proprietà → Avanzate e Risparmio energia), e
disattiva l'avvio rapido. Poi: "Aurora, accendi il PC". Il PC va collegato via cavo, sulla stessa rete di casa del
server: il segnale di accensione passa da lì, non da Tailscale (da spento il PC non ha Tailscale). Il server impara da
solo la scheda di rete del PC al collegamento.

## Aggiornamenti

App e agent del PC si aggiornano come sempre. Il server controlla ogni notte alle 5 se c'è una nuova release e si
aggiorna da solo (`server/update.log`). A mano: `sudo ./update.sh`.

## Sicurezza

- Si accettano solo la rete di casa e, se attivo, Tailscale. Non aprire porte sul router.
- I segreti sono cifrati con la chiave in `server/secret/`, mai nell'immagine o nel repository.
- La vista dal vivo ascolta solo dentro il server ed esce attraverso l'agent, cifrata e con un link che scade.
- Il server è pensato per un solo utente: chi può accedere al server può vedere anche il browser di Aurora.
- Se nei log compare *"il sandbox del browser non è disponibile"*, Ubuntu lo sta bloccando. Per riattivarlo:
  `echo 'kernel.apparmor_restrict_unprivileged_userns=0' | sudo tee /etc/sysctl.d/60-aurora.conf && sudo sysctl --system`
  (allenta una protezione di Ubuntu per tutto il server) e poi `sudo docker compose restart`.
- Con il firewall `ufw` attivo: `sudo ufw allow 5287/tcp && sudo ufw allow 5288/udp`.
