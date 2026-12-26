#!/bin/sh
# Sincronizza /notes con la cartella "$DRIVE_FOLDER" del Google Drive configurato come "gdrive".
set -u
REMOTE="gdrive:${DRIVE_FOLDER:-Aurora}"
DONE=/config/.prima-sincronizzazione-fatta
sync_once() {
  # I file in conflitto restano entrambi: vince il più recente, l'altro tiene un nome diverso.
  rclone bisync /notes "$REMOTE" --workdir /config/bisync --create-empty-src-dirs --resilient --recover --max-lock 5m \
    --conflict-resolve newer --drive-skip-gdocs --exclude '.obsidian/workspace*' --log-level NOTICE "$@"
}
while true; do
  if [ ! -s /config/rclone.conf ]; then
    echo "Google Drive non ancora collegato: esegui ./drive.sh"
  elif [ ! -f "$DONE" ]; then
    # La prima volta unisce le due parti senza cancellare niente.
    rclone mkdir "$REMOTE" && sync_once --resync --resync-mode newer && touch "$DONE"
  else
    sync_once || echo "Sincronizzazione non riuscita: riprovo tra poco"
  fi
  sleep "${SYNC_SECONDS:-120}"
done
