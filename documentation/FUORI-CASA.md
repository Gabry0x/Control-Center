# Aurora e il PC da fuori casa (Tailscale)

Con **Accesso da fuori casa** il telefono raggiunge il PC anche quando sei in giro (4G/5G, Wi‑Fi di altri): parli
con Aurora, vedi lo stato del PC (CPU, GPU, RAM, temperature, rete), usi pulsanti, Spotify e casa smart come a casa.
Il PC resta acceso e fa da server.

Il collegamento passa da **Tailscale**, una rete privata gratuita tra i tuoi dispositivi (WireGuard, cifrata da un
capo all'altro). Così:

- **nessuna porta aperta** sul router e il PC non è visibile su internet; funziona anche con CGNAT e reti mobili;
- **gratis**: il piano Personal di Tailscale copre fino a 6 utenti, più che sufficiente per PC, telefono e tablet;
- **zero RAM in più per l'agent**: Tailscale è un programma a parte (servizio di Windows); l'agent legge solo il suo
  indirizzo quando serve, senza nulla in background;
- **stesse protezioni di casa**: pairing, token per dispositivo, certificato pinnato e conferme restano identici.
  L'agent accetta solo gli indirizzi Tailscale (100.64.0.0/10, fd7a:115c:a1e0::/48); il resto di internet è rifiutato.

## Configurazione (una volta sola, circa 5 minuti)

### 1. Sul PC

1. Scarica Tailscale per Windows da <https://tailscale.com/download/windows> e installalo.
2. Avvialo dall'icona nella tray e **accedi** (Google, Microsoft, GitHub o Apple: scegli quello che preferisci e
   usa lo **stesso** sul telefono).
3. Nella tray di Tailscale controlla che risulti **Connected**. Il PC ottiene un indirizzo tipo `100.x.y.z`.
4. Consigliato: nel [pannello di Tailscale](https://login.tailscale.com/admin/machines) apri il menu `…` del PC →
   **Disable key expiry**, così il PC non si scollega ogni 180 giorni quando sei fuori.

### 2. Nell'agent

1. Clic destro sull'icona di PC Control Center nella tray → **Access from outside home (Tailscale)**: si attiva la
   spunta e una finestra mostra l'indirizzo Tailscale del PC.
   In alternativa, dall'app: Impostazioni → **Accesso da fuori casa** → interruttore.
2. Il firewall è già configurato dall'installer 2.11.0 (regola *PC Control Center Agent (Tailscale)*, porta 5287 solo
   da indirizzi Tailscale). Se hai installato l'agent con `scripts/install-agent.ps1`, rilancialo con `-Firewall`.

### 3. Sul telefono (e tablet)

1. Installa **Tailscale** dal Play Store (`com.tailscale.ipn`; c'è anche il pulsante in Impostazioni → Accesso da
   fuori casa) e accedi con lo **stesso account** del PC. Accetta la richiesta di VPN di Android.
2. Apri PC Control Center **una volta a casa**: l'app legge l'indirizzo Tailscale del PC e lo salva. (Oppure associa
   di nuovo il telefono: con l'accesso da fuori casa acceso il QR contiene anche quell'indirizzo.)
3. In Impostazioni → Accesso da fuori casa deve comparire **"Pronto"**.
4. Lascia Tailscale attivo. Facoltativo: Android → Impostazioni → Rete → VPN → Tailscale → **VPN sempre attiva**.

## Come funziona nell'app

- L'app prova **prima la rete di casa**, poi l'indirizzo Tailscale (ogni tentativo dura al massimo pochi secondi).
- Quando cambi rete (esci di casa, passi dal Wi‑Fi ai dati) si ricollega subito sulla strada giusta.
- In Home compare **"Connesso da remoto"** (sui tablet grandi "da remoto" nella barra in alto).
- Aurora funziona uguale: voce, risposte parlate con Elsa, conferme. La voce Elsa arriva dal PC come audio MP3, quindi
  consuma qualche decina di KB per risposta sui dati mobili.

## Problemi comuni

| Cosa vedi | Cosa fare |
|---|---|
| "PC non raggiungibile" fuori casa | Tailscale attivo sul telefono? Il PC è acceso e **non in sospensione**? (Windows → Alimentazione → Sospensione: *Mai* quando è collegato alla corrente.) |
| "Acceso, ma Tailscale non è collegato sul PC" | Apri Tailscale sul PC e accedi; deve essere *Connected*. |
| "Access from outside home is off on the PC" | Accendi l'interruttore nella tray dell'agent o nell'app (da casa). |
| Funziona a casa ma non fuori | Apri l'app una volta a casa dopo aver acceso l'interruttore, così salva l'indirizzo Tailscale. |
| Un'altra VPN sul telefono | Android permette una sola VPN alla volta: Tailscale deve essere quella attiva. |

## Per spegnere

Togli la spunta dalla tray (o l'interruttore nell'app): l'agent torna a rispondere solo sulla rete di casa, anche se
Tailscale resta installato.
