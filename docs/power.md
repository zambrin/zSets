# Session power plan

A profile can ask for its own power plan while the game runs, for example to change the hybrid parking policy. zSets never
edits your plans: it activates a **copy** of the plan you are on, with a few settings changed, and puts your plan back
when the game exits. The decisions are in [ADR-0006](adr/0006-session-scoped-power-plan.md) and
[ADR-0015](adr/0015-session-power-plan-follows-the-game.md).

## Modes

| `power.mode` | What happens | When to use it |
| --- | --- | --- |
| `Coexist` (default) | The power plan is never touched. Windows, power modes and vendor drivers decide | Always on AMD X3D (the `amd3dvcache` driver needs Balanced); whenever unsure |
| `Session` | zSets in control while the game runs: a copy of the active plan with `power.settings` | Testing parking and EPP per game |

```jsonc
"power": {
  "mode": "Session",
  "settings": { "HETEROPOLICY": 4,       // E-cores stay unparked and take DPCs off CPU 0 and the P-cores
                "2a737441-1930-4402-8d77-b2bebba308a3/48e6b7a6-50f5-4782-a5d4-53bb8f07e226": 0 }  // USB selective suspend off
}
```

Each value is written for both AC (plugged in) and DC (battery).

## zSets power plans

[ADR-0020](adr/0020-zsets-power-plans-for-games-and-apps.md), plan [0020](plans/0020-power-plans.md). Settings live
in **zSets power plans** (shipped: `boost`), named by game profiles and Process Sets rules:

```json
{ "schemaVersion": 1, "name": "boost-noidle", "description": "boost, plus idle disable while playing",
  "settings": { "HETEROPOLICY": 4, "2a737441-1930-4402-8d77-b2bebba308a3/48e6b7a6-50f5-4782-a5d4-53bb8f07e226": 0 },
  "experimental": { "IDLEDISABLE": 1 } }
```

Shipped plans are in the repository's `power-plans/` folder; plans of your own are saved by the service in
`%ProgramData%\zSets\power-plans\<name>.json` (shipped names cannot be replaced). `IDLEDISABLE` is allowed only in
`experimental`, and nothing else is.

- **Attached** to a game profile (`"power": {"mode": "Session", "plan": "boost"}`) or a [Process Sets](process-sets.md)
  rule (`"power": "boost"`): active only while that game or app runs. One zSets copy of the user's plan serves everyone;
  on a conflict the Process Sets rule's value wins.
- **Installed in Windows** on request: a real plan "zSets · <name>" the user activates like any other, removed on
  request or when zSets is uninstalled.
- **Imported** from a `.pow` file: Windows imports it under a temporary GUID, zSets reads the settings it knows and
  deletes it again; the user saves the known settings as a zSets plan or installs the whole file.
- **Experimental settings** (today `IDLEDISABLE`) live in a plan's `experimental` block, off unless turned on in that plan.

| Command | What it does |
| --- | --- |
| `zsets power plans` | zSets plans: shipped and saved, who uses each, the copy active now |
| `zsets power show <plan>` | Settings of a plan, what each does and its value in the active plan |
| `zsets power save <plan.json>` | Saves a plan of your own through the service (a plan in use takes its new settings at once) |
| `zsets power delete <plan>` | Deletes a saved plan (refused while a profile or rule names it) |
| `zsets sets add <app> ... --power <plan>` | Attaches a plan to a Process Sets rule |
| `zsets power install <plan> [--force]` | Puts the plan in Windows as "zSets · <plan>"; run again to rewrite it after editing the plan |
| `zsets power uninstall <plan>` | Takes it out of Windows (Balanced is activated first if it was the active plan) |
| `zsets power import <file.pow> [--name <plan>]` | Reads a `.pow` and prints the settings zSets knows, next to Balanced's values |
| `... --save` | Also saves the known settings that differ from Balanced as a zSets plan |
| `... --install-whole` | Installs the whole file in Windows as "zSets · imported <name>" instead |

### Installed in Windows

