# 0020. Manage zSets power plans on their own and attach them to games and apps

- **Status:** Accepted
- **Date:** 2026-12-13

## Context

Today the power plan is a section of a game profile ([ADR-0006](0006-session-scoped-power-plan.md),
[ADR-0015](0015-session-power-plan-follows-the-game.md)):

```json
"power": { "mode": "Session", "settings": { "HETEROPOLICY": 4, "<usb-subgroup>/<selective-suspend>": 0 } }
```

While the game runs, zSets activates a **copy** of the plan the user is on with those settings changed, and puts the
user's plan back when the game exits. The app's "Boost while playing" switch is this section with the measured
settings (`HETEROPOLICY` 4, +6 to +9% average FPS on CS2), and the Experimental "Disable idle while playing" switch
adds `IDLEDISABLE` 1 to the same copy. Interrupt pinning in Experimental is not a power setting: it writes device
policy in the registry and has its own ADR to come.

What the user asked for (2026-12-13):

- Power plans as a part of zSets of their own, not buried in game profiles.
- The same plans for games and for apps ([Process Sets](0019-process-sets-mode.md)).
- A plan is active only while a game or app it is attached to runs, **or** installed into Windows when the user wants
  it there for good.
- Import a `.pow` file (what `powercfg /export` writes and what tweak guides share) and show the settings zSets knows
  from it.
- Disable idle stays experimental.

Windows has one active power plan at a time, so whatever activates plans must be shared.

## Decision

### A zSets power plan

A **zSets power plan** is a name and a list of settings, applied on top of the plan the user is on:

```json
{ "schemaVersion": 1, "name": "boost", "description": "E-cores stay awake and take the DPCs; USB selective suspend off",
  "settings": { "HETEROPOLICY": 4, "2a737441-1930-4402-8d77-b2bebba308a3/48e6b7a6-50f5-4782-a5d4-53bb8f07e226": 0 },
  "experimental": { "IDLEDISABLE": 1 } }
```

- `settings` are the ones on the project's allowlist (the aliases of [power.md](../power.md) plus the GUID pairs the
  project ships). `experimental` holds settings that may not help and have side effects; today only `IDLEDISABLE`.
  The app shows them under a warning and they are off unless the user turns them on in that plan.
- Shipped plans are embedded like profiles: `boost` (the values above, no experimental settings). Saved plans live in
  `%ProgramData%\zSets\power-plans\<name>.json`, written only by the service after validation; shipped names cannot be
  overwritten.

### Two ways to use a plan

| Use | What happens | Undo |
| --- | --- | --- |
| **Attached** to a game profile or a Process Sets rule | While at least one attached game or app runs, the service activates a zSets copy of the user's current plan with the settings (ADR-0015's mechanism) | Automatic, when the last attached game or app exits |
| **Installed in Windows** (opt-in, per plan) | The service creates a real Windows plan "zSets · <name>" (duplicate of Balanced plus the settings). It shows in Control Panel and `powercfg /list`; the user activates it like any other plan. zSets never activates it by itself | "Remove from Windows" in the app, `zsets power uninstall <name>`, and `zsets service uninstall` asks to remove installed plans |

Installing is the one persistent change zSets makes to power, so it is a separate button, never a side effect of
attaching. The installed plan's GUID is kept in `service.json`; if the user edits it in Windows, zSets shows "changed
outside zSets" and does not overwrite it without asking.

### Attaching

- A game profile names a plan: `"power": { "mode": "Session", "plan": "boost" }`. Inline `settings` keep working for
  lab profiles and old files; `plan` and `settings` together is an error. Shipped `cs2-game-power` moves to
  `"plan": "boost"` with no change in what it does.
- A Process Sets rule names one: `{ "app": "HandBrake", "cores": "performance", "power": "boost" }`.
- No plan (`mode: "Coexist"`, `power: null`) stays the default.

### One copy for everyone: the power coordinator

The service gets a `PowerCoordinator` that owns the session copy, with its own journal in
`%ProgramData%\zSets\power.journal.json` (taken out of the game session journal):

