# The zSets service

The service applies a profile by itself when its game starts and undoes everything when the game exits. It is the
same `zsets.exe`, registered as the Windows service `zSets` ([ADR-0016](adr/0016-windows-service-with-etw-detection.md)).

## Commands

All of them are `zsets service <command>`. `install`, `uninstall`, `start`, `stop` and `restore` need an elevated
terminal; `status`, `use`, `pause` and `resume` work from a normal one (they talk to the service over its pipe).

| Command | What it does |
| --- | --- |
| `install [<profile>...]` | Copies this `zsets.exe` to `C:\Program Files\zSets`, registers and starts the service, and enables the given profiles. Run it again from a newer build to update |
| `uninstall [--remove-plans \| --keep-plans]` | Stops the service (restoring everything) and removes it. Asks whether to remove the zSets power plans installed in Windows ([power.md](power.md#installed-in-windows)). Settings and logs stay in `%ProgramData%\zSets` |
| `start` / `stop` | Starts or stops the service. Stopping restores everything it applied |
| `status` | Service state, detection (`etw` or `polling`), enabled profiles, and the applied profile with its game processes |
| `use <profile>...` | Enables these profiles in priority order (the first one whose game runs wins). `use --none` disables all |
| `pause` / `resume` | Restores now and stops applying / applies again. A pause survives a restart |
| `restore` | Undoes the service journals (game session, Process Sets and power plan) by hand, while the service is stopped |

Profiles are given by name: a shipped profile (`zsets profiles`) or a file an administrator copied to
`%ProgramData%\zSets\profiles\<name>.json`. Paths are not accepted, so nobody can point the LocalSystem service at a
file of their choosing.

## How it works

```mermaid
sequenceDiagram
    autonumber
    participant ETW as ETW (Kernel-Process)
    participant Svc as zSets service
    participant Ctl as AutoApplyController (Core)
    participant J as Journal (%ProgramData%)
    participant W as Win32ProcessControl

    Note over Svc: start: replay a leftover journal, then start the ETW session
    ETW->>Svc: ProcessStart (pid)
    Svc->>Svc: wait 250 ms for more events
    Svc->>Ctl: Evaluate(process snapshot)
    Ctl->>Ctl: first enabled profile whose game runs in a user session
    Ctl->>J: start session
    Ctl->>W: release + apply (game chain on its cores, background off them)
    ETW->>Svc: more starts (new background processes)
    Svc->>Ctl: Evaluate → apply to the new ones only
    ETW->>Svc: ProcessStop (game)
    Svc->>Ctl: Evaluate → no game process left
    Ctl->>W: restore every entry, newest first
    Ctl->>J: delete
```

```mermaid
stateDiagram-v2
    [*] --> Recovering: service starts
    Recovering --> Idle: leftover journal restored
    Idle --> Active: game of an enabled profile starts
    Active --> Active: processes start or stop (release + apply)
    Active --> Idle: last game process exits (restore)
    Active --> Paused: pause (restore)
    Idle --> Paused: pause
    Paused --> Idle: resume
    Active --> [*]: service stops (restore)
```

- **Detection:** a real-time ETW session named `zSets-ProcessWatch` (`logman query -ets` lists it) on the
  `Microsoft-Windows-Kernel-Process` provider. Events arrive within about a second. If the session cannot start, the
  service polls every 2 seconds instead and `status` shows `polling`.
- **Which session:** games run in a user session; a process in session 0 (a service) never starts a profile. The
  Inverse policy steers only the game's session (ADR-0012).
- **Next to `zsets apply`:** while the service has a profile applied, `zsets apply` refuses to start (pause the
  service first). While a `zsets apply` holds a session, the service leaves that session alone.
- **Privileges:** the service keeps only `SeChangeNotifyPrivilege` and `SeCreateGlobalPrivilege`. It has no debug
  privilege, so a process that denies an elevated administrator denies the service too (ADR-0005).

## Files

| Path | What |
| --- | --- |
| `C:\Program Files\zSets\zsets.exe` | The installed copy the service runs |
| `%ProgramData%\zSets\service.json` | Enabled profiles, the pause flag, Process Sets rules and power plans installed in Windows (schema 3; schemas 1 and 2 still load) |
| `%ProgramData%\zSets\journal.json` | Undo journal of the running session (gone when nothing is applied) |
| `%ProgramData%\zSets\process-sets.journal.json` | Undo journal of Process Sets rules ([process-sets.md](process-sets.md)) |
| `%ProgramData%\zSets\power.journal.json` | Undo journal of the shared session power plan ([power.md](power.md#in-the-service)) |
| `%ProgramData%\zSets\power-plans\` | zSets power plans saved with `zsets power save` |
| `%ProgramData%\zSets\logs\service-<date>.log` | What the service applied and restored, line by line |
| `%ProgramData%\zSets\profiles\` | Profiles saved from the app (`saveProfile`) or by an administrator |
| `%ProgramData%\zSets\activity.jsonl` | The app's Activity: one event per line, the newest 2 000 kept |

The Windows event log (Application, source `zSets`) gets one line per session start and end.

## Pipe protocol

`\\.\pipe\zSets`, JSON-RPC 2.0, one UTF-8 JSON message per line. Every method returns the status:

```json
{"jsonrpc":"2.0","id":1,"method":"setProfiles","params":{"profiles":["cs2-game"]}}
{"jsonrpc":"2.0","id":1,"result":{"version":"0.1.0","state":"Idle","profiles":["cs2-game"],"activeProfile":null,"gameProcesses":[],"activeSinceUtc":null,"journalEntries":0,"detection":"etw"}}
```

| Method | Params | Errors |
| --- | --- | --- |
| `getStatus` | none | |
| `setProfiles` | `{"profiles": [names]}` | `-32000` unknown profile or one that does not fit this CPU |
| `pause` | none | |
| `resume` | none | |
| `setProcessSet`, `removeProcessSet`, `enableProcessSet`, `planProcessSet` | see [process-sets.md](process-sets.md#pipe-methods) | `-32000` refused rule, `-32602` missing parameters |
| `savePowerPlan` | `{"plan": {...}}` (a zSets power plan) | `-32000` invalid plan or shipped name |
| `deletePowerPlan` | `{"name": "mine"}` | `-32000` shipped, missing, installed in Windows, or named by a profile or rule |
| `installPowerPlan` | `{"name": "boost", "force": false}` | `-32000` unknown plan, Windows refused, or changed outside zSets without `force` |
| `uninstallPowerPlan` | `{"name": "boost"}` | `-32000` not installed, or Windows refused |
| `importPowerPlan` | `{"data": "<base64 of the .pow>", "name": "guide", "installWhole": false}` | `-32000` file over 512 KB, bad name, or Windows refused the file |

The status also carries `power` (the copy's name, owners, merged settings, conflicts, problem), `powerPlans`
(every plan, shipped or not, and who uses it), `installedPowerPlans` (name, Windows name, GUID, state, imported,
active) and, after `importPowerPlan` only, `import` (the file's plan name, known settings with Balanced's values, how
many other settings differ, and the suggested plan). A request line may be up to 1 MiB.

### Protocol v2 (the app, ADR-0017)

v2 methods return their own result instead of the status. `ZSets.Client` wraps all of them for the app.

| Method | Params | Result | Errors |
| --- | --- | --- | --- |
| `hello` | `{"client": "zSets app", "protocol": 2}` | `{serviceVersion, protocol, capabilities}` | |
| `subscribe` | none | the status, then one `event` notification per change on the same connection | |
| `getTopology` | none | the topology snapshot, as `zsets topology --json` | |
| `listProfiles` | none | `[{name, source, description, executables, enabled, fits, problem}]`, saved first | |
| `getProfile` | `{"name": "cs2-game"}` | the profile | `-32000` unknown |
| `planProfile` | `{"profile": {...}}` | `{text, processes, gameCpuSetIds, backgroundCpuSetIds}` (dry run) | `-32000` invalid or does not fit |
| `saveProfile` | `{"profile": {...}}` | the profile list | `-32000` see below |
| `deleteProfile` | `{"name": "mine"}` | the profile list | `-32000` shipped, enabled or missing |
| `restoreNow` | none | the status | |
| `getActivity` | `{"since": 0}` | `{events: [{seq, kind, at, profile, message}]}`, at most 500 after `since` | |
| `exportDiagnostics` | none | `{fileName, data}` (zip bytes, base64) | |

A notification looks like `{"jsonrpc":"2.0","method":"event","params":{"event":{...},"status":{...}}}`. Event kinds:
`applied`, `restored`, `paused`, `resumed`, `profilesChanged`, `profileSaved`, `profileDeleted`,
`processSetsChanged`, `powerPlansChanged`, `problem`. A subscriber that falls 64 events behind is dropped and reconnects.

`saveProfile` is the only way a signed-in user's profile reaches the LocalSystem service, so it refuses: names other
than letters, digits, `-` and `_`; shipped names; anything `ProfileValidator` refuses (never-touch executables
included); power settings outside the known list, and experimental ones (Disable idle lives only inside a power plan);
power plans that do not exist; files over 64 KB. Each save and delete is logged with the caller's account.

Only SYSTEM, Administrators and users signed in at the PC (INTERACTIVE) may connect; network clients are denied.