- The service copies **Balanced** (`PowerDuplicateScheme`) under a new GUID, names it `zSets · <name>` and writes the
  plan's settings for AC and DC. It never activates it. Settings this PC does not have are skipped and logged.
- `service.json` keeps each installed plan: name, GUID, what was written. `zsets power plans` shows them with a state:
  *as installed*, *changed outside zSets* (a value zSets wrote differs now) or *deleted in Windows*.
- Installing again rewrites the same plan in place; a setting the plan no longer has goes back to Balanced's value. A
  plan changed outside zSets is not overwritten unless `--force` is given. A deleted one is created again.
- A saved plan that is installed cannot be deleted; uninstall it first. Uninstalling the active plan switches to
  Balanced first, since Windows refuses to delete the active plan.
- `zsets service uninstall` asks whether to remove installed plans (`--remove-plans` / `--keep-plans` for scripts;
  without a terminal they are kept and listed).
- If the user is on an installed plan when a game or app needs a session plan, the session copy is made from it, like
  from any other plan.

### Importing a `.pow` file

The CLI reads the file and sends its bytes to the service (`importPowerPlan`, at most 512 KB); the service writes them
to a temporary file in `%ProgramData%\zSets`, imports it under a fresh GUID (`PowerImportPowerScheme`, the call behind
`powercfg /import`), reads the settings zSets knows (the aliases plus USB selective suspend, USB 3 link power
management, PCIe ASPM, interrupt steering and the performance check interval), counts the other settings that differ
from Balanced (`PowerEnumerate`), deletes the imported plan and the file. Nothing stays installed or active.

The suggested zSets plan takes the AC value of every known setting that differs from Balanced; `IDLEDISABLE` goes to
`experimental`. A value outside zSets' range means no suggestion. A file Windows refuses is reported with its error.

## Settings

On a hybrid CPU, a setting without a suffix is for efficiency class 0 (E-cores) and the one ending in `1` for class 1
(P-cores). `zsets power` shows the current values, and `missing` for any this Windows does not have.

| Alias | Range | What it does |
| --- | --- | --- |
| `CPMINCORES` / `CPMINCORES1` | 0-100 | Minimum % of class 0 / class 1 cores kept unparked. On the i7-14700K `CPMINCORES` acts on all cores and `CPMINCORES1` has no effect (measured 2026-12-12) |
| `CPMAXCORES` / `CPMAXCORES1` | 0-100 | Maximum % of E / P cores unparked |
| `PERFEPP` / `PERFEPP1` | 0-100 | Energy performance preference of E / P cores (0 = performance) |
| `PERFBOOSTMODE` | 0-6 | Turbo boost mode |
| `PROCTHROTTLEMIN` / `PROCTHROTTLEMIN1` | 0-100 | Minimum processor state % |
| `SCHEDPOLICY` / `SHORTSCHEDPOLICY` | 0-5 | Thread scheduling policy on hybrid CPUs (long / short threads) |
| `HETEROPOLICY` | 0-4 | Heterogeneous policy in effect: how the parking engine picks cores to park. Undocumented; 0 = Windows 11 hybrid default (parks SMT siblings, then E-cores, then P-cores), 4 = Windows 10 default (utilization-based) |

Any other setting can be named as `"<subgroup-guid>/<setting-guid>"`, as `powercfg /query` prints them. Every setting
is read on the copy before it is written: a setting this Windows lacks stops the activation instead of writing a dead
value.

Lab values (i7-14700K, stock Balanced, 2026-10-24): `CPMINCORES1 = 0` (all P-cores may park), `CPMINCORES = 4`,
`PERFEPP = 33`, `PERFBOOSTMODE = 2`, `SCHEDPOLICY = 5`, `HETEROPOLICY = 0`.

Measured on CS2 (2026-12-12, [research note](research/2026-12-12-power-and-isolation-candidates.md)): `HETEROPOLICY`
4 gives about +9% average FPS with the game's CPU Set (+6% without), confirmed over 18 runs; `CPMINCORES1 = 100`
and EPP 0 give nothing measurable. `cs2-game-power` therefore sets `HETEROPOLICY` 4, plus USB selective suspend off (user decision; an active
peripheral is not suspended anyway, so it is a safeguard rather than a measured gain, see the
[power plan tweaks note](research/2026-12-12-power-plan-tweaks.md)). The gain comes from DPCs leaving CPU 0: policy 0 keeps
about 10% DPC time on CPU 0 even with every core unparked, policy 4 runs them on the E-cores.

