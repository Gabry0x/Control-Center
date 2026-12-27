#!/bin/sh
# Aggiorna il server all'ultima release pubblicata su GitHub, solo se è più nuova di quella installata.
set -eu
main() {
  cd "$(dirname "$0")/.."
  repo=Gabry0x/Control-Center
  latest=$(curl -fsSL "https://api.github.com/repos/$repo/releases/latest" | sed -n 's/.*"tag_name": *"\(v[0-9][0-9.]*\)".*/\1/p' | head -n 1)
  [ -n "$latest" ] || { echo "Nessuna release trovata"; return 0; }
  # La versione scritta nei file, o la release più alta già presente: un tag può non aver aggiornato il numero.
  current=$({ echo "v$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' windows-agent/Directory.Build.props)"
              git -c safe.directory="$PWD" tag --merged HEAD --list 'v[0-9]*'; } | sort -V | tail -n 1)
  [ "$latest" != "$current" ] && [ "$(printf '%s\n%s\n' "$current" "$latest" | sort -V | tail -n 1)" = "$latest" ] || return 0
  echo "$(date '+%F %T') aggiorno da $current a $latest"
  # Il repository è dell'utente che l'ha scaricato, lo script gira come root.
  git -c safe.directory="$PWD" fetch --quiet --tags origin
  git -c safe.directory="$PWD" checkout --quiet "$latest"
  cd server
  docker compose build --pull
  if [ -s rclone/rclone.conf ]; then docker compose --profile drive up -d; else docker compose up -d; fi
  docker image prune -f >/dev/null
}
main "$@"
exit 0
