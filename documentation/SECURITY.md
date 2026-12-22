# Sicurezza

- **Rete**: solo LAN (richieste da IP pubblici rifiutate), TLS con certificato self-signed pinnato, firewall
  Windows solo profilo *Privato*. Modalità remota: `Agent:AllowRemoteNetworks=true`, da usare solo dietro VPN.
- **Fuori casa (Tailscale)**: interruttore nella tray o nell'app, spento di default, salvato in `remote-access.json`.
  Acceso, l'agent accetta in più solo 100.64.0.0/10 e fd7a:115c:a1e0::/48 (rete Tailscale dell'utente); regola
  firewall dedicata sulla porta 5287 limitata a 100.64.0.0/10. Nessuna porta sul router, nessun servizio di terzi
  nel percorso dei dati (WireGuard punto a punto; i relay DERP vedono solo traffico cifrato). Pairing, token e
  certificato pinnato invariati: l'app verifica lo stesso certificato su entrambe le strade.
- **Autenticazione**: codice di pairing monouso a 6 cifre (10 minuti, blocco dopo 5 errori, rate limit 10/min),
  token casuale 256 bit per dispositivo, salvato sul PC solo come hash SHA-256; revoca per dispositivo.
- **Replay**: tutto il traffico è TLS; i token di conferma sono monouso, scadono in 2 minuti e sono legati a
  tipo e parametri esatti dell'azione.
- **Comandi**: solo azioni tipizzate e validate (tipi, range, URL http/https, parametri sconosciuti rifiutati).
  Nessuna shell: i processi sono avviati con vettori di argomenti; gli argomenti di avvio arrivano solo dalla
  configurazione dell'utente. File eseguibili rifiutati da `files.open_file`.
- **Conferme**: critiche (spegnimento, riavvio, sleep, logoff) sempre; sensibili (chiusura app, modifiche
  repository/dashboard, eliminazioni) quando richieste dall'AI o da automazioni; eliminazioni dall'interfaccia
  sempre con dialogo.
- **Plugin**: permessi espliciti, nessuna escalation, nessun codice di terzi nel processo agent.
- **AI**: allowlist derivata dai descriptor, modalità solo analisi, categorie consentite, doppio controllo
  (telefono + PC), log di ogni azione con sorgente `ai`, revoca immediata da Impostazioni.
- **Segreti**: API key e token nell'Android Keystore (AES-256-GCM); mai nell'APK, nel repository, nei log o
  negli export (l'export si blocca se rileva stringhe simili a chiavi). Certificato agent protetto con DPAPI.
- **Backup Android disabilitato** per i dati dell'app (i segreti sono legati al dispositivo); usare l'export.
- **Dati verso l'AI**: richieste con dati sensibili verso servizi online diversi da ChatGPT chiedono conferma sul
  telefono; chiavi, password e token nei risultati degli strumenti e negli appunti sono oscurati prima dell'invio.
- **Registro azioni** (`logs/audit.jsonl`): i parametri privati (testi, telefoni) sono registrati solo come lunghezza;
  al massimo due file da 5 MB.

## Segreti nel repository

Il repository è pubblico: niente chiavi, password, token o dati personali nei file, nei test o nei messaggi di commit.
Gitleaks gira su tutta la cronologia (`.github/workflows/secret-scan.yml`) e in locale con
`pip install pre-commit && pre-commit install --hook-type pre-commit --hook-type pre-push`.
`.gitleaksignore` contiene solo valori finti dei test. Un segreto vero finito in un commit va **revocato subito**:
cancellarlo dalla cronologia non basta.

## Segnalare un problema

Usa *Security → Report a vulnerability* su GitHub (segnalazione privata), non una issue pubblica.
