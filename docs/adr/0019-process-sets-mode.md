# 0019. Add Process Sets: CPU Sets for any app and its children, without a profile

- **Status:** Proposed
- **Date:** 2026-12-13

## Context

Everything zSets does today hangs off a game profile: detect the game, build its chain (ADR-0014), apply a policy and
run the session power plan (ADR-0015) until the game exits. That is the right tool for games, and too heavy for a
common, simpler wish: "run OBS on the efficiency cores, always", without writing a profile, without a power plan and
without a game running.

Facts that shape the answer:

- Default CPU Sets are not inherited by child processes (H3, #8), so an app such as OBS, a browser or Discord, which
  starts helpers, has to be followed the same way the game chain is.
- The service already watches process starts through ETW (ADR-0016) and keeps a write-ahead undo journal (ADR-0013).
- A game session restores *everything* in its journal when the game exits. A rule that should outlive games must not
  live in that journal.
- Windows has its own **Game Mode**, and the app's PC check shows it. Calling the zSets feature "Game Mode" too would
  make "Game Mode: On" ambiguous.

## Decision

### Two modes, two names

| Mode | What it is | Lives |
| --- | --- | --- |
| **Game Sessions** (the current feature) | A profile per game: game chain, policy (Game, Inverse, both), optional session power plan. Starts when the game starts and is undone when it exits | Profiles, `zsets service use`, journal `journal.json` |
| **Process Sets** (new) | A rule per app: image name and target cores, nothing else. Applied whenever the app runs, undone when the rule goes away | Rules in `service.json`, journal `process-sets.journal.json` |

"Game Mode" is kept for the Windows feature only, in the app and in the docs.

### A rule is three things

```json
{ "app": "obs64", "cores": "efficiency", "children": true }
```

- `app`: image name without `.exe`, the same pattern rules as `executables` in profiles (a trailing `*` is allowed).
  An optional `path` narrows it to one install.
- `cores`: `efficiency` (every E-core), `performance` (every P-core thread) or a custom layout in profile terms
  (`{"smt": "OnePerCore", "efficiencyClusters": [3]}` style). A rule that does not fit the CPU (for example
  `efficiency` on a CPU without E-cores) is stored but marked *does not fit* and never applied.
- `children`: on by default. Every descendant of a matched process gets the same CPU Set, found with the *down* walk
  of the game chain (`GameChain` descendants, same PID-reuse guard). There is no walk up: an app started from Explorer
  has no launcher, and walking up would pull in the shell.

A rule only ever sets the **default CPU Set**: no EcoQoS, no priority, no power setting. It is the lightest thing zSets
can do and is undone the same way as every other CPU Set (ADR-0013: restore only if the value is still ours).

### Where rules run

- The **service** owns the rules (`processSets` in `service.json`) and applies them all the time, reacting to the same
  ETW process events as Game Sessions. A `ProcessSetController` in Core sits next to `AutoApplyController`; both see
  the same process snapshot on every evaluation.
- Rules apply only to processes in an interactive user session (not session 0), so a signed-in user cannot use a rule
  to steer services or another user's processes.
- The built-in never-touch list wins over every rule (`audiodg`, `dwm`, `csrss`, drivers' helpers...). A rule whose
  `app` is on the list is refused when it is added.
- Process Sets have their own journal, `%ProgramData%\zSets\process-sets.journal.json`, so the end of a game session
  never undoes them. Removing or disabling a rule restores its entries. Service pause, service stop and uninstall
  restore both journals; a leftover journal is replayed at start like the game one.

### When a game session is active

The game session wins inside its chain, and the user's rule wins outside it:

| Process | During a game session | After the game exits |
| --- | --- | --- |
| In the game chain and matched by a rule | Rule's entry is released first, then the game's cores are applied | Game entry restored, rule applied again on the next evaluation |
| Matched by a rule, not in the chain | Rule's cores. The Inverse policy treats it as *leave alone* (like the profile's `neverTouch`) | Rule's cores |
| Not matched by any rule | As today | As today |

Order on every evaluation: (1) build the game chain, (2) match rules, (3) plan the game session with the matched
processes outside the chain added to its leave-alone set, (4) apply Process Sets to the matched processes outside the
chain. Both controllers write their own journals, so each restore stays independent.

A rule may point an app at cores the game also uses (for example `performance` during the Game policy). That is
allowed, since CPU Sets are soft and the user asked for it, but the plan report and the app show a warning: "OBS
shares cores with your game".

A rule for an image that is also a game in an enabled profile is refused, so a game has one owner.

### CLI

All through the service pipe; `add`, `remove`, `enable` and `disable` work from a normal terminal, like
`zsets service use`.

| Command | What it does |
| --- | --- |
| `zsets sets` / `zsets sets list` | Rules, whether each fits this CPU, matched processes now and their cores |
| `zsets sets add <app> --cores efficiency\|performance\|<layout.json> [--no-children] [--path <exe>]` | Adds or replaces the rule for `<app>` and applies it now |
| `zsets sets remove <app>` | Restores the app's processes and deletes the rule |
| `zsets sets disable <app>` / `enable <app>` | Keeps the rule, restores or applies again |
| `zsets sets plan [<app>]` | Dry run against the running processes: what would change, warnings, conflicts with a game session |

`zsets apply` (the hold mode for game profiles) keeps its rule from ADR-0016: it refuses while the service has
anything applied, Process Sets included.

### Pipe

New methods, additive to protocol v2 (ADR-0017): `listProcessSets`, `setProcessSet {rule}`, `removeProcessSet
{app}`, `enableProcessSet {app, enabled}`, `planProcessSet {rule}`, plus `listRunningApps` (image name, path, session,
whether a rule or the never-touch list covers it; icons are read by the app itself from the path). Status gains
`processSets: {rules, appliedProcesses, journalEntries}`. Every change is written to the service log with the caller's
SID.

## Consequences

- "Run this app on these cores" becomes a two-click action with no profile and no power plan, and it survives reboots
  because the service applies it at every start of the app.
- The service now changes processes while no game runs. The Activity page and `zsets service status` must show
  Process Sets as clearly as game sessions, so nothing looks like it happens "by itself".
- Two journals instead of one: restore code, `zsets restore` and diagnostics read both.
- The Inverse policy gets one more source of leave-alone processes; its plan report must say why a process was left
  alone ("Process Sets rule").
- On AMD multi-CCD (later), `efficiency` and `performance` will need CCD-shaped targets (cache die, frequency die);
  the rule format leaves room for that through the custom layout.

## Alternatives considered

- **A tiny generated profile per app.** Reuses the engine as is, but profiles mean a game session: one active at a
  time, power plan, restore when "the game" exits. Running OBS as a "game" would block real games.
- **One journal with an owner field per entry.** Works, but every restore path (session end, logon safety net,
  `zsets restore`) would have to filter by owner; a second file keeps the existing code untouched.
- **EcoQoS for apps sent to E-cores (Task Manager's Efficiency mode).** Lowers clocks too, which hurts encoders such
  as OBS; Windows already offers it in Task Manager. Can come back later as an opt-in switch.
- **Affinity.** Hard and inherited by children, but ADR-0003 holds: CPU Sets only.
- **Run rules only while a game runs.** Simpler, but misses the stated use: OBS on E-cores whether a game runs or not.
