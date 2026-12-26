#!/bin/sh
# Avvia lo schermo virtuale e la vista dal vivo (solo sul server, mai verso la rete), poi l'agent.
set -eu
mkdir -p "$HOME"
rm -f /tmp/.X99-lock
# -nolisten local/tcp: con la rete dell'host nessun altro programma del server può agganciarsi allo schermo.
Xvfb :99 -screen 0 1280x800x24 -nolisten tcp -nolisten local >/dev/null 2>&1 &
i=0
while [ ! -e /tmp/.X11-unix/X99 ] && [ $i -lt 50 ]; do sleep 0.1; i=$((i + 1)); done
# La vista dal vivo passa dall'agent (cifrata, con un indirizzo che scade): x11vnc ascolta solo su 127.0.0.1.
x11vnc -display :99 -localhost -rfbport "${Agent__VncPort:-5999}" -forever -shared -nopw -quiet >/dev/null 2>&1 &

# La finestra del browser riempie lo schermo virtuale.
Agent__BrowserArguments="--window-position=0,0 --window-size=1280,800 ${Agent__BrowserArguments:-}"
export Agent__BrowserArguments
# Dopo un riavvio brusco il profilo può restare "in uso" da un contenitore che non c'è più.
rm -f /data/browser-profile/Singleton*

# Il browser tiene la sua protezione (sandbox) quando il server la permette; altrimenti si avvisa e si continua senza.
if ! unshare --user --map-root-user true >/dev/null 2>&1; then
  echo "ATTENZIONE: il sandbox del browser non è disponibile su questo server (vedi documentation/SERVER-LINUX.md)."
  Agent__BrowserArguments="--no-sandbox ${Agent__BrowserArguments:-}"
  export Agent__BrowserArguments
fi
exec dotnet /app/PcControlCenter.Agent.dll
