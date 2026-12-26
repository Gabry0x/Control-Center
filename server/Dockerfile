# Aurora sul server Linux: l'agent con il browser, la vista dal vivo e la voce di Elsa.
# Si costruisce dalla radice del repository (lo fa docker compose). Guida: documentation/SERVER-LINUX.md
FROM mcr.microsoft.com/dotnet/sdk:8.0-bookworm-slim AS build
WORKDIR /src
COPY windows-agent/ windows-agent/
COPY shared/ shared/
RUN dotnet publish windows-agent/src/PcControlCenter.Agent -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:8.0-bookworm-slim
RUN apt-get update \
 && apt-get install -y --no-install-recommends chromium xvfb x11vnc novnc fonts-dejavu fonts-liberation fonts-noto-color-emoji \
      python3 python3-venv tzdata ca-certificates util-linux \
 && python3 -m venv /opt/voice && /opt/voice/bin/pip install --no-cache-dir edge-tts \
 && rm -rf /var/lib/apt/lists/*
# Utente normale: l'agent e il browser non girano mai come root.
RUN useradd --uid 1000 --create-home --shell /usr/sbin/nologin aurora && mkdir -p /data && chown aurora:aurora /data \
 && mkdir -p /tmp/.X11-unix && chmod 1777 /tmp/.X11-unix
COPY --from=build /out/ /app/
COPY server/entrypoint.sh /usr/local/bin/entrypoint
COPY server/aurora /usr/local/bin/aurora
RUN chmod 755 /usr/local/bin/entrypoint /usr/local/bin/aurora
ENV PATH="/opt/voice/bin:${PATH}" \
    HOME=/data/home \
    DISPLAY=:99 \
    Agent__Server=true \
    Agent__DataDirectory=/data \
    Agent__AgentName="Aurora server" \
    Agent__VncPort=5999 \
    PCC_SECRET_KEY_FILE=/run/secrets/aurora.key
WORKDIR /app
USER aurora
ENTRYPOINT ["/usr/local/bin/entrypoint"]
