# Plan: milestone 3 · Policy engine

**Goal:** turn topology + profile + process list into a plan of actions, with no Win32 call, fully unit-tested against
the real i7-14700K fixture (issue #13).

**Done when:** tests cover the three policies, no-SMT and P + 2 E clusters on the i7-14700K fixture, and the never-touch
list is enforced by tests.

## Steps

1. **Profile model and JSON** — `Profile`, `GameCores`, `BackgroundRules`; source-generated JSON with unknown members
   as errors; `ProfileValidator` reports every problem at once.
2. **Name matching** — `ProcessNamePattern`: case-insensitive, `.exe` optional, `*` wildcards.
3. **Never-touch list** — `NeverTouchList.BuiltIn` by category; profiles add, never remove (ADR-0012).
4. **Core selection** — `CoreSelector`: game (P-cores, SMT mode, + N E clusters), background (cores with no game
   thread, minus preferred cores, optional last N clusters), disjointness check.
5. **Engine** — `PolicyEngine.Plan` → `PolicyPlan` with actions (`SetDefaultCpuSets`, `SetEcoQoS`, `SetPriority`),
   skipped processes with reasons, warnings (game not running, thread pool H8).
6. **Shipped profiles** — `profiles/*.json` embedded in `ZSets.Core`: CS2 Inverse, Game, Game no-SMT, Inverse + Game,
   and a P + 2 E example.
7. **CLI dry run** — `zsets profiles`, `zsets plan <profile> [--from]`; process list from the system list, no handles.
8. **Docs** — ADR-0011, ADR-0012, [policies.md](../policies.md) with diagrams, README, glossary, runbook.

## Out of scope

- Applying anything (milestone 5) and the undo journal.
- Power plan settings in profiles (milestone 4, #14): an optional section in a later schema.
- Multi-CCD AMD selection by last-level cache (after milestone 5).
- Child processes of the game and CPU Set inheritance (open lab hypothesis).

## Lab follow-ups

- H8: run `cs2-game` in milestone 5 and compare with CS2's own "Only P-cores" (config E of the baseline).
