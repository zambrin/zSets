# Policies and profiles

How zSets decides which process goes on which core. The decisions are in
[ADR-0004](adr/0004-three-policies-game-inverse-combined.md),
[ADR-0011](adr/0011-pure-policy-engine-and-profile-format.md),
[ADR-0012](adr/0012-never-touch-list-and-session-scope.md) and
[ADR-0014](adr/0014-game-process-chain.md); the code is `src/ZSets.Core/Policies`.

## The engine

```mermaid
flowchart LR
    T["CpuTopology<br/>(zsets topology)"] --> E
    P["Profile JSON<br/>profiles/*.json"] --> V[ProfileValidator] --> E
    L["Process list<br/>ID · name · session · parent · created<br/>(no handles)"] --> E
    E["PolicyEngine.Plan<br/>(pure, no Win32)"] --> PL
    PL["PolicyPlan<br/>game cores · background cores<br/>actions · skipped · warnings"]
    PL --> R["zsets plan<br/>(dry run, today)"]
    PL --> A["Applier + undo journal<br/>(milestone 5)"]
```

Inside `Plan`:

```mermaid
flowchart TB
    S[Validate profile] --> G["Select game cores<br/>P-cores (all threads or one per core)<br/>+ first N E-core clusters"]
    G --> Q{Policy steers<br/>background?}
    Q -- "Inverse, Inverse + Game" --> B["Select background cores<br/>cores with no game thread<br/>minus preferred cores<br/>(optionally last N E clusters)"]
    Q -- Game --> CH
    B --> CH["Build the game chain<br/>launcher → game → children<br/>(ADR-0014)"]
    CH --> C[Classify each process]
    C --> W["Warnings<br/>game not running · thread pool (H8)"]
```

Each process goes through the same checks, in this order; the first match decides:

```mermaid
flowchart TB
    P[Process] --> K{PID 0 or 4?}
    K -- yes --> SK[Skip: kernel]
    K -- no --> N{"Built-in never-touch?<br/>(game clients: only outside the chain)"}
    N -- yes --> SN[Skip: never-touch]
    N -- no --> NP{Profile neverTouch?}
    NP -- yes --> SP[Skip: profile never-touch]
    NP -- no --> GQ{"Game executable<br/>or in the game chain?"}
    GQ -- yes --> GS{Policy steers game?}
    GS -- yes --> GA["CPU Set → game cores<br/>(nothing else)"]
    GS -- no --> GN["Skip: game / game chain<br/>(Inverse leaves it free)"]
    GQ -- no --> BQ{Policy steers background?}
    BQ -- no --> BN[Leave alone]
    BQ -- yes --> SE{"Same session as the game,<br/>or includeServices?"}
    SE -- no --> SO[Skip: other session]
    SE -- yes --> LS{"scope Listed and<br/>not listed?"}
    LS -- yes --> SL[Skip: not listed]
    LS -- no --> BA["CPU Set → background cores<br/>+ EcoQoS + priority"]
```

## The game chain

The game is not one process. A store starts it, the store's helpers draw its overlay and talk to it, and the game
starts children of its own. zSets treats all of them as one unit, the **game chain**
([ADR-0014](adr/0014-game-process-chain.md)):

```mermaid
flowchart TB
    EX["explorer.exe<br/>(shell: never in a chain)"] --> ST["steam.exe<br/>launcher: the ceiling"]
    EX --> DC["Discord.exe, chrome.exe …<br/>background"]
    ST --> WH["steamwebhelper.exe ×N<br/>launcher helpers"]
    ST --> OV["gameoverlayui64.exe<br/>(never-touch: overlay)"]
    ST --> G["cs2.exe<br/>game"]
    G --> CH["children of the game"]
    classDef chain fill:#dbeafe,stroke:#1d4ed8
    class ST,WH,G,CH chain
```

1. **Up:** from each game process, follow the parent ID until a known launcher (included) or a shell/session process
   (`explorer`, `sihost`, `userinit`, `winlogon`, `services`, `svchost` …, excluded) or another session. Processes in
   between (bootstrappers) join as ancestors.
2. **Launcher tree:** the launcher's other descendants join (turn off with `chain.includeLauncherTree: false`).
3. **Down:** every descendant of the game joins.
4. A parent counts only if it was created before the child, so a reused process ID is never followed.

Known launchers: `steam`, `EpicGamesLauncher`, `Battle.net`, `EADesktop`, `EALauncher`, `GalaxyClient`,
`UbisoftConnect`, `upc`, `RiotClientServices`, `XboxPcApp`, `GameLaunchHelper`. A profile adds its own in
`chain.launchers`.

| Policy | Game chain | Rest of the game's session |
| --- | --- | --- |
| Game | game cores (CPU Set only) | untouched |
| Inverse | untouched | background cores, EcoQoS, priority |
| Inverse + Game | game cores (CPU Set only) | background cores, EcoQoS, priority |

