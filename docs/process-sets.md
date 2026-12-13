# Process Sets

**Status:** accepted ([ADR-0019](adr/0019-process-sets-mode.md)); being implemented.

Process Sets keep an app and the processes it starts on the cores you choose, all the time, with no profile and no
power plan. Example: OBS on the efficiency cores, so encoding never competes with the game for performance cores.

zSets has two modes:

| | Game Sessions | Process Sets |
| --- | --- | --- |
| For | Games | Any app (OBS, browser, Discord, a compiler...) |
| Set up with | A profile per game ([policies.md](policies.md)) | A rule: app name + cores |
| Applies | While the game runs | Whenever the app runs |
| Changes | CPU Sets, EcoQoS and priority of background apps, optional zSets power plan | Default CPU Set, optional zSets power plan |
| Process tree | Up to the launcher, the launcher's helpers, and down ([ADR-0014](adr/0014-game-process-chain.md)) | Down only (the app and its children) |
| Undo | When the game exits | When the rule is removed or disabled, the service pauses or stops |

"Game Mode" in the zSets app and docs always means the Windows feature.

## Rules

Rules live in `%ProgramData%\zSets\service.json`, next to the enabled game profiles:

```json
{
  "schemaVersion": 2,
  "profiles": ["cs2-game-power"],
  "paused": false,
  "processSets": [
    { "app": "obs64", "cores": "efficiency", "children": true, "enabled": true },
    { "app": "chrome", "cores": { "performanceCores": false, "efficiencyClusters": 1 }, "children": false, "enabled": true }
  ]
}
```

| Field | Meaning |
| --- | --- |
| `app` | Image name without `.exe`; a trailing `*` matches a prefix. Same rules as a profile's `executables` |
| `cores` | `efficiency`: every E-core. `performance`: every P-core thread. Or a layout object, the same as a profile's `game` cores: `performanceCores`, `smt` (`allThreads` or `oneThreadPerCore`), `efficiencyClusters` (the first N E-core clusters), `skipFirstCore` |
| `children` | Also steer every process the app starts (default `true`) |
| `power` | Optional zSets power plan to run while the app runs (`"boost"`), see [power.md](power.md#zsets-power-plans). On a setting the game's plan also sets, the rule's value wins |
| `enabled` | `false` keeps the rule but does not apply it |

A rule is refused when its app is on the built-in never-touch list or is a game of an enabled profile. A rule that
does not fit the CPU (no E-cores, cluster that does not exist) is kept and shown as *does not fit*. Matching by full
path (one install only) is planned for later; today a rule matches every process with that image name.

`service.json` schema 1 files (no `processSets`) still load and are saved as schema 2.

## How it runs

```mermaid
flowchart TD
    E[ETW process start / stop] --> S[Process snapshot]
    S --> M[Match Process Sets rules<br/>app + children, user sessions only]
    M --> G[Build game chain and plan the game session<br/>every matched process = leave alone]
    M --> P[Apply each rule's CPU Set]
    G --> J1[(journal.json)]
    P --> J2[(process-sets.journal.json)]
```

- The service evaluates on every ETW event batch, the same 250 ms window as Game Sessions ([service.md](service.md)).
- The first rule that matches a process owns it. A child walk stops at a game process of an enabled profile, so a rule
  on a launcher never takes the game.
- Changing the rules restores everything the rules applied, then applies the new rules on the next pass.
- Entries of processes that exited are dropped from the journal on each pass, so it does not grow.
- A process that matches no rule any more (rule removed or disabled) is restored, only if its CPU Set is still the
  one zSets set ([applying.md](applying.md)).

### Next to a game session

The rule always wins ([ADR-0019](adr/0019-process-sets-mode.md#when-a-game-session-is-active)).

| Process | During a game session | After |
| --- | --- | --- |
| Matched by a rule (inside or outside the game chain) | Rule's cores; the game session leaves it alone | Rule's cores |
| The game's own exe | Cannot have a rule | |
| No rule | As in Game Sessions | Untouched |

Example: OBS on performance cores, CS2 on `cs2-inverse-game` (game on P, background to E). OBS stays on the
performance cores, next to the game, and zSets warns: "OBS shares cores with your game".

## Commands

| Command | What it does |
| --- | --- |
| `zsets sets` | Same as `zsets sets list` |
| `zsets sets list` | Rules, fit on this CPU, processes they cover now and their cores |
| `zsets sets add <app> [--cores efficiency\|e\|performance\|p\|<layout.json>] [--no-children] [--disabled] [--power <plan>]` | Adds or replaces a rule and applies it now. Default cores: `efficiency` |
| `zsets sets remove <app>` | Restores the app's processes and deletes the rule |
| `zsets sets disable <app>` / `zsets sets enable <app>` | Restores and keeps the rule / applies it again |
| `zsets sets plan <app> [--cores ...] [--no-children]` | Dry run: processes the rule would cover now, its cores and warnings |

They talk to the service over its pipe and work from a normal terminal. Example:

```text
> zsets sets add obs64 --cores efficiency
obs64 -> efficiency (12 logical processors), children on
  obs64.exe (12044)
  obs-browser-page.exe (12210)
  obs-browser-page.exe (12236)
```

## Pipe methods

Additive to the service protocol ([service.md](service.md#pipe-protocol)). Every method returns the status, which gains a
`processSets` object: `rules` (each with `rule`, `fits`, `problem`, `logicalProcessors`, `cpuSetIds`, `processes`,
`warnings`) and `journalEntries`.

| Method | Params | Result |
| --- | --- | --- |
| `getStatus` | none | the status with `processSets` |
| `setProcessSet` | `{"rule": {...}}` | status; `-32000` when refused (never-touch, game of an enabled profile, invalid) |
| `removeProcessSet` | `{"app": "obs64"}` | status |
| `enableProcessSet` | `{"app": "obs64", "enabled": false}` | status |
| `planProcessSet` | `{"rule": {...}}` | status with `preview` (the rule's status against a fresh snapshot); changes nothing |

`listRunningApps` (for the app's picker) comes with the WinUI app.

## Safety

- Only the default CPU Set changes. No EcoQoS or priority, no handles beyond
  `PROCESS_SET_LIMITED_INFORMATION` ([ADR-0005](adr/0005-non-invasive-by-design.md)).
- Only processes in a signed-in user's session; services in session 0 are never steered.
- The never-touch list always wins.
- Its own write-ahead journal, replayed at service start after a crash, and restored by `zsets service stop`,
  `pause` and `uninstall`.
- Every rule change and every apply or restore is logged in the service log.