## Lifecycle

```mermaid
stateDiagram-v2
    [*] --> Waiting: zsets apply (profile with mode Session)
    Waiting --> Active: game appears in the plan<br/>journal entry, copy, settings, activate
    Active --> Waiting: game exits<br/>previous plan back, copy deleted
    Active --> [*]: Enter · Ctrl+C · zsets restore · --duration
    Waiting --> [*]: same
    Active --> Leftover: zsets killed · crash · reboot
    Leftover --> [*]: next zsets apply · zsets restore · next logon (RunOnce)
```

Activating, step by step (each step after the journal entry is undone if a later one fails):

```mermaid
sequenceDiagram
    autonumber
    participant S as PowerSession (Core)
    participant J as Journal (disk)
    participant W as Win32PowerControl
    S->>W: PowerGetActiveScheme
    W-->>S: previous plan
    S->>J: add powerPlan {previous, session GUID chosen now}
    S->>W: PowerDuplicateScheme(previous → session GUID)
    S->>W: PowerWriteFriendlyName "zSets session (profile)"
    loop each setting, AC and DC
        S->>W: read on the copy (must exist), write if different
    end
    S->>W: PowerSetActiveScheme(session)
```

## Restore

```mermaid
flowchart TD
    E[powerPlan entry] --> A{Which plan is active?}
    A -- the zSets copy --> B[Reactivate the previous plan<br/>Balanced if it was deleted]
    A -- the previous plan --> D
    A -- another plan --> K[User switched: keep it]
    B --> D[Delete the copy]
    K --> D
    D -- deleted or already gone --> R[Settled]
    D -- denied / error --> J[Kept in the journal<br/>for an elevated zsets restore]
```

## In the service

In the zSets service ([ADR-0016](adr/0016-windows-service-with-etw-detection.md)) one `PowerCoordinator` runs a single
copy for every game and app that wants a plan (ADR-0020). Each pass it collects the requests, highest priority first:
running apps whose Process Sets rule names a plan (in rule order), then the game session. Per setting the first request
wins and every conflict is logged and shown in `zsets service status`. The copy is created for the first request,
rewritten in place when the requests change (a setting nobody wants any more gets the user's plan's value back), and
removed when none is left, the service is paused or stopped. Its journal is `%ProgramData%\zSets\power.journal.json`,
replayed when the service starts; `zsets service restore` replays it too. While it runs a copy, `zsets apply` refuses.
The service runs as LocalSystem, so it does not use the per-user `RunOnce` net below.

## Safety nets

- `zsets apply` and the service replay a leftover journal when they start.
- While a copy is active, `HKCU\Software\Microsoft\Windows\CurrentVersion\RunOnce` holds `"zsets.exe" restore` (value
  `zSets restore`): the next logon after a reboot or a kill puts the plan back. A clean restore removes it. Windows
  runs it with the usual startup delay (about a minute after logon on the lab machine); a running zsets apply is
  killed at shutdown before it can restore, so this net is what handles a reboot. The installed service does the same
  as soon as it starts.
- `zsets status` and `zsets power` print the active plan and mark a zSets copy with `· created by zSets`.
- By hand: `powercfg /setactive SCHEME_BALANCED`, then `powercfg /delete <guid>` (see
  [reset-system-state.md](runbooks/reset-system-state.md)).

## Rights

Plans are per machine but any user can switch them. If creating or writing the copy is denied, `zsets apply` prints
`power plan not changed: ... access denied: try an elevated terminal` and goes on with the CPU Sets.

## Not covered yet

- The Power plans page in the app (it will use the same pipe methods).

- The Windows 11 power mode slider (an overlay on top of the plan) is left alone; what it does to a copied plan is a lab
  question.
