# Policies and profiles

How zSets decides which process goes on which core. The decisions are in
[ADR-0004](adr/0004-three-policies-game-inverse-combined.md),
[ADR-0011](adr/0011-pure-policy-engine-and-profile-format.md) and
[ADR-0012](adr/0012-never-touch-list-and-session-scope.md); the code is `src/ZSets.Core/Policies`.

## The engine

```mermaid
flowchart LR
    T["CpuTopology<br/>(zsets topology)"] --> E
    P["Profile JSON<br/>profiles/*.json"] --> V[ProfileValidator] --> E
    L["Process list<br/>ID · name · session<br/>(no handles)"] --> E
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
    Q -- Game --> C
    B --> C[Classify each process]
    C --> W["Warnings<br/>game not running · thread pool (H8)"]
```

Each process goes through the same checks, in this order; the first match decides:

```mermaid
flowchart TB
    P[Process] --> K{PID 0 or 4?}
    K -- yes --> SK[Skip: kernel]
    K -- no --> N{Built-in never-touch?}
    N -- yes --> SN[Skip: never-touch]
    N -- no --> NP{Profile neverTouch?}
    NP -- yes --> SP[Skip: profile never-touch]
    NP -- no --> GQ{Game executable?}
    GQ -- yes --> GS{Policy steers game?}
    GS -- yes --> GA["CPU Set → game cores<br/>(nothing else)"]
    GS -- no --> GN["Skip: game<br/>(Inverse never opens it)"]
    GQ -- no --> BQ{Policy steers background?}
    BQ -- no --> BN[Leave alone]
    BQ -- yes --> SE{"Same session as the game,<br/>or includeServices?"}
    SE -- no --> SO[Skip: other session]
    SE -- yes --> LS{"scope Listed and<br/>not listed?"}
    LS -- yes --> SL[Skip: not listed]
    LS -- no --> BA["CPU Set → background cores<br/>+ EcoQoS + priority"]
```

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
    "efficiencyClusters": 0             // + first N E-core clusters for the game
  },
  "background": {                       // used by Inverse and InverseAndGame
    "efficiencyClusters": null,         // null = every core without a game thread; N = last N free E clusters
    "ecoQoS": true,
    "priority": "BelowNormal",          // Unchanged | BelowNormal | Idle
    "scope": "AllOther",                // AllOther | Listed
    "processes": [],                    // names for scope Listed; * wildcards allowed
    "includeServices": false            // also steer session-0 services
  },
  "neverTouch": []                      // extra protected names; * wildcards allowed
}
```

Rules checked when a profile is read (all problems are reported at once):

- unknown members are errors (a typo such as `polcy` fails);
- `executables` is not empty, has no wildcard and names nothing on a never-touch list;
- the game gets at least one core; `background.efficiencyClusters` is 1 or more when set;
- `scope: Listed` needs `processes`.

Rules checked against the CPU: P-cores need a hybrid CPU; the E-core clusters asked for must exist; something must be
left for the background.

## Shipped profiles

`zsets profiles` lists them; they live in [`profiles/`](../profiles).

| Profile | Policy | Game | Background |
| --- | --- | --- | --- |
| `cs2-inverse` | Inverse | untouched (P-cores kept free) | E-cores, EcoQoS, BelowNormal |
| `cs2-game` | Game | 16 P-core threads | untouched |
| `cs2-game-nosmt` | Game | 8 P-core threads (one per core) | untouched |
| `cs2-inverse-game` | Inverse + Game | 16 P-core threads | E-cores, EcoQoS, BelowNormal |
| `example-p-plus-2e` | Inverse + Game | 24 threads (P + 2 E clusters) | last E cluster |

## Never-touch list

Built in, cannot be shortened by a profile ([ADR-0012](adr/0012-never-touch-list-and-session-scope.md)):

| Category | Processes |
| --- | --- |
| Windows core | `System`, `Idle`, `Secure System`, `Registry`, `Memory Compression`, `smss`, `csrss`, `wininit`, `winlogon`, `services`, `lsass`, `LsaIso`, `svchost`, `fontdrvhost`, `MsMpEng` |
| Audio, compositor, input | `audiodg`, `dwm`, `ctfmon`, `TextInputHost`, `GameInput*`, `nvsphelper64`, `NVIDIA Overlay`, `gameoverlayui*` (Steam overlay), `XboxGameBar*`, `GameBar*` |
| Drivers and peripherals | `WUDFHost`, `NVDisplay.Container`, `atiesrxx`, `atieclxx`, `RtkAudUService64`, `lghub*`, `Razer*`, `Rz*`, `FanControl`, `iCUE*`, `Corsair*`, `SteelSeries*` |
| Game clients | `steam*` (Steam client: games call it synchronously; on E-cores it stalled CS2 frames) |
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
