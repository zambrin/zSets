# 0006. Scope power plan changes to the game session, with an undo journal

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

Core parking and scheduling settings in the power plan change how many P-cores stay awake and where Windows puts
threads. On the lab machine the stock Balanced plan lets all P-cores park (`CPMINCORES1 = 0%`). A custom plan can help a
game, but a plan left active after a crash changes the whole machine silently. CPU Sets die with the process; power
plans do not.

## Decision

- zSets never edits the user's plans. It creates its own "zSets session" plan as a copy of the active one, changes only
  the settings a profile asks for, activates it when the game starts and reactivates the previous plan when the game
  exits.
- Before any change, the previous active plan GUID and every change are written to an undo journal on disk.
- On start, an open journal is replayed. `zsets restore` replays it by hand.
- Default mode is to coexist with Windows' own plan selection; profiles opt into power changes.

## Consequences

- A crash can leave the session plan active only until the next zSets start or `zsets restore`.
- `powercfg -restoredefaultschemes` remains the last-resort reset, documented in the runbook.
- The power milestone is done only when close, kill and reboot tests leave no change behind.
