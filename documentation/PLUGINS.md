# Creare un plugin

Un plugin importabile è un file JSON `pcc-plugin/1` (schema: `shared/Contracts/declarative-plugin.schema.json`,
esempio: `shared/Models/example-plugin-streaming.json`). Non contiene codice: ogni azione è una sequenza di
azioni esistenti con parametri `{{nome}}`, eseguita dall'Action Engine.

Regole applicate dall'agent:
1. `id` reverse-domain; i tipi delle azioni devono iniziare con l'ultimo segmento dell'id (`com.example.streaming` → `streaming.*`) ed essere dichiarati in `capabilities`.
2. `version` SemVer; un aggiornamento deve avere versione maggiore. I permessi nuovi tornano "in attesa".
3. `compatibility.agentApi` (range, es. `^1.0.0`) e `platforms` vengono verificati.
4. `dependencies` con range di versione: il plugin resta `missingDependency` finché non sono attive.
5. Dopo l'import il plugin è **disabilitato e senza permessi**. L'utente lo abilita e concede i permessi dalla schermata Plugins.
6. Ogni passo può usare solo azioni i cui permessi siano stati concessi **al plugin** (anche se annidate in sequenze).
7. Il rischio di un'azione è il massimo dei suoi passi: se contiene uno spegnimento, chiede conferma.

Installazione: app → Plugins → *Import / update* (oppure `POST /api/v1/plugins/import`).

## Plugin built-in (C#)
Implementare `IPlugin` (o estendere `BuiltinPlugin`) in `windows-agent/src/PcControlCenter.Plugins`, restituire
`IActionHandler` con `ActionTypeDescriptor` e registrarlo in `BuiltinPlugins.Create`. Il manifest viene
derivato dagli handler; i permessi dichiarati vengono concessi alla prima installazione e sono revocabili.
