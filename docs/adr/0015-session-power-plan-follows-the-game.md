# 0015. Run the session power plan only while the game runs, with a logon safety net

- **Status:** Accepted
- **Date:** 2026-12-10
- **Refines:** [0006](0006-session-scoped-power-plan.md)

## Context

[ADR-0006](0006-session-scoped-power-plan.md) decided that zSets never edits the user's plans and only activates its own
copy for the game session. Building it (#14) left these questions open:

- **Who decides.** AMD's `amd3dvcache` driver steers dual-CCD X3D chips only under the Balanced plan's personality, and
  Windows 11 power modes and vendor tools also pick plans. Changing the plan by default would break them.
- **When.** `zsets apply` holds and re-plans every 2 s; the game may start later, restart or exit while it holds.
- **Crashes.** CPU Sets, EcoQoS and priority die with their process. A power plan survives zsets being killed and survives
  a reboot, so it needs more than the journal.
- **Unknown settings.** Hidden processor settings (`CPMINCORES1` and friends) differ between Windows builds. Writing a
  setting Windows does not have silently creates a dead registry value.

On the lab i7-14700K, stock Balanced lets every P-core park (`CPMINCORES1 = 0%`); keeping P-cores awake while CS2 runs
is the first thing to measure.

## Decision

- A profile has a `power` section. `mode: Coexist` is the default: the plan is never read for writing, never changed.
  `mode: Session` ("zSets in control") names the settings to change, by `powercfg` alias or `subgroup/setting` GUID pair;
  each value is written for AC and DC. The profile validator checks aliases, ranges and duplicates.
- `PowerSession` (Core) follows the game, in `zsets apply` and in the service's `AutoApplyController`: when the plan has a game process it copies the **currently active** plan into a
  new plan `zSets session (<profile>)`, writes the settings and activates it; when the game leaves it reactivates the
  previous plan and deletes the copy. A failed activation is undone at once and not retried until the game exits.
- Write-ahead: the new plan's GUID is chosen first and a `powerPlan` journal entry `{previousScheme, sessionScheme}` is
  saved before `PowerDuplicateScheme` (which accepts a destination GUID). Every crash point is recoverable.
- Every setting is read on the copy before it is written; a setting that does not exist fails the activation.
- Restore: if the copy is active, reactivate the previous plan (Balanced if the previous plan was deleted); if the user
  switched to another plan meanwhile, keep their choice. Then delete the copy. Only the copy is ever written.
- Safety nets: `zsets apply` replays a leftover journal on start (we hold the single-instance event, so its owner is
  gone), and while a session plan is active `HKCU\...\RunOnce` holds `zsets.exe restore`, so the next logon after a
  reboot or a kill restores the plan. A clean restore removes the value.
- `zsets power [profile]` shows the active plan and the known settings (and what a profile would change), read-only.

## Consequences

- Nothing changes for profiles without a `power` section; the shipped ones stay Coexist except `cs2-game-power`.
- A killed `zsets apply` leaves the copy active until the next `zsets apply`, `zsets restore` or logon. The service
  (ADR-0016) drives the same `PowerSession` and replays its own journal when it starts.
- If `zsets.exe` is moved or deleted before the next logon, the `RunOnce` entry fails harmlessly; `zsets restore` or
  `powercfg /setactive` still fix it.
- Windows 11's power mode slider (overlay) is not touched; its interaction with a copied plan is measured in the lab.
- Creating plans may need an elevated terminal on some machines; access denied is reported and the CPU Set work goes on.

## Alternatives considered

- **Edit the active plan and put values back.** Simpler, but a crash leaves the user's own plan modified, which
  ADR-0006 rules out.
- **Activate the plan for the whole `zsets apply` run.** Wrong while the game is not running, and leaves the machine on
  the game plan between sessions.
- **Ship a fixed plan (Ultimate/High performance).** Loses the user's other settings and vendor tuning, and on AMD X3D
  breaks CCD steering.
- **A scheduled task at logon instead of RunOnce.** Needs admin and more moving parts for a one-shot job.
