# Agent API v1 (Android ↔ Windows)

Base URL: `https://<pc-ip>:5287/api/v1`. TLS with the agent's self-signed certificate, pinned by
SHA-256 fingerprint. JSON, camelCase, enums in camelCase (`safe`, `confirmationRequired`, …).
LAN only by default: requests from public IP addresses get `403` unless `Agent:AllowRemoteNetworks=true`.
With "access from outside home" on (`GET/PUT /remote-access`, body `{"enabled": true}`, answer
`{"enabled", "tailscaleAddress", "tailscaleConnected"}`), Tailscale addresses (100.64.0.0/10, fd7a:115c:a1e0::/48) are
accepted too. The pairing link may carry `&remote=<tailscale address>`.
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
`GET /audit?limit=&source=`, `GET /devices`, `DELETE /devices/{id}` (also deletes that device's settings copy).

## New phone or tablet (2.11.1)

| Method | Path | Notes |
|---|---|---|
| POST | `/pair/invite` | a paired device asks for the pairing link of another one: `{uri, code, expiresInMinutes, png}` (`png` = QR of `uri`, base64). Same single-use 10-minute code as the PC's QR. |
| PUT | `/profile` | body = this device's settings copy `{format, settings, workspace, secrets, prefs}` (≤ 900 KB). Stored DPAPI-encrypted, one per device, never logged. |
| GET | `/profile/latest` | most recent copy left by *another* paired device: `{deviceName, updatedAt, profile}`; 404 when none. |

`secrets` holds only the app's own AI keys (`ai_key_*`): never pairing tokens, never Spotify phone tokens.

## Macros on the PC and local data (Aurora OS, phase 2)

| Method | Path | Notes |
|---|---|---|
| PUT | `/macros` | body `{macros: [{id, name, icon?, steps: [ActionDefinition]}]}` (`shared/Contracts/pc-macros.schema.json`). Replaces the PC's copy; sent by the app at each connection and when its macros change (last device wins). 400 with the problems when invalid (duplicate ids, > 200 macros, > 50 steps). Older agents answer 404: the app stops asking until the next connection. |
| GET | `/macros` | `{updatedAt, fromDevice, macros: [{id, name, icon, steps: <count>}]}` (steps are not returned). |
| GET | `/storage` | data kept on this PC by the modules: `[{id, title, effect, sizeBytes}]`. |
| DELETE | `/storage/{id}` | deletes one module's data (e.g. `macros`); 404 for an unknown id. |

Actions: `macro.run` (`{macro}`: name or id; runs the steps as `action.sequence` with the highest risk of its steps,
refused before starting if a step exists only in the app) and `macro.list` (read-only). In the app the local
`macro.run` keeps precedence; the agent's one serves Aurora and the command center.

## Command center (Aurora OS, phase 3)

| Method | Path | Notes |
|---|---|---|
| POST | `/commands/plan` | body `{text}` (max 500 chars). Returns the plan, **nothing runs**: `{id, text, origin: local\|ai, steps: [{action, title, category, risk, readOnly, problem?, fallbacks}], risk, needsConfirmation, note?, createdAt}`. Local rules first (works without AI); otherwise Aurora's model proposes tool calls, which are only collected. Every step is checked by the engine (type, parameters, AI policy, module permissions, risk). A plan lives 10 minutes. |
| POST | `/commands/run` | body `{planId, confirmationToken?}`. Runs the plan (one action, or one `action.sequence` with `stopOnError: false`; several read-only steps run one by one). `{planId, status: succeeded\|partial\|failed\|confirmationRequired\|denied\|invalid, message, steps: [{title, type, status, message, data?, usedFallback}], confirmationToken?, risk, durationMs}`. On `confirmationRequired` send the same planId with the token after the user's yes. Audit entries carry the plan id as correlation id. |
| GET | `/commands/history?limit=` | last commands with their real outcome (no step data). Deletable via `DELETE /storage/command-history`. |
| GET | `/commands/suggest?q=&max=` | `[{category: app\|macro\|gruppi\|impostazioni\|recenti, title, command, detail?}]`: each `command` is understood by `/commands/plan`. |

New actions: `application.launch` takes an optional `path` (folder or file, only VS Code, File Explorer, Notepad,
Windows Terminal; executables refused), `application.groups` (read-only) and `application.close_group` (sensitive;
closes the running apps of a group, built-in `gaming`, `browser`, `chat`, `office`, editable in the module setting
`appGroups`), `windows.find_settings` (read-only) and `windows.open_settings` (module `com.pcc.settings`, opens a
`ms-settings:` page from a fixed list).

On the PC, **Ctrl+Alt+Space** opens the same command center as a small bar (desktop agent only).

## Ambienti / workspaces (Aurora OS, phase 4, module `com.pcc.workspaces`)

| Method | Path | Notes |
|---|---|---|
| GET | `/workspaces` | `[{id, name, icon?, apps: [{application, path?, window?: {monitor: {deviceName, width, height, x, y, primary}, x, y, width, height, state: normal\|maximized\|minimized}}], closeGroups: [..], actions: [ActionDefinition], updatedAt}]`. Window `x/y/width/height` are fractions (0-1) of the monitor's work area. Window titles are never stored. |
| PUT | `/workspaces` | body: one ambiente; creates it (empty `id`: made from the name) or replaces the one with the same id. 400 with the problems (no name, no apps or actions, > 20 apps, duplicate name, position outside the monitor). |
| DELETE | `/workspaces/{id}` | deletes one; the whole store is also deletable via `DELETE /storage/workspaces`. |
| GET | `/displays` | `[{number, deviceName, primary, bounds, workArea, scale}]` in physical pixels, primary first. |

Actions: `workspace.activate` (`{workspace}`; closes `closeGroups`, opens each app through `application.launch`, waits up
to 15 s for the windows and places them on the saved monitor, falling back to a monitor of the same size/position, then
the primary; then runs `actions` as a sequence; risk and confirmation are those of all its steps), `workspace.list`,
`workspace.capture` (`{name}`: saves the open apps and their window spots), `workspace.delete` (sensitive),
`display.monitors`, `window.place` (`{application, position: sinistra|destra|sopra|sotto|in alto a sinistra|…|schermo intero, monitor?}`).
Command center phrases: «attiva l'ambiente Lavoro», «salva le finestre come ambiente Studio», «metti VS Code a sinistra sul monitor 2».

## File search (Aurora OS, phase 5, module `com.pcc.filesearch`)

Only folders the user authorises are read (never a drive root, the whole user folder, system/program folders or
credential folders). The index (SQLite FTS5) is local, in the agent's data folder, and deletable
(`DELETE /storage/file-index`). Hidden/system items, links, `.`-folders, `node_modules`, `bin`, `obj` and similar are skipped.

| Method | Path | Notes |
|---|---|---|
| GET | `/files/folders` | `{folders: [{id, name, path, addedAt, state: waiting\|indexing\|ready\|missing\|error, files, processed, lastIndexed?, problem?}], options: {readContents, autoUpdate, allowChanges}, indexBytes}` |
| POST | `/files/folders` | `{path, name?}` authorises a folder (400 with the reason when refused). |
| DELETE | `/files/folders/{id}` | stops searching it and drops its part of the index; files are not touched. |
| PUT | `/files/options` | `{readContents, autoUpdate, allowChanges, searchByMeaning, imagesByMeaning}`. `searchByMeaning` (default on) adds search by meaning with the local embedding model; turning it off deletes the vectors. `imagesByMeaning` (default off): with `embeddinggemma-2:740m` installed, pictures are embedded by what they show (that model then replaces the 270m for everything). `allowChanges` (rename/move/copy/recycle) starts off and is never changed by an action. Turning `readContents` on or off rebuilds the index. |
| POST | `/files/reindex` | rescans every folder (only changed files are read again). |
| GET | `/files/search?q=&kind=&days=&max=` | `[{id, name, place: "Documenti › Casa", extension, size, modified, foundIn: name\|text\|name+text\|meaning, snippet?, picture}]`. `picture`: a JPG/PNG/GIF/WebP/BMP with a thumbnail. Words (FTS5) and meaning (EmbeddingGemma 2 in the local Ollama, when downloaded) are merged by rank; without the model it is words only. The snippet (matching words in «») is for the paired app only. |
| GET | `/files/meaning` | `{enabled, modelReady, model, withVector, files, ollama, pullPercent?, pullError?, images: {enabled, model, modelReady, active, pictures, seen, waitingForDocuments, pullPercent?, pullError?}}`: search by meaning, how many files already have a vector (max 50,000, files with text first); `images` = search in pictures (`seen` pictures embedded by the multimodal model; `waitingForDocuments` while Gemma reads a document, as the two models are never loaded together). |
| POST | `/files/meaning/pull?which=images` | downloads the embedding model into the local Ollama in the background (`embeddinggemma-2:270m`, text-only; with `which=images` `embeddinggemma-2:740m`, multimodal, about 1.3 GB); progress in GET. |
| GET | `/files/{id}/similar?kind=&max=` | files closest to file `id` by their stored vectors (no model is loaded); same shape as search, `foundIn: meaning`. |
| GET | `/files/{id}/thumbnail` | `{jpeg: base64}`: preview (max 320 px, EXIF upright) of a found picture, made in memory and never stored (not even cached); 404 for other files. |
| GET | `/files/browse?path=` | folder picker: no `path` → usual folders and drives; else `{path, parent, refusal?, dirs: [{name, path}]}`. |

Actions (category `files`; they take the `id` from a search, so no disk path reaches the AI or the audit log; the AI gets
names and places, never document text): `files.search` (`{query, kind?: documenti|pdf|fogli|presentazioni|immagini|video|audio|codice|archivi, days?, max?}`),
`files.open_found`, `files.show_found`, `files.rename` (`{id, name}`), `files.move` / `files.copy` (`{id, to: "Documenti/Casa/2026"}`),
`files.recycle` (Windows Recycle Bin), `files.undo` (last rename/move/copy, kept in memory only) — all changes are **critical**
(always confirmed) and refused while `allowChanges` is off — `files.search_folders`, `files.authorize_folder`
(`{folder}`: Documenti, Desktop, Download, Immagini, Musica, Video or a folder inside the user folder; critical),
`files.forget_folder` (sensitive).

## Documents (Aurora OS, phase 6, module `com.pcc.documents`)

Analysis runs on a small local model through Ollama on this PC (default `gemma3:4b`, about 3.3 GB, fits 6 GB of VRAM;
`keep_alive` 2 minutes so it is unloaded after use; 8k context, long documents in pieces). Only loopback Ollama
addresses are accepted.

| Method | Path | Notes |
|---|---|---|
| GET | `/documents/uploads` | the latest files sent by the app that are still there: `[{id, name, place, extension, picture}]` |
| POST | `/documents/upload` | `{name, file (base64, max 20 MB), place: "Folder/subfolder"}` → `{id, name, place, extension, picture}`; documents and pictures only, inside an authorised folder, never overwrites; name and content are not logged. |
| GET | `/documents/model` | `{state: ready\|modelMissing\|notInstalled\|checking, engine: ollama\|strata, detail?, installCommand?, model, installed: [..], pulling?, pullPercent?, pullError?, ollamaUrl, suggested: [{name, label, size, note}]}` |
| PUT | `/documents/model` | `{ollamaUrl?, localModel?}`; `strata:qwen4-35b-compact` runs in Strata, any other name in Ollama (400 for a non-local address or a bad name) |
| POST | `/documents/model/pull?model=` | downloads the chosen model through Ollama in the background (progress in GET); `model=embedding` downloads the embedding model instead. GET also reports `embeddingModel` and `embeddingReady`. |
| POST | `/documents/model/install` | opens the page of the missing program (Ollama or Strata) on the PC. |

Actions (category `documents`, take a file `id` from `files.search`): `documents.summarize`, `documents.extract`
(`private: {fields: [{label, value}], dates: [{what, date: yyyy-MM-dd}]}`), `documents.ask` (`{id, question}`),
`documents.draft` (`{request, source_id?}` → `private: {title, text}`), `documents.save_draft` (`{to, format?: word|pdf|markdown, title?}`, sensitive),
`documents.create` (`{title, text, to, format?}`, sensitive, never overwrites), `documents.local_model`.
The analyses also take a picture (JPG, PNG, GIF, WebP, BMP) with a model that sees them, never with `cloud`.
`documents.summarize_notes` (`{query, question?}`) and `gmail.summarize_private` (`{query?, max?, id?, n?, question?}`) read notes and emails with the local model only.
With `cloud: true` the text goes to Aurora's online model: the call is **critical** (confirmed every time, with the
document and the service named). Results carry `userOnly` (text) and `private` (data): the app shows them; Aurora writes
`userOnly` to the user word for word and removes both from what her online model receives. Parameters marked private
(`text`, `question`, `request`) are logged only as their length (audit and diagnostics).

