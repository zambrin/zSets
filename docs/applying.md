# Applying profiles

`zsets apply` turns a [plan](policies.md) into real changes, records each one in an undo journal first, and puts
everything back when you stop it. The design is in [ADR-0013](adr/0013-write-ahead-undo-journal-and-hold-mode.md); the
safety rules it follows are in [ADR-0005](adr/0005-non-invasive-by-design.md).

## Commands

| Command | What it does | Changes the system |
| --- | --- | --- |
| `zsets apply <profile>` | Applies the profile and holds it. Press Enter or Ctrl+C (or close the window) to restore | Yes |
| `zsets apply <profile> --dry-run` | Prints the plan, like `zsets plan` | No |
| `zsets apply <profile> --duration 120` | Holds for 120 seconds, then restores (scripted benchmark runs) | Yes |
| `zsets apply <profile> --detach` | Applies once and exits; changes stay until `zsets restore` | Yes |
| `zsets restore` | Stops a holding `zsets apply` (it restores on its way out), then undoes whatever is left in the journal | Puts values back |
| `zsets status` | Shows whether `zsets apply` is running and what the journal would undo | No |
| `zsets power [<profile>]` | Shows the active power plan and the processor settings zSets knows; with a profile, what its session plan would change ([power.md](power.md)) | No |
| `zsets diag [--out file.zip]` | Writes a zip with version, topology, PC check, journal, recent logs, process names and the plan of each shipped profile | No |
| `zsets check` | The app's PC check as text: Windows and hardware settings that matter for games, each Good, Worth a look or Info ([ui-design.md](ui-design.md#pc-check)) | No |

`<profile>` is a shipped profile name (`zsets profiles`) or a path to a profile `.json`. `--profile <name>` also works.
`--interval <s>` sets how often a holding `zsets apply` looks for new processes (default 2 s).

Exit codes: `0` success, `1` error, `2` bad command line, `3` some changes could not be undone and stay in the journal.

Run zsets from a normal terminal. Processes that run elevated (as administrator) deny a normal user; they are skipped
and reported as `access denied`. Running zsets elevated reaches them too, but never protected processes: zSets does
not enable any privilege to get around a denial.

## What gets changed

| Side | Change | Win32 call | Handle rights |
| --- | --- | --- | --- |
| Game | Default CPU Set | `SetProcessDefaultCpuSets` | `QUERY_LIMITED` + `SET_LIMITED` |
| Background | Default CPU Set | `SetProcessDefaultCpuSets` | `QUERY_LIMITED` + `SET_LIMITED` |
| Background | EcoQoS on (other throttling bits kept) | `SetProcessInformation(ProcessPowerThrottling)` | `QUERY_LIMITED` + `SET_LIMITED` |
| Background | Priority class lowered, never raised | `SetPriorityClass` | `QUERY_LIMITED` + `SET_INFORMATION` |
| System | Session power plan while the game runs (profiles with `power.mode: Session` only) | `PowerDuplicateScheme`, `PowerSetActiveScheme` | none (per-user plans) |

The game only ever gets its CPU Set. Every call reads the current value first, checks the process's creation time (so a
reused process ID is never touched) and closes the handle before returning. A process is opened once per session:
while it keeps running, later passes skip it.

A process started while the session runs, by a parent that zSets lowered, gets that lowered class from Windows (a
child inherits Idle or BelowNormal; any other parent class gives Normal). zSets records such a process's priority in the
journal with the class it would have had (`"inherited": true`), without changing it, so the restore puts it back like
any other change. It counts as inherited when it holds the class zSets sets and either its parent has a priority entry
from before the child started, or it started during the session from a parent that already exited (launchers and
brokers often start a program and quit, as when Windows Terminal opens from the lowered Explorer). Processes are handled
oldest first so a chain started in one burst is traced parent to child. A child that changed its own class, was started
before the parent was lowered, or whose running parent zSets did not lower is left alone. A process already lowered
before the session started (for example by an older build) cannot be told apart and stays as it is until it closes.

Task Manager's "Efficiency mode" leaf shows only for EcoQoS **and** the Idle class, which is what Task Manager sets
itself. The Inverse default (EcoQoS + BelowNormal) does not show the leaf even though EcoQoS is on; read the state with
`GetProcessInformation(ProcessPowerThrottling)` or the journal instead.

