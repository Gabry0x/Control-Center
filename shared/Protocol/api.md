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

## Smart home (`com.pcc.smarthome`)

Device and account management (control goes through the `smarthome.*` actions). Secrets are write-only: no
response ever contains a password, Tuya local key or cloud secret.

| Method | Path | Body / result |
|---|---|---|
| GET | `/smarthome/devices?state=true` | devices `{id,name,provider,kind,host,room,mac,model,tuyaId,tuyaVersion,hasLocalKey,devType,protocol,buttons:[{name,signal}],state:{online,on,brightness,color,colorTemp,mode,error,capabilities}}` |
| PUT | `/smarthome/devices` | add (no `id`) or edit: `{id?,name,provider:magichome\|tapo\|broadlink\|tuya,kind:light\|plug\|remote,host,room?,mac?,tuyaId?,tuyaVersion?,localKey?,devType?,protocol?}` |
| DELETE | `/smarthome/devices/{id}` | also forgets its local key |
| POST | `/smarthome/discover` | LAN search of all brands (≈7 s): `[{provider,host,name,mac,model,kind,tuyaId,tuyaVersion,devType,addedAs,note}]` |
| GET | `/smarthome/accounts` | `{smartLife:{configured,username (masked),pending},tapo:{configured,email (masked)},tuyaCloud:{configured,region,regions}}` |
| POST | `/smarthome/accounts/smartlife/qr` | `{userCode,showOnPc?}` → `{qr,png (base64),shownOnPc}`: QR for the Smart Life app (also shown in a window on the PC) |
| POST | `/smarthome/accounts/smartlife/poll` | `{done,accounts}`: `done` once the user approved in the app (tokens saved encrypted on the PC); the QR expires after 5 min |
| PUT | `/smarthome/accounts/tapo` | `{email,password}` |
| PUT | `/smarthome/accounts/tuya` | `{accessId,accessSecret,region}` |
| DELETE | `/smarthome/accounts/{smartlife\|tapo\|tuya}` | |
| POST | `/smarthome/sync` | reads every linked account (Smart Life or Tuya project: ids, names, local keys; TP-Link: names, MACs), searches the LAN (MAC → IP also via the ARP table) and adds/updates devices; Magic Home and Broadlink are added from the LAN: `{added,updated,notOnLan,needs,errors,devices}` |
| POST | `/smarthome/tuya/import` | 2.7.0 name of `/smarthome/sync` |

## Real-time events

`GET /events?hardwareMs=3000&systemMs=15000` (WebSocket, same Bearer header). Messages:

```json
{"event":"hardware","data":{"cpu":{"name":"…","usage":{"value":12.5,"unit":"%","source":"GetSystemTimes"},"temperature":{"value":null,"unit":"°C","unavailable":"…"}},"gpu":{…},"ram":{…}}}
{"event":"system","data":{"machineName":"…","os":"…","uptimeSeconds":123,"disks":[…],"network":[…]}}
{"event":"action","type":"application.launch","status":"succeeded","source":"user","message":"Discord started"}
```

A sensor that cannot be read always has `value: null` and an `unavailable` reason — never an estimate.

## Diagnostica (stessa autenticazione)
| Metodo | Percorso | Descrizione |
|---|---|---|
| GET | `/api/v1/diagnostics` | prestazioni misurate: `process` (RAM agent/figli/istanze duplicate, CPU, thread), `connection` (dashboard collegate, ultimo campione hardware) |
| GET | `/api/v1/update` | stato aggiornamenti: `currentVersion`, `latestVersion`, `agentUpdateReady`, `apkVersion`, `apkSize`, `releaseNotes`, `lastCheck`, `lastError` |
| POST | `/api/v1/update/check` | controlla subito la release GitHub più recente e scarica installer e APK |
| GET | `/api/v1/update/apk` | l'APK scaricato dall'agent (`application/vnd.android.package-archive`, supporta Range) |
| POST | `/api/v1/update/agent/install` | avvia l'installer dell'agent in modalità silenziosa (Windows chiede la conferma amministratore sul PC) |