## Memoria (Aurora OS, phase 7)

Aurora's notes in the memory folder (often synchronised by Google Drive). Ids are paths inside that folder
(`routine/palestra.md`), never full paths; these calls are not actions, so note text never reaches the audit log.
Links between notes are written `[[Titolo]]` in the text.

| Method | Path | Notes |
|---|---|---|
| GET | `/memory/notes?q=&area=&filter=review` | `{notes:[{id,title,area,status,expires,learned,source,updated,excerpt}], status:{online,count,pending,conflicts,toReview,synced,areas}}`; `filter=review` = learned by Aurora or to verify. With the embedding model, `q` also finds notes by meaning (vectors kept only in the agent's data folder). |
| GET | `/memory/graph` | `{nodes:[{id,title,area,profile}], edges:[[id,id]]}`: every note and link, no note text |
| GET | `/memory/note?id=` | full note + `links`, `backlinks` (`{id,title}`), `missingLinks` (titles without a note) |
| PUT | `/memory/note` | `{id?, title, text, area?, status?, expires?}`: create or edit (a new title renames; an edited note becomes the user's own, keeps its source); 400 if another note has that title |
| DELETE | `/memory/note?id=` | deletes the note file |
| POST | `/memory/note/confirm?id=` | "Giusto": learned / to-verify note becomes a lasting note of the user |
| POST | `/memory/sync` | re-reads the folder, writes queued changes |

Action `documents.remember` (`save_document_to_memory`, sensitive, permission `knowledge.write`): saves the last
summary or key data of a document as a note (`fonte: documento «…» (…)`); never replaces an existing note.

## Progetti (Aurora OS, phase 8, module `com.pcc.projects`)

Projects and tasks in the memory folder (`progetti/progetti.json`, daily backups in `progetti/backup`). These REST calls
are the user's own changes and are not actions (names and titles never reach the audit log).

| Method | Path | Notes |
|---|---|---|
| GET | `/projects` | `{projects:[{id,name,description,status,deadline,color,notes,tasks:[{id,title,done,due,priority,note,source,byAurora,created,doneAt}],created,updated}], agenda:[{projectId,project,color,taskId,title,due,daysLeft,priority}]}` (agenda: open tasks of active projects late or due within 7 days) |
| POST | `/projects` | `{name, description?, deadline?, color?, notes?}` |
| PUT | `/projects/{id}` | `{name?, description?, status? (attivo, in pausa, concluso), deadline? ("" clears), color?, notes?}` |
| DELETE | `/projects/{id}` | |
| POST | `/projects/{id}/tasks` | `{tasks:[{title, due?, priority? (alta, media, bassa), note?, source?}]}` (up to 50) → project |
| PUT | `/projects/{id}/tasks/{taskId}` | `{title?, due? ("" clears), priority?, note?, done?}` → project |
| DELETE | `/projects/{id}/tasks/{taskId}` | → project |

Actions for Aurora: `projects.list`, `projects.show`, `projects.agenda` (read); `projects.create`, `projects.add_task`,
`projects.complete_task`, `projects.change_task`, `projects.set_status` (sensitive: Aurora asks first, showing old and
new values); `projects.remove_task` (critical). From a document: `documents.propose_tasks` (private proposal, nothing
added) and `documents.add_proposed_tasks` (sensitive). Confirmation texts are shown to the user but no longer written
to the audit log (it records "confirmation asked").

## Piani (4.9.4, module `com.pcc.planning`)

Plans live in the memory folder (`progetti/piani.json`). Same authentication as the rest.

| Call | Body | Result |
|---|---|---|
| `GET /plans` | | `{next, session{blockId,title,minutes,secondsLeft,paused,end,breakSecondsLeft,nextBreak}, canRestore, warnings[], proposal, plans[{id,projectId,title,deadline,done,total,rows,materials,resume}]}` |
| `POST /plans/confirm` | `{id}` | runs the waiting proposal («vai»): `{say, ok}` |
| `POST /plans/cancel` | | drops it |
| `POST /plans/change` | `{action, block, minutes, date}` (done, more_time, less_time, pause, resume, postpone, add, remove, replan, drop) | `{say, ok, proposal}` |
| `POST /plans/start`, `/plans/stop`, `/plans/restore` | `{block, project, minutes}` for start (all optional) | a proposal: nothing happens before `confirm` |

A proposal is `{id, kind, title, subtitle, say, rows[{blockId,day,time,title,done,was,taskId}], materials, leftOut, open, close, keep, confirm}`.
Aurora's chat line carries it as `plan`.

## Notifiche (`/push`, module `com.pcc.reminders`)

Push notifications through Firebase Cloud Messaging of the user's own project. Data-only messages
`{v:"1", e:base64(nonce12 | AES-256-GCM ciphertext | tag16)}`, associated data `pcc-push-v1`, key = 32 bytes generated
by each phone and given only to the PC; plaintext `{kind, title, body, tag, at}`, kind one of `reminder`, `briefing`,
`research`, `question`, `mail`, `calendar`, `fridge`, `test`.

| Method | Path | Notes |
|---|---|---|
| GET | `/push/status` | `{configured, projectId, devices, thisDevice, lastError, lastSent, options, client?:{projectId,appId,apiKey,senderId}}` |
| PUT | `/push/firebase` | `{serviceAccount, googleServices}` (file contents) → status; 400 with an Italian `error` when a file is wrong |
| DELETE | `/push/firebase` | forgets the project and every registered phone |
| PUT | `/push/device` | `{token, key}` (FCM token, base64 32-byte key) for the calling device → status |
| DELETE | `/push/device` | the calling device stops receiving |
| PUT | `/push/options` | `{reminders, briefing, briefingTime, research, questions, mail, calendar, calendarLeadMinutes, fridge, fridgeTime, fridgeDays, quiet, quietFrom, quietTo}` → status |
| POST | `/push/test` | sends a test → status with `sent` |
| GET | `/push/reminders` | `[{id, text, timer, due, when}]` |
| DELETE | `/push/reminders/{id}` | |

Actions for Aurora (no confirmation, they only notify): `reminders.set` (`set_reminder`: text, in_minutes or at),
`reminders.list`, `reminders.cancel`. Revoking a device (`DELETE /devices/{id}`) also unregisters it.

## Circuiti (`/circuits`)

The circuits Aurora designed (action `circuits.design`).

| Method | Path | Result |
|---|---|---|
| GET | `/circuits?q=` | `{items:[{id, name, created, passed, total}]}`, newest first, one per name, filtered by words of the name or of the request; `total` 0 = not simulated |
| POST | `/circuits/{id}/rename` `{name}` | `{id, name}`: the new id; 400, 404 |
| GET | `/circuits/{id}/steps` | `{steps:[{text, title, body, why?}]}`: the trainer's steps; 404 also for circuits saved before their design was kept |
| GET | `/circuits/{id}` | `{id, name, html}`: drawing, simulation outcome, shopping list and steps (no scripts); 404 |

## Lezioni (`/lessons`, module `com.pcc.lessons`)

Lessons written by the local model (action `lessons.create`), one file each.

| Method | Path | |
|---|---|---|
| GET | `/lessons` | `{items:[{id, title, state: preparing\|ready\|failed, error, model, done, total, private, created, cards, questions, score}], due:[{lessonId, lessonTitle, index, question}]}` |
| POST | `/lessons` `{topic, cards?, classmate?, fileId?, image?, file?, name?, cloud?}` | `{id}`; `image`: base64 JPEG up to 700 KB; `file` with `name`: base64 document up to 8 MB; 400, 503 |
| GET | `/lessons/{id}` | the lesson: `cards` (title, points, formula, flow, chart, schematic SVG, sources, steps, speech, mate, reply), `quiz`, `asked`, `warning`, `hasPicture`; 404 |
| GET | `/lessons/{id}/picture` | `{jpeg}`: the photo it explains, base64; 404 |
| POST | `/lessons/{id}/ask` `{card, question}` | `{slide}`: the answer as a new slide; it takes minutes; 400, 503 |
| POST | `/lessons/{id}/quiz` `{answers:[{question, choice}]}` | `{right}`; wrong ones come back for review |
| POST | `/lessons/warm` | does nothing; kept for older apps |
| DELETE | `/lessons/{id}` | 404 |

## Frigo (`/fridge`, module `com.pcc.fridge`)

Expiry dates of the food in the fridge, in Aurora's memory folder (`frigo/frigo.json`). The date is read on the phone
(ML Kit); the PC only keeps the list and looks product names up by barcode on Open Food Facts (only the barcode is sent).
`item = {id, name, expires (yyyy-MM-dd), kind ("scadenza" | "tmc"), barcode?, daysLeft, when}`.

| Method | Path | Notes |
|---|---|---|
| GET | `/fridge` | `{items:[item]}`, the one expiring first at the top |
| POST | `/fridge` | `{name, expires, kind?, barcode?}` → `{items}`; 400 with an Italian `error` |
| PUT | `/fridge/{id}` | `{name?, expires?, kind?}` → `{items}` |
| DELETE | `/fridge/{id}` | → `{items}` ("finito") |
| GET | `/fridge/product/{barcode}` | `{found, barcode, name?, quantity?, source: "lista" | "openfoodfacts"}` |

Actions for Aurora (no confirmation): `fridge.list` (`list_fridge`, within_days?), `fridge.add` (`add_fridge_item`: name,
expires, kind?), `fridge.remove` (`remove_fridge_item`: item, all?). Local fast path: «cosa scade prima?», «ho finito il latte».
Daily push `fridge` at `fridgeTime` for what expires within `fridgeDays` days.

## Smart home (`com.pcc.smarthome`)

Device and account management (control goes through the `smarthome.*` actions). Secrets are write-only: no
response ever contains a password, Tuya local key or cloud secret.

| Method | Path | Body / result |
|---|---|---|
| GET | `/smarthome/devices?state=true` | devices `{id,name,provider,kind,host,room,mac,model,tuyaId,tuyaVersion,hasLocalKey,devType,protocol,buttons:[{name,signal}],state:{online,on,brightness,color,colorTemp,mode,error,capabilities}}` |
| PUT | `/smarthome/devices` | add (no `id`) or edit: `{id?,name,provider:magichome\|tapo\|broadlink\|tuya\|mergbw,kind:light\|plug\|remote,host,room?,mac?,tuyaId?,tuyaVersion?,localKey?,devType?,protocol?}` |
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

## JARVIS (`/jarvis`, same authentication)

Text assistant running on the PC. The AI is remote: by default the official Gemini API through its OpenAI-compatible
endpoint (`https://generativelanguage.googleapis.com/v1beta/openai`) with a Google AI Studio key; any OpenAI-compatible
endpoint works with `provider: "custom"`. Tools are the Action Engine's AI tools (source `ai`: source policy,
confirmations and audit apply). Speech is handled on the phone.

| Method | Path | Description |
|---|---|---|
| GET | `/jarvis/state` | `{state, enabled, configured, model, lines, pendingConfirmations, memory}` |
| POST | `/jarvis/ask` | `{text}` → `{answer, state}` (may chain up to 6 tool rounds) |
| POST | `/jarvis/stop` · `/jarvis/clear` | cancel the request in progress · forget the conversation |
| DELETE | `/jarvis/memory` | forget saved preferences (the memory note «Preferenze operative») |
| POST | `/jarvis/confirm/{id}` | `{approve}` answers a risky action requested by JARVIS |
| GET/PUT | `/jarvis/settings` | `{enabled, provider: gemini\|custom, baseUrl, model, fallbackModels, timeoutSeconds, reasoningEffort, fastModel, localIntents, smartToolSelection, disableThinking}`; PUT also takes `apiKey` / `clearApiKey` (write-only, DPAPI; GET returns only `hasApiKey`). `provider: gemini` always uses the official endpoint |
| POST | `/jarvis/test` | checks endpoint and key: `{ok, models}` or `{ok:false, error}` |
| POST | `/jarvis/tts` | `{text, voice, rate, pitch}` → `{ok, audio}` (MP3 base64, Microsoft neural voice via edge-tts on the PC) or `{ok:false, error}` |
| GET | `/jarvis/diagnostics` · `/jarvis/trace` | measured latencies, request counts, last tool executions |

## Real-time events

`GET /events?hardwareMs=3000&systemMs=15000` (WebSocket, same Bearer header). Messages:

```json
{"event":"hardware","data":{"cpu":{"name":"…","usage":{"value":12.5,"unit":"%","source":"GetSystemTimes"},"temperature":{"value":null,"unit":"°C","unavailable":"…"}},"gpu":{…},"ram":{…}}}
{"event":"system","data":{"machineName":"…","os":"…","uptimeSeconds":123,"disks":[…],"network":[…]}}
{"event":"action","type":"application.launch","status":"succeeded","source":"user","message":"Discord started"}
{"event":"jarvis","type":"state|line|action|confirm|confirm_resolved|cleared|error","data":{…}}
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

## Home e briefing (4.5.0)

| Method | Path | What |
|---|---|---|
| GET | `/google/overview` | Read-only, for the Home widgets, kept 3 minutes: `{connected, events?:[{title,date,time?,end?,place?,details?}], mails?:[{id,from,subject,date,unread,needsReply}], error?}` (today and the next 30 days of the main calendar, at most 40; latest 25 of the inbox without promotions and social) |
| GET | `/google/mail/{id}` | Read-only, one email for the Posta widget: `{from,to,subject,date,body,attachments}` or `{error}`; not marked as read |

Live event `jarvis` / `circuit` `{id}`: Aurora has just made a circuit; the phone opens its preview (`/circuits/{id}`).

Live event `jarvis` / `briefing`, sent just before Aurora says the day's briefing:
`{mode, weather?:{place,now,condition,code,min?,max?,rain?}, events?:[{when,title,place?}], mails?:[{from,subject,needsReply}], tasks?:[string]}`.

