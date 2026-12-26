#!/bin/sh
# Collega il PC principale e copia sul server chiavi, accessi e impostazioni.
# Il comando completo, con i codici, lo mostra il PC: icona vicino all'orologio, "Set up the Linux server…".
set -eu
[ $# -eq 3 ] || { echo "Uso: ./link.sh <indirizzo del PC> <codice> <codice di copia>"; exit 2; }
cd "$(dirname "$0")"
sudo docker compose exec -T agent aurora link --host "$1" --code "$2"
sudo docker compose exec -T agent aurora import --code "$3"
sudo docker compose restart agent
