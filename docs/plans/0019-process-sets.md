# Plan: Process Sets in the CLI and the service

**Goal:** keep any app and its children on chosen cores, always, with no profile and no power plan
([ADR-0019](../adr/0019-process-sets-mode.md), issue #37). The app page comes later with milestone 7; power plans
attached to rules come with ADR-0020.

**Done when:** `zsets sets add obs64 --cores efficiency` puts OBS and its children on the E-cores through the service,
a CS2 session on top leaves OBS where the rule says (also with Inverse), and removing the rule, pausing or stopping the
service restores everything.

## Decisions for the code

- Namespace `ZSets.Core.ProcessSets`. A rule is `ProcessSetRule { App, Cores, Children = true, Enabled = true }`.
  `Cores` is `"efficiency"`, `"performance"` or a `GameCores` object (the profile's core picker: `performanceCores`,
  `smt`, `efficiencyClusters`, `skipFirstCore`), read by a JSON converter.
- `efficiency` = every E-core thread; `performance` = every P-core thread (`CoreSelector.SelectGame` with all threads,
  no E clusters); custom = `CoreSelector.SelectGame(layout)`. A rule that throws `PolicyException` there does not fit
  this CPU: it is kept, reported and never applied.
- The ADR's optional `path` is left out: the process list has no image paths without opening processes. Name only.
- Matching (pure, `ProcessSetPlanner.Plan`): roots are processes in a user session (not 0, not kernel) whose name
  matches `App`; with `Children`, every descendant (`GameChain.IsParentOf`, PID-reuse safe). First enabled rule in list
  order owns a process. Never-touch processes and processes named like an enabled profile's game are skipped.
- New `PlanSide.ProcessSet` for journal entries. `Applier` gets `Apply`/`Release` overloads that take actions, so the
  same write-ahead path is reused; the existing plan overloads call them.
- `PolicyEngine.Plan` and `AutoApplyController.Evaluate` take an optional leave-alone set of process IDs (the rule
  owners). Those get `SkipReason.ProcessSetRule`, so a rule beats both the game chain and Inverse (user decision).
- `ProcessSetController` owns `%ProgramData%\zSets\process-sets.journal.json`: `SetRules` restores what it applied and
  starts over (so a changed rule is re-applied), `Plan` + `Apply` per pass, `Pause`, `Stop`, `Recover`.
- Service pass order: plan rules → game controller with the owners as leave-alone → apply rules. `ServiceConfig`
  schema 2 adds `processSets` (schema 1 files still load).
- Pipe: `setProcessSet {rule}`, `removeProcessSet {app}`, `enableProcessSet {app, enabled}`, `planProcessSet {rule}`;
  `getStatus` gains `processSets` (rules, fit, processes, journal entries) and `planProcessSet` fills `preview`.
  A rule for a game of an enabled profile or a never-touch app is refused (`-32000`).
- CLI `zsets sets [list] | add <app> --cores efficiency|performance|<layout.json> [--no-children] | remove <app> |
  enable <app> | disable <app> | plan <app> --cores ...`. `zsets apply` also refuses while rules have changes applied;
  `zsets service restore` also replays the rules journal.

## Steps

1. Core model + JSON (`ProcessSetRule`, `ProcessSetCores`, validation) with tests.
2. Planner (`ProcessSetPlanner`, `ProcessSetPlan`) with tests on the i7-14700K fixture and the CS2 desktop fixture.
3. `PlanSide.ProcessSet`, `Applier` action overloads, leave-alone in `PolicyEngine` and `AutoApplyController`, tests.
4. `ProcessSetController` with tests (apply, children, rule removed, rule changed, pause, recover, coexistence with a
   game session on Game and Inverse + Game).
5. Service: config schema 2, paths, `WatchService` pass order, pipe methods, status; protocol tests.
6. CLI `zsets sets`, guard and restore changes, help text.
7. Docs: process-sets.md (no `path` yet, custom layout shape), service.md (methods, files), README usage.
8. CI green; lab build in `C:\zsets-lab\builds` with a check script (OBS or a stand-in like `notepad.exe` + child).

## Out of scope

- The Apps page, `listRunningApps` and icons (milestone 7).
- Power plans on rules and the power coordinator (ADR-0020, its own plan).
- Matching by exe path.
