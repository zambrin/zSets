# 0011. Plan policies with a pure engine from JSON profiles

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

ADR-0004 defines three policies (Game, Inverse, Inverse + Game) and two layout variants (no-SMT, P + 2 E clusters).
Something has to turn "this game, this policy" into concrete CPU Set IDs and per-process changes for one machine. Those
decisions are the risky part of zSets (a wrong set can starve a game or touch a process that must not be touched), and
they must be testable without Windows and without a game running. Milestone 5 (applier) and milestone 6 (service) both
need the same decisions.

The lab (2026-12-09, CS2 baseline) also showed that the shape of the game's set matters as much as the policy: CS2's
"Only P-cores" option shrinks its pool to 7 workers and beats "No preference" by ~4% in 1% low, while an external CPU
Set leaves the pool at 19 workers (hypothesis H8). The user must see the logical processor count of every layout.

## Decision

1. **One pure function plans everything.** `PolicyEngine.Plan(topology, profile, processes, session)` in `ZSets.Core`
   returns a `PolicyPlan`: the game's cores, the background cores, the ordered list of actions
   (`SetDefaultCpuSets`, `SetEcoQoS`, `SetPriority`), the processes left alone with the reason, and warnings. It calls
   no Windows API and opens no handle. `ZSets.Win32` only executes plans.
2. **Profiles are JSON files** (`schemaVersion` 1), one per game and layout, read with a source-generated serializer.
   Unknown members are errors so typos fail loudly; missing members take safe defaults (Inverse policy, P-cores, EcoQoS
   on, `BelowNormal`, apps in the game's session only). Shipped profiles live in `profiles/` and are embedded in the
   build.
3. **Core selection rules**, applied to the topology model of milestone 1:
   - Game cores: all P-cores (both SMT threads, or only the first one with `OneThreadPerCore`) plus the first *N* E-core
     clusters (cores that share one L2).
   - Background cores: every core the game has **no** thread on, so SMT siblings of game cores are never handed to the
     background; optionally narrowed to the last *N* free E-core clusters.
   - The preferred (favored) cores reported by Windows (P4 and P5, logical 8–11, on the i7-14700K) **never** get
     background work, whatever the layout.
   - Game and background never share a physical core; the engine checks it on every plan.
4. **The game only ever gets a CPU Set.** No priority, no EcoQoS, nothing else on the game process (ADR-0005).
5. **Every plan reports counts.** Logical processors and physical cores of each side are part of the plan and of the
   `zsets plan` output, with a warning when the game's set has fewer threads than a "cores − 1" pool (H8).
6. **`zsets plan` is a dry run** of the engine on the live machine: topology, process list (no handles) and a profile,
   printed as text. It changes nothing.

Power plan settings are not part of profile schema 1. They join the profile as an optional section with milestone 4
(#14), which keeps schema 1 files valid.

## Consequences

- Every rule above is a unit test against the real i7-14700K fixture, on any OS, in CI.
- The applier (milestone 5) and the service (milestone 6) get the same plan for the same inputs; the undo journal can
  record the plan itself.
- Multi-CCD AMD needs a new selector (by last-level cache domain). Today a profile that asks for P-cores on a
  non-hybrid CPU fails with a clear message instead of guessing.
- Profiles cannot express arbitrary core lists. That is on purpose: a list of indexes written for one CPU is wrong on
  the next one. Explicit lists can be added later if the lab needs them.

## Alternatives considered

- **Decide inside the applier, process by process.** Mixes Win32 calls with decisions and makes them untestable
  without Windows.
- **Explicit logical processor lists in profiles.** Simple, but not portable across CPUs and easy to get wrong (SMT
  siblings, favored cores).
- **YAML or TOML profiles.** Need extra packages and trimming work; JSON is built in and source-generated.
