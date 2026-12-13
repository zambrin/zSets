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

Accepted in [ADR-0020](adr/0020-zsets-power-plans-for-games-and-apps.md), not built yet. The settings move out of game
profiles into **zSets power plans** (shipped: `boost`), managed on their own page and with their own commands:

- **Attached** to a game profile (`"power": {"mode": "Session", "plan": "boost"}`) or a [Process Sets](process-sets.md)
  rule (`"power": "boost"`): active only while that game or app runs. One zSets copy of the user's plan serves everyone;
  on a conflict the Process Sets rule's value wins.
- **Installed in Windows** on request: a real plan "zSets · <name>" the user activates like any other, removed on
  request or when zSets is uninstalled.
- **Imported** from a `.pow` file: Windows imports it under a temporary GUID, zSets reads the settings it knows and
  deletes it again; the user saves the known settings as a zSets plan or installs the whole file.
- **Experimental settings** (today `IDLEDISABLE`) live in a plan's `experimental` block, off unless turned on in that plan.

| Command (planned) | What it does |
| --- | --- |
| `zsets power plans` | zSets plans: shipped and saved, where each is attached, installed or not |
| `zsets power show <plan>` | Settings of a plan with their meaning |
| `zsets power import <file.pow> [--name <plan>] [--install-whole]` | Reads a `.pow` and prints the settings zSets knows; `--name` saves them as a zSets plan, `--install-whole` installs the file as it is |
| `zsets power install <plan>` / `uninstall <plan>` | Puts the plan in Windows as "zSets · <plan>" / takes it out |
| `zsets power delete <plan>` | Deletes a saved plan (refused while attached or installed) |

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

The zSets service ([ADR-0016](adr/0016-windows-service-with-etw-detection.md)) drives the same `PowerSession`: the plan
comes on when the service starts a session for a game and goes away when the game exits, the profile is disabled, the
service is paused or stopped. A journal left by a killed service is replayed when it starts (`Recover`). The service
runs as LocalSystem, so it does not use the per-user `RunOnce` net below.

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

- The Windows 11 power mode slider (an overlay on top of the plan) is left alone; what it does to a copied plan is a lab
  question.
