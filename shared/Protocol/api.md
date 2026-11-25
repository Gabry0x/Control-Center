# Agent API v1 (Android ↔ Windows)

Base URL: `https://<pc-ip>:5287/api/v1`. TLS with the agent's self-signed certificate, pinned by
SHA-256 fingerprint. JSON, camelCase, enums in camelCase (`safe`, `confirmationRequired`, …).
LAN only by default: requests from public IP addresses get `403` unless `Agent:AllowRemoteNetworks=true`.
Rate limits per client IP: 300 requests / 10 s; `/pair` 10 / minute (`429` when exceeded).

## Authentication

| Endpoint | Auth | Description |
|---|---|---|
| `GET /info` | none | `{name, agentId, apiVersion, version, platform, certificateSha256}` |
| `POST /pair` `{code, deviceName}` | none | One-time 6-digit code shown by the agent (tray/console). Returns `{token, deviceId, agent}`. Wrong code ×5 → 1-minute lockout and new code. |
| everything else | `Authorization: Bearer <token>` | Tokens are per device; only their SHA-256 hash is stored on the PC. `401` = revoked. |

Pairing URI (QR code): `pcc://pair?host=192.168.1.20&port=5287&code=123456&fp=<sha256>`.
LAN discovery: UDP broadcast `PCC_DISCOVER_V1` to port 5288 → JSON `{protocol:"pcc-discovery/1", name, agentId, port, https, certificateSha256}`.

## Action Engine

| Endpoint | Description |
|---|---|
| `GET /actions/types` | `ActionTypeDescriptor[]` of enabled modules (shared/Contracts/action-type-descriptor.schema.json) |
| `POST /actions/execute` `{action, source: "user"|"ai", confirmationToken?}` | Returns `ActionResult` `{status, message, data?, errors[], steps?, risk?, confirmationToken?}` |
| `GET /ai/tools` | AI tool definitions (name, description, JSON Schema) allowed by the PC's AI policy |

Confirmation protocol: a critical action (or a sensitive one from the AI) returns
`status: "confirmationRequired"` with a one-time `confirmationToken` (2 minutes, bound to type + parameters).
After the user confirms, the client re-sends the **same** action with that token.

## Plugins

`GET /plugins`, `GET /plugins/{id}`, `POST /plugins/{id}/enable|disable`,
`POST /plugins/{id}/permissions {grant:[], revoke:[]}`, `PUT /plugins/{id}/config {…}`,
`POST /plugins/import` (body = `pcc-plugin/1` package, max 512 KB), `DELETE /plugins/{id}`,
`GET /permissions` (permission → description).

## Security, audit, devices

`GET|PUT /security` (`aiEnabled`, `aiReadOnly`, `aiAllowedCategories`, `aiBlockedActionTypes`, `confirmSensitiveUserActions`),
`GET /audit?limit=&source=`, `GET /devices`, `DELETE /devices/{id}`.

## Real-time events

`GET /events?hardwareMs=3000&systemMs=15000` (WebSocket, same Bearer header). Messages:

```json
{"event":"hardware","data":{"cpu":{"name":"…","usage":{"value":12.5,"unit":"%","source":"GetSystemTimes"},"temperature":{"value":null,"unit":"°C","unavailable":"…"}},"gpu":{…},"ram":{…}}}
{"event":"system","data":{"machineName":"…","os":"…","uptimeSeconds":123,"disks":[…],"network":[…]}}
{"event":"action","type":"application.launch","status":"succeeded","source":"user","message":"Discord started"}
```

A sensor that cannot be read always has `value: null` and an `unavailable` reason — never an estimate.

## JARVIS (`/api/v1/jarvis`, stessa autenticazione)
| Metodo | Percorso | Descrizione |
|---|---|---|
| GET | `/state` | stato, cronologia, conferme in attesa, preferenze ricordate |
| POST | `/ask` `{"text"}` | richiesta testuale (comandi comuni eseguiti localmente, il resto all'AI) |
| POST | `/listen` · `/stop` · `/clear` | ascolto vocale sul PC · interruzione · nuova conversazione |
| POST | `/confirm/{id}` `{"approve"}` | risposta a una conferma (anche data a voce durante la sessione vocale) |
| GET/PUT | `/settings` | impostazioni (incl. `wakeEngine`, `bargeInEnabled`, `bargeInSensitivity`, `fastModel`, `localIntents`, `smartToolSelection`, `disableThinking`, `phoneticLexicon`, `ttsProvider` = `windows`/`piper`/`kokoro`/`azure`/`auto`) |
| POST | `/test` | verifica dell'endpoint AI |
| GET | `/diagnostics` | prestazioni misurate: `process` (RAM agent/figli/istanze duplicate, CPU, thread), `ai`, `voice` (STT, TTS, wake, VAD, eco, interruzioni), `connection`, latenze |
| GET | `/trace` | ultime esecuzioni di strumenti (tool, argomenti, esito, durata, origine `local`/`ai`) |
| POST | `/eval` `{"models":[…]}` | confronto reale dei modelli sulla suite di richieste di JARVIS |

Eventi WebSocket `jarvis`: `voice_wake`, `state` (`standby`, `listening`, `thinking`, `executing`, `speaking`,
`interrupted`, `error`), `line`, `action` (con `durationMs`), `confirm`, `confirm_resolved`, `cleared`, `error`.
