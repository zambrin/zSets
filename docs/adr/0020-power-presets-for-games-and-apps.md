# 0020. Make the session power plan a named preset that games and apps can both use

- **Status:** Proposed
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

Two problems:

- The same settings are repeated in every profile that wants them (`cs2-game-power`, `-noidle`, `-steer1`...).
- Process Sets ([ADR-0019](0019-process-sets-mode.md)) cannot use them, though the user wants the same choice for apps
  (for example a boost while a render or an encode runs, with no game).

Windows has one active power plan at a time, so whatever owns it must be shared.

## Decision

### Presets

A **power preset** is a name and a list of settings, nothing else:

```json
{ "schemaVersion": 1, "name": "boost", "description": "E-cores stay awake and take the DPCs; USB selective suspend off",
  "settings": { "HETEROPOLICY": 4, "2a737441-1930-4402-8d77-b2bebba308a3/48e6b7a6-50f5-4782-a5d4-53bb8f07e226": 0 } }
```

- Shipped presets are embedded like profiles: `boost` (the values above) and `boost-noidle` (`boost` plus
  `IDLEDISABLE` 1, shown only in Experimental with its warnings).
- Saved presets live in `%ProgramData%\zSets\power-presets\<name>.json`, written only by the service after validation:
  settings must be on the project's allowlist (the same one as `saveProfile`, ADR-0017), shipped names cannot be
  overwritten.

### Who uses them

- A **game profile** names a preset: `"power": { "mode": "Session", "preset": "boost" }`. Inline `settings` keep
  working for lab profiles and old files; `preset` and `settings` together is an error. Shipped `cs2-game-power` moves
  to `"preset": "boost"` with no change in what it does.
- A **Process Sets rule** names one: `{ "app": "HandBrake", "cores": "performance", "power": "boost" }`.
- `mode: "Coexist"` (profile) or `power: null` (rule) means no power change, and stays the default.

### One plan for everyone: the power coordinator

The service gets a `PowerCoordinator` that owns the session plan, with its own journal entry in
`%ProgramData%\zSets\power.journal.json` (taken out of the game session journal):

```mermaid
flowchart LR
    G[Running game session<br/>with a preset] --> D[Wanted presets now]
    R[Running apps whose rule<br/>names a preset] --> D
    D -- none --> X[User's plan<br/>copy deleted]
    D -- one or more --> M[Merge settings<br/>game first, then rules in list order]
    M --> C[One zSets copy of the user's plan<br/>created once, settings rewritten when the set changes]
```

- The copy is created when the first owner appears and deleted when the last one goes, through the same
  `PowerSession` code (read every setting before writing, AC and DC, restore rules of [power.md](../power.md)).
- **Merge:** settings from every wanted preset are combined. When two set the same setting differently, the Process
  Sets rule's value wins over the game's (same priority as for cores, ADR-0019), and among rules the first in the list
  wins. The plan report shows every conflict and its winner.
- When owners come and go the copy's settings are rewritten in place; the user's plan is only reactivated when nothing
  wants a preset any more, so Windows sees one switch in and one switch out.
- Safety nets stay: journal replay at service start, and the plan returns when the service is paused, stopped or
  uninstalled.

### In the app

- Game settings: "Boost while playing" stays a switch (on = `boost`); Advanced shows a preset picker.
- Apps (Process Sets): the Add app dialog and each rule get "Power while it runs: None / Boost".
- Experimental › Power extras: "Disable idle while playing" switches the game or app between `boost` and
  `boost-noidle`.

## Consequences

- Power settings are written once, in a preset, and the lab variants become presets instead of whole profiles.
- Games and apps can ask for a boost independently and never fight over the active plan: there is one copy and a
  written rule for conflicts.
- The power journal moves out of the game session journal; `zsets restore`, diagnostics and the logon safety net read
  the new file too.
- On AMD X3D, any preset is still a risk (the `amd3dvcache` driver wants Balanced): the app keeps `Coexist` as the
  default and warns there.

## Alternatives considered

- **Keep `power` inside profiles and copy it into rules.** Repeats settings and gives no answer when a game and an app
  both want a plan.
- **First owner keeps the plan, later ones are ignored.** Simple, but an app started before the game would block the
  game's boost (or the other way round) without saying so.
- **One plan copy per owner, switching between them.** Windows switches plans on every game or app start; more churn
  for the same result as a merge.
- **A permanent zSets plan.** Leaves the system changed when zSets is not running, against ADR-0006.
