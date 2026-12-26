#!/bin/sh
# Collega Google Drive (una volta sola) e avvia la sincronizzazione.
set -eu
cd "$(dirname "$0")"
echo "Crea un remote di nome  gdrive  di tipo  drive  con il TUO client_id e client_secret (vedi la guida)."
sudo docker compose --profile drive run --rm --entrypoint rclone drive config
sudo docker compose --profile drive up -d drive
