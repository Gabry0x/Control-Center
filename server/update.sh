#!/bin/sh
# Aggiorna il server all'ultima release pubblicata su GitHub, solo se è più nuova di quella installata.
set -eu
# Il controllo al minuto per "aggiorna il server": si aggiunge da solo anche sulle installazioni già fatte.
install_watcher() {
  [ "$(id -u)" = 0 ] && command -v crontab >/dev/null || return 0
  ! crontab -l 2>/dev/null | grep -q '/server/update.sh --se-richiesto' || return 0
  dir=$(pwd)/server
  (crontab -l 2>/dev/null || true; echo "* * * * * $dir/update.sh --se-richiesto >> $dir/update.log 2>&1") | crontab -
}
main() {
  cd "$(dirname "$0")/.."
  install_watcher
  # Un aggiornamento alla volta: chi arriva mentre si costruisce aspetta il giro dopo.
  exec 9> server/.aggiornamento.lock
  flock -n 9 || return 0
  # Ogni minuto, con --se-richiesto: si parte solo se l'utente lo ha chiesto ad Aurora. Il file non viene mai letto.
  request=server/data/update.request
  if [ "${1:-}" = --se-richiesto ]; then
    [ -e "$request" ] || return 0
  fi
  rm -f "$request"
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
