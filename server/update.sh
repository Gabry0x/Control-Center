#!/bin/sh
# Aggiorna il server all'ultima release pubblicata su GitHub, solo se è più nuova di quella installata.
set -eu
main() {
  cd "$(dirname "$0")/.."
  repo=Gabry0x/Control-Center
  latest=$(curl -fsSL "https://api.github.com/repos/$repo/releases/latest" | sed -n 's/.*"tag_name": *"\(v[0-9][0-9.]*\)".*/\1/p' | head -n 1)
  [ -n "$latest" ] || { echo "Nessuna release trovata"; return 0; }
  # La versione scritta nei file, o la release più alta già presente: un tag può non aver aggiornato il numero.
  files="v$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' windows-agent/Directory.Build.props)"
  # Quella che gira davvero, scritta solo a build finito: un build interrotto viene ritentato al giro dopo.
  done_file=server/.versione-installata
  [ -s "$done_file" ] || { echo "$files"; git -c safe.directory="$PWD" tag --merged HEAD --list 'v[0-9]*'; } | sort -V | tail -n 1 > "$done_file"
  current=$(cat "$done_file")
  newer() { [ "$1" != "$2" ] && [ "$(printf '%s\n%s\n' "$2" "$1" | sort -V | tail -n 1)" = "$1" ]; }
  # Mai tornare indietro se i file sono stati portati a mano oltre l'ultima release.
  newer "$latest" "$current" && ! newer "$files" "$latest" || return 0
  echo "$(date '+%F %T') aggiorno da $current a $latest"
  # Il repository è dell'utente che l'ha scaricato, lo script gira come root.
  git -c safe.directory="$PWD" fetch --quiet --tags origin
  git -c safe.directory="$PWD" checkout --quiet "$latest"
  cd server
  docker compose build --pull
  if [ -s rclone/rclone.conf ]; then docker compose --profile drive up -d; else docker compose up -d; fi
  echo "$latest" > "../$done_file"
  docker image prune -f >/dev/null
}
main "$@"
exit 0