## One action, step by step

```mermaid
sequenceDiagram
    autonumber
    participant A as Applier (Core)
    participant J as Journal (disk)
    participant W as Win32ProcessControl
    participant P as Process

    A->>W: Identify(pid)
    W->>P: OpenProcess(QUERY_LIMITED) · GetProcessTimes · close
    W-->>A: key = pid + creation time
    A->>W: Get current value (key)
    W-->>A: previous value
    alt already in the wanted state
        A-->>A: AlreadySet, nothing recorded
    else
        A->>J: add entry {previous, applied} · flush · rename
        A->>W: Set new value (key)
        W->>P: OpenProcess(minimal rights) · check creation time · set · close
        alt change failed
            A->>J: remove entry
        end
    end
```

## Restore

Restore walks the journal from the newest entry to the oldest. For each entry:

```mermaid
flowchart TD
    E[Journal entry] --> Same{Same process?<br/>pid + creation time}
    Same -- no / exited --> X[Settled: process exited]
    Same -- yes --> Ours{Still holds the value<br/>zSets set?}
    Ours -- no --> O[Settled: changed by something else,<br/>left alone]
    Ours -- yes --> Put[Put the previous value back]
    Put -- ok --> R[Settled: restored]
    Put -- denied / error --> K[Kept in the journal<br/>for a later zsets restore]
```

A `powerPlan` entry follows its own rules ([power.md](power.md#restore)): reactivate the previous plan if the zSets
copy is still active, then delete the copy.

When every entry is settled the journal file is deleted. A CPU Set or EcoQoS change dies with its process anyway; the
journal matters for background apps that keep running.

## Holding

```mermaid
stateDiagram-v2
    [*] --> Applying: zsets apply
    Applying --> Holding: first pass done
    Holding --> Applying: every 2 s (release what left its side, then new processes)
    Holding --> Restoring: Enter · Ctrl+C · zsets restore · --duration elapsed
    Holding --> Restoring: window closed · log off · shutdown (restored inside the handler)
    Restoring --> [*]: journal deleted (exit 0) or entries left (exit 3)
```

While holding, a game that starts later or restarts gets its CPU Set as soon as it appears, and so do new members of
its chain ([ADR-0014](adr/0014-game-process-chain.md)). With the Inverse policy, new background apps in the game's
session are moved too.

Each pass also switches the session power plan on when the game is in the plan and off when it leaves, for profiles
that ask for one ([power.md](power.md)). A leftover journal from a killed or crashed run is replayed when `zsets apply`
starts.

Each pass first **releases** changes that no longer fit: a running process whose journal entries are for a side the new
plan no longer gives it. Steam leaves the chain when the game exits, so its CPU Set goes back at once, while Steam keeps
running and `zsets apply` keeps holding. A process moved to the background that then joins the chain gets its CPU
Set, EcoQoS and priority back the same way. Releases follow the restore rules above (same process, value still ours)
and print as `released (left the game chain or changed side)`.

## Files

Everything lives in `%LOCALAPPDATA%\zSets` (or the folder named by the `ZSETS_HOME` environment variable):

| File | Content |
| --- | --- |
| `journal.json` | Undo journal; exists only while changes are active |
| `logs\zsets-yyyyMMdd.log` | One line per action and restore result, UTC timestamps |

Journal example:

```json
{
  "schemaVersion": 1,
  "profile": "cs2-inverse",
  "startedAtUtc": "2026-12-09T20:00:00+00:00",
  "ownerProcessId": 4242,
  "entries": [
    {
      "kind": "cpuSets",
      "previous": [],
      "applied": [ 288, 289, 290, 291 ],
      "processId": 6100,
      "creationTime": 134096112000000000,
      "processName": "chrome",
      "side": "Background",
      "recordedAtUtc": "2026-12-09T20:00:01+00:00"
    },
    {
      "kind": "priority",
      "previous": "Normal",
      "applied": "BelowNormal",
      "processId": 6100,
      "creationTime": 134096112000000000,
      "processName": "chrome",
      "side": "Background",
      "recordedAtUtc": "2026-12-09T20:00:01+00:00"
    }
  ]
}
```

If something still looks changed after zSets ran, see [reset-system-state.md](runbooks/reset-system-state.md).