`zsets plan` prints the chain, for example
`Chain       6 process(es): steam.exe (6200) [launcher] → cs2.exe (7000) · 1 child process(es) · 3 launcher helper(s)`.
While `zsets apply` holds, a process that leaves the chain (Steam after the game exits) gets its old CPU Set back at
the next pass; see [applying.md](applying.md#holding).

## Layouts on the i7-14700K

8 P-cores with SMT (logical 0–15, favored P4 and P5 on logical 8–11) and 12 E-cores in three L2 clusters of four
(logical 16–19, 20–23, 24–27). CPU Set ID = `0x100` + logical index on this machine.

| Profile layout | Game | Background (Inverse) | Left to Windows |
| --- | --- | --- | --- |
| P-cores, all threads (default) | 16 LP on P0–P7 (0–15) | 12 LP on E8–E19 (16–27) | — |
| P-cores, no-SMT (`OneThreadPerCore`) | 8 LP: 0, 2, 4, …, 14 | 12 LP on E8–E19 (16–27) | SMT siblings 1, 3, …, 15 (idle, given to nobody) |
| P + 2 E clusters (`efficiencyClusters: 2`) | 24 LP on P0–P7 + E8–E15 (0–23) | 4 LP on E16–E19 (24–27) | — |
| Background narrowed to 1 cluster (`background.efficiencyClusters: 1`) | as chosen | 4 LP on E16–E19 (24–27) | the other E-cores |

```mermaid
flowchart TB
    subgraph G["Game (or kept free with Inverse) · 16 LP"]
        direction LR
        P0["P0 · 0,1"] ~~~ P1["P1 · 2,3"] ~~~ P2["P2 · 4,5"] ~~~ P3["P3 · 6,7"]
        P4["P4 ★ · 8,9"] ~~~ P5["P5 ★ · 10,11"] ~~~ P6["P6 · 12,13"] ~~~ P7["P7 · 14,15"]
    end
    subgraph B["Background · 12 LP"]
        direction LR
        EA["E-cluster A<br/>E8–E11 · LP 16–19"] ~~~ EB["E-cluster B<br/>E12–E15 · LP 20–23"] ~~~ EC["E-cluster C<br/>E16–E19 · LP 24–27"]
    end
    G ~~~ B
```

Default layout above. ★ marks
the preferred cores, which never get background work in any layout.

### Why the counts matter (H8)

A CPU Set does not change what the game counts: `GetSystemInfo` still reports 28 logical processors and 20 cores. CS2
sizes its pool as physical cores − 1, so with the Game policy on P-cores it runs 19 workers on 16 threads, while its own
"Only P-cores" option runs 7 ([CS2 baseline](research/2026-12-09-cs2-baseline.md)). `zsets plan` prints the counts and a
warning for every plan that steers the game. Whether that costs frames is hypothesis H8, measured in milestone 5.

## Profile format

Schema version 1. Only `name` and `executables` are required; everything else has the default shown.

```jsonc
{
  "schemaVersion": 1,
  "name": "cs2-inverse",                 // unique; shipped profiles match their file name
  "description": "Free text",
  "executables": ["cs2.exe"],           // exact names, case-insensitive, ".exe" optional, no wildcards
  "policy": "Inverse",                  // Game | Inverse | InverseAndGame
  "gameCores": {
    "performanceCores": true,           // all P-cores (needs a hybrid CPU)
    "smt": "AllThreads",                // AllThreads | OneThreadPerCore (no-SMT)
    "efficiencyClusters": 0,            // + first N E-core clusters for the game
    "skipFirstCore": false              // true: leave the core of logical 0 (and its SMT sibling) out
  },
  "background": {                       // used by Inverse and InverseAndGame
    "efficiencyClusters": null,         // null = every core without a game thread; N = last N free E clusters
    "ecoQoS": true,
    "priority": "BelowNormal",          // Unchanged | BelowNormal | Idle
    "scope": "AllOther",                // AllOther | Listed
    "processes": [],                    // names for scope Listed; * wildcards allowed
    "includeServices": false            // also steer session-0 services
  },
  "chain": {                            // the game chain (ADR-0014)
    "enabled": true,                    // false: only the executables above are the game
    "launchers": [],                    // extra launcher names where the walk up stops; * allowed
    "includeLauncherTree": true         // the launcher's helpers (steamwebhelper) join the chain
  },
  "power": {                            // the power plan during the game (ADR-0015, docs/power.md)
    "mode": "Coexist",                  // Coexist: never touched | Session: zSets copy while the game runs
    "plan": "boost",                    // Session: a zSets power plan (docs/power.md#zsets-power-plans), or instead:
    "settings": {}                      // Session only: { "CPMINCORES1": 100 }, alias or subgroup/setting GUIDs
  },
  "neverTouch": []                      // extra protected names; * wildcards allowed
}
```

Rules checked when a profile is read (all problems are reported at once):

- unknown members are errors (a typo such as `polcy` fails);
- `executables` is not empty, has no wildcard and names nothing on a never-touch list;
- the game gets at least one core; `background.efficiencyClusters` is 1 or more when set;
- `scope: Listed` needs `processes`;
- `chain.launchers` has no empty entry, does not match the game's executables and names no shell process;
- `power.plan` and `power.settings` only with `mode: Session`, which needs exactly one of them; settings are known aliases or
  GUID pairs, values in range, no setting twice. The service refuses a profile whose plan does not exist.

Rules checked against the CPU: P-cores need a hybrid CPU; the E-core clusters asked for must exist; something must be
left for the background.

## Shipped profiles

`zsets profiles` lists them; they live in [`profiles/`](../profiles).

| Profile | Policy | Game | Background |
| --- | --- | --- | --- |
| `cs2-inverse` | Inverse | chain untouched (P-cores kept free) | E-cores, EcoQoS, BelowNormal |
| `cs2-game` | Game | chain (Steam, helpers, cs2) on 16 P-core threads | untouched |
| `cs2-game-exe` | Game | only `cs2.exe` on 16 P-core threads (chain off, the pre-ADR-0014 behavior) | untouched |
| `cs2-game-power` | Game | chain on 16 P-core threads; while CS2 runs, the zSets power plan `boost`: `HETEROPOLICY` 4 (about +9% FPS in the lab) and USB selective suspend off | untouched |
| `cs2-game-power-skip0` | Game | as `cs2-game-power`, without logical 0-1 (experiment, -1%) | untouched |
| `cs2-game-power-steer1` | Game | as `cs2-game-power`, plus interrupt steering mode 1 "Any processor" (experiment, -1%) | untouched |
| `cs2-game-power-steer4` | Game | as `cs2-game-power`, plus interrupt steering mode 4 "Lock Interrupt Routing" (experiment, -8%) | untouched |
| `cs2-game-power-hpcpu` | Game | as `cs2-game-power`, plus the High performance processor block (check interval 15 ms, minimum state 100, rocket increase, boost policy 100) (experiment) | untouched |
| `cs2-game-power-links` | Game | as `cs2-game-power`, plus PCIe ASPM, NVMe latency tolerance and USB selective suspend and USB 3 link power management off (experiment, control) | untouched |
| `cs2-game-power-noidle` | Game | as `cs2-game-power`, plus processor idle disable (optional experiment, higher power and heat) | untouched |
| `cs2-game-power-epp0` | Game | chain on 16 P-core threads; session plan with `CPMINCORES1` 100 and EPP 0 (experiment, no gain) | untouched |
| `cs2-game-power-hetero4` | Game | as `cs2-game-power-epp0`, plus `HETEROPOLICY` 4 (experiment, H1) | untouched |
| `cs2-game-nosmt` | Game | chain on 8 P-core threads (one per core) | untouched |
| `cs2-inverse-game` | Inverse + Game | chain on 16 P-core threads | E-cores, EcoQoS, BelowNormal |
| `cs2-isolate` | Inverse + Game | chain on 16 P-core threads; session plan as `cs2-game-power-epp0` (experiment) | E-cores, EcoQoS, BelowNormal, services included |
| `example-p-plus-2e` | Inverse + Game | 24 threads (P + 2 E clusters) | last E cluster |

## Never-touch list

Built in, cannot be shortened by a profile ([ADR-0012](adr/0012-never-touch-list-and-session-scope.md)):

| Category | Processes |
| --- | --- |
| Windows core | `System`, `Idle`, `Secure System`, `Registry`, `Memory Compression`, `smss`, `csrss`, `wininit`, `winlogon`, `services`, `lsass`, `LsaIso`, `svchost`, `fontdrvhost`, `MsMpEng` |
| Audio, compositor, input | `audiodg`, `dwm`, `ctfmon`, `TextInputHost`, `GameInput*`, `nvsphelper64`, `NVIDIA Overlay`, `gameoverlayui*` (Steam overlay), `XboxGameBar*`, `GameBar*` |
| Drivers and peripherals | `WUDFHost`, `NVDisplay.Container`, `atiesrxx`, `atieclxx`, `RtkAudUService64`, `lghub*`, `Razer*`, `Rz*`, `FanControl`, `iCUE*`, `Corsair*`, `SteelSeries*` |
| Game clients | `steam*` (Steam client: games call it synchronously; on E-cores it stalled CS2 frames). Never moved to the background; inside the game chain it may get the game's cores |
| Anti-cheat | `EasyAntiCheat*`, `BEService*`, `EAAntiCheat*`, `vgc`, `vgtray`, `FACEIT*` |
| Measurement | `PresentMon*` |
| zSets | `zsets*` |

## Trying it

```powershell
.\zsets.exe profiles
.\zsets.exe plan cs2-inverse-game              # this machine, live process list
.\zsets.exe plan C:\path\my-profile.json       # your own profile
.\zsets.exe plan cs2-game --from topology.json # another machine's snapshot
```

`zsets plan` changes nothing and opens no process handle.