```mermaid
flowchart LR
    G[Running game session<br/>with a plan] --> D[Plans wanted now]
    R[Running apps whose rule<br/>names a plan] --> D
    D -- none --> X[User's plan back<br/>copy deleted]
    D -- one or more --> M[Merge settings<br/>game first, then rules in list order]
    M --> C[One zSets copy of the user's plan<br/>created once, settings rewritten when the set changes]
```

- The copy is created when the first owner appears and deleted when the last one goes, through the same
  `PowerSession` code (read every setting before writing, AC and DC, restore rules of [power.md](../power.md)).
- **Merge:** when two plans set the same setting differently, the Process Sets rule's value wins over the game's
  (same priority as for cores, ADR-0019), and among rules the first in the list wins. The plan report shows every
  conflict and its winner.
- When owners come and go, the copy's settings are rewritten in place; the user's plan comes back only when nothing
  wants a zSets plan any more.
- If the user is on an installed zSets plan, the session copy is made from it, like from any other plan.
- Safety nets stay: journal replay at service start; the user's plan returns when the service is paused, stopped or
  uninstalled.

### Import a `.pow`

1. The app reads the file the user picked and sends its bytes to the service (`importPowerPlan`); the LocalSystem
   service never opens a path a user typed.
2. The service imports it into Windows under a fresh GUID (`PowerImportPowerScheme`, the API behind
   `powercfg /import`), reads every setting on the allowlist with the same read path as `zsets power`, notes how many
   other settings the file changes, and deletes the imported scheme again. Nothing stays installed and nothing is
   activated.
3. The app shows what was found: each known setting with its value and what it means, the experimental ones under the
   warning, and "N other settings that zSets does not manage". The user can then:
   - **Save as a zSets plan** (known settings only), to attach or install like any other; or
   - **Install the whole file in Windows** (`powercfg /import` as it is, with the "zSets · imported" name), for people
     who want the guide's plan exactly. zSets lists it as installed but cannot attach it, since it does not know what
     its other settings do.

A file that does not import (not a `.pow`, damaged, from a newer Windows) is refused with the Windows error.

### Disable idle

It becomes an **experimental setting inside a plan** (the `experimental` block), not a switch of its own: the plan
editor has an Experimental section with "Disable idle" and its warnings (heat and power, can lower boost clocks, small
measured gain, never on battery). To use it, the user turns it on in a plan of their own (for example a copy of
`boost` called "Boost, no idle") and attaches that plan. The Experimental hub's "Power extras" card links to that
section and lists which plans have experimental settings on.

## Consequences

- Power plans get their own page, CLI and pipe methods; game profiles and app rules only name one.
- Games and apps never fight over the active plan: one session copy and a written rule for conflicts.
- Installing a plan is a persistent change by explicit request; uninstalling zSets must offer to take it away.
- `.pow` files from guides can be read safely: the user sees what they do before anything is kept, and only settings
  zSets understands are attached automatically.
- The power journal moves out of the game session journal; `zsets restore`, diagnostics and the logon safety net read
  the new file too.
- On AMD X3D, any plan is still a risk (the `amd3dvcache` driver wants Balanced): the app warns there.
- To verify in the first spike: `PowerImportPowerScheme` from the service, and whether the import needs the file in a
  folder the service owns.

## Alternatives considered

- **Keep `power` inside profiles.** Repeats settings and gives no answer when a game and an app both want a plan.
- **Disable idle as an Experimental switch that applies to whatever plan is active.** Needs its own merge rules and
  hides from the plan which settings are really in effect; a setting inside a plan is visible and explicit.
- **Parse `.pow` files ourselves.** The format is an undocumented registry export; letting Windows import it and
  reading the result uses the same tested read path as `zsets power`.
- **First owner keeps the plan, later ones are ignored.** An app started before the game would silently block the
  game's plan.
- **Install every plan in Windows and switch between them.** Leaves the system changed when zSets is not running
  (ADR-0006) and switches plans on every start.
