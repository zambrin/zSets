# Plan: session power plan (milestone 4, issue #14)

Goal: a per-game power plan that only exists while the game runs and never outlives it. Decisions: ADR-0006 and
ADR-0015. Reference: [power.md](../power.md).

1. **Core `Power`**: `PowerSettings` (aliases → GUIDs, ranges), `IPowerControl`, `PowerSession` (follows the game,
   write-ahead), `PowerRestore` (undo rules). Journal kind `powerPlan`; `Restorer.Restore` takes an optional
   `IPowerControl` so other hosts keep compiling.
2. **Profile**: `power { mode: Coexist | Session, settings }`, validator rules, `PlanReport` line. Shipped profile
   `cs2-game-power` (`cs2-game` + `CPMINCORES1 = 100`). Every other profile stays Coexist.
3. **Win32**: `Win32PowerControl` over powrprof (CsWin32), `LogonRestore` (HKCU RunOnce).
4. **CLI**: hold loop calls `PowerSession.Update(game running)`; leftover journal replayed on start; `restore` passes
   the power calls and clears RunOnce; `status` prints the active plan; new `zsets power [profile]`.
5. **Service**: `AutoApplyController` takes an optional `IPowerControl`; a session starts the plan, ending, pausing,
   stopping and `Recover` restore it through the journal.
6. **Tests**: fake powrprof for every crash point and restore branch; Windows tests in CI read every known alias
   (catches a wrong GUID) and run a real session copy end to end; CI smoke runs `zsets power`.
7. **Lab**: [power-plan-checks.md](../runbooks/power-plan-checks.md) (close, kill, reboot), then CS2 A/B
   `cs2-game` vs `cs2-game-power`.
