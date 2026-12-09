# 0010. Use CS2 on the community benchmark map as the lab game

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

The main target, Battlefield 6, uses a kernel-level anti-cheat (EA Javelin) and online matches are too noisy to show
gains of 3–5%. The Game policy should first be validated on a game that is repeatable and has no kernel anti-cheat.

## Decision

- Lab game: **Counter-Strike 2** on the community **"CS2 FPS BENCHMARK"** Workshop map (Dust 2 with scripted bots,
  grenades and smokes). It is repeatable, prints average FPS and 1% low in the console, and CS2's VAC runs in user mode.
- Measurement: PresentMon 2.x CSV per run plus the map's own console result, at least 3 runs per configuration.
- Benchmark logs and CSVs are kept outside the repository (on the test machine, `C:\zsets-lab\bench\`); only summaries
  go into `docs/research/`.
- Battlefield 6 stays the final target, tested with the Inverse policy first and the Game policy only after code signing.

## Consequences

- CS2 is lighter on CPU than Battlefield 6 and often GPU- or engine-limited at high FPS. Gains may be smaller; the lab
  milestone must check that the run is CPU-bound (high `MsCPUBusy` share, low resolution) before drawing conclusions.
- The benchmark map can change with Workshop updates; record the map version in every result.
