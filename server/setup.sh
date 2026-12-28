#!/bin/sh
# Prima installazione sul server: chiave dei segreti, cartelle, avvio e aggiornamento automatico.
set -eu
cd "$(dirname "$0")"
mkdir -p data/jarvis/notes secret rclone
if [ ! -f secret/aurora.key ]; then
  (umask 077 && head -c 32 /dev/urandom > secret/aurora.key)
  echo "Creata la chiave dei segreti in server/secret/aurora.key: tienine una copia al sicuro e non condividerla."
fi
# Il contenitore gira come utente 1000: deve leggere la chiave e scrivere i dati.
sudo chown -R 1000:1000 data secret rclone
sudo chmod 700 data secret rclone
sudo docker compose up -d --build

# Ogni notte alle 5 controlla se c'è una nuova release e, se c'è, aggiorna il server.
LINE="0 5 * * * $(pwd)/update.sh >> $(pwd)/update.log 2>&1"
(sudo crontab -l 2>/dev/null | grep -v '/server/update.sh' || true; echo "$LINE"; echo "* * * * * $(pwd)/update.sh --se-richiesto >> $(pwd)/update.log 2>&1") | sudo crontab -
echo "Fatto. Ora collega il PC:  sudo docker compose exec agent aurora link --host <indirizzo del PC> --code <codice>"
echo "Poi il QR per il telefono: sudo docker compose exec agent aurora pair"
