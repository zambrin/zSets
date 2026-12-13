# Plan: zSets power plans for games and apps

**Goal:** power plans of their own that game profiles and Process Sets rules name, with one session copy shared by
everyone that wants a plan ([ADR-0020](../adr/0020-zsets-power-plans-for-games-and-apps.md)). Installing a plan into
Windows and importing `.pow` files come in a second part, after a spike on the lab PC.

**Done when:** `cs2-game-power` names `"plan": "boost"` and behaves as before; `zsets sets add handbrake --cores
performance --power boost` activates the same kind of copy while HandBrake runs; CS2 and HandBrake together give one
copy with merged settings (the rule wins a conflict); the user's plan comes back when the last one exits, and after a
crash at service start.

## Decisions for the code

- `ZSets.Core.Power.PowerPlan { SchemaVersion = 1, Name, Description, Settings, Experimental }`, JSON like profiles
  (unknown members are errors). Settings use the existing allowlist (`PowerSettings` aliases or GUID pairs).
  `IDLEDISABLE` (SUB_PROCESSOR `5d76a2ca-…`, 0..1) becomes a known alias that is **only** allowed in `experimental`;
  `experimental` allows nothing else. Names: letters, digits, `-`, `_`.
- Shipped plans in `power-plans/*.json` at the repo root, embedded like profiles: `boost` (HETEROPOLICY 4 + USB
  selective suspend off). `PowerPlanCatalog` = shipped + `%ProgramData%\zSets\power-plans\` (service only); shipped
  names cannot be saved over or deleted.
- Profile `power` gains `plan`: `mode: Session` needs exactly one of `plan` or `settings`. `cs2-game-power` moves to
  `"plan": "boost"`. Lab profiles keep inline settings. The CLI `zsets apply` resolves the plan through the catalog and
  keeps using `PowerSession` (its own journal, as today).
- Process Sets rule gains `power` (plan name or null). The service refuses a rule whose plan does not exist.
- `PowerPlanMerge.Merge(requests)`: requests in priority order (rules in list order, then the game); per setting the
  first request wins; every losing value is a conflict line. Experimental values merge the same way.
- `PowerCoordinator` (Core) owns `%ProgramData%\zSets\power.journal.json` with the existing `PowerPlanEntry`:
  - first request: duplicate the user's active plan under a new GUID (write-ahead entry first), name it
    `zSets session (<owners>)`, write the merged settings (read before write, AC and DC), activate;
  - requests change: rewrite the copy in place; a setting no longer wanted gets the user's plan's value back; reactivate
    the copy only if it is still the active plan (a user switch is kept);
  - no requests, pause, stop: `PowerRestore.Undo` (as today); `Recover()` at service start.
  - A failed activation is not retried until the set of owners changes.
- Service: `AutoApplyController` gets `sessionPower: false` (it still restores old power entries from its journal); the
  pass collects requests from running rule owners with a plan and the active profile's plan, then calls the
  coordinator. Status gains `power` (copy name, owners, merged settings, conflicts).
- Pipe: `listPowerPlans`, `getPowerPlan {name}`, `savePowerPlan {plan}`, `deletePowerPlan {name}` (refused while a
  profile or rule names it). CLI: `zsets power plans`, `zsets power show <name>`, `zsets power save <file.json>`,
  `zsets power delete <name>`, `zsets sets add ... --power <plan>`.

## Steps

1. `PowerPlan`, validation, JSON, `IDLEDISABLE` alias, shipped `boost`, catalog; tests.
2. Profile `power.plan` + validator + `cs2-game-power`; CLI apply resolves it; tests.
3. `PowerPlanMerge` and `PowerCoordinator` with tests on `FakePowerControl` (first owner, second owner with a
   conflict, owner leaves and its setting goes back, user switched plans, failure, recover).
4. Rule `power`, service wiring, config, pipe methods, status; protocol tests.
5. CLI commands and help; docs (power.md, process-sets.md, service.md, profiles in policies.md).
6. CI green; lab build with a check script (CS2 with `cs2-game-power`, an app rule with `boost`, both together).

## Second part: install in Windows and `.pow` import

1. Win32: `PowerImportPowerScheme` (with our own destination GUID) and `PowerEnumerate` (subgroups, then settings) behind
   `IPowerControl.ImportScheme` / `ListSettings`.
2. Core `PowerPlanInstaller` (install = copy of Balanced named "zSets · <name>", AC and DC; rewrite in place; dropped
   settings back to Balanced; check Ok / ChangedOutside / Gone; uninstall switches off an active plan first; whole-file
   install) and `PowFileReader` (temporary import, known settings vs Balanced, other changed count, suggested plan).
   Friendly names for the GUID-only settings in `PowerSettings.Labels`.
3. `service.json` schema 3 `installedPowerPlans`; pipe `installPowerPlan`, `uninstallPowerPlan`, `importPowerPlan`
   (bytes, never a path; temp file in the service folder); status `installedPowerPlans` and `import`; line limit 1 MiB.
4. CLI `zsets power install|uninstall|import`, installed plans in `zsets power plans`, `zsets service uninstall` asks.
5. Tests on `FakePowerControl`, protocol round trip, Windows tests (export Balanced, read it back; install, change,
   uninstall). Lab check on the real PC.

## Out of scope

- The Power plans page in the app.
