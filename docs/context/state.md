# Project state

Snapshot of 2026-12-15. The milestones and issues on GitHub are the live source; fix this file when it drifts.

## Shipped on `main`

| Area | What works | Docs |
| --- | --- | --- |
| Topology | `zsets topology` matches Coreinfo on the i7-14700K (fixture is real) | [architecture.md](../architecture.md) |
| Policy engine | Game, Inverse, Inverse + Game; profiles schema 1; never-touch list; game process chain (launcher → game → children) | [policies.md](../policies.md), ADR-0011, 0012, 0014 |
| Applier and CLI | `apply / restore / status / diag / plan / profiles`, write-ahead undo journal, hold mode | [applying.md](../applying.md), ADR-0013 |
| Service | `zsets service install/status/use/pause/...`, ETW process detection, journal replay after a crash | [service.md](../service.md), ADR-0016 |
| Power | Session power plan that follows the game; zSets power plans (shipped `boost`), install as real Windows plans, `.pow` import | [power.md](../power.md), ADR-0015, 0020 |
| Process Sets | Per-app rules (`zsets sets ...`), always applied by the service, a rule beats a game session | [process-sets.md](../process-sets.md), ADR-0019 |
| Display | `zsets display / present / mpo default\|lowfps\|off\|undo` | [display.md](../display.md), ADR-0018 |
| App | WinUI 3 app in progress (#17): protocol v2 + client, shell (Home, Settings, first run), Games + Game settings (Steam art, add game, Auto), Activity and PC check (`zsets check` too) built; tray, Apps and Power plans pages next | [ui-design.md](../ui-design.md), ADR-0017 |

## Open

- **Milestone 7 (Tray app):** #17 WinUI 3 app (next big step), #42 Apps page, #43 PC check page, #35 MPO leftovers
  (bundled PresentMon + third-party notices, "Restart graphics now", app wiring). Each zSets power plan feature still
  needs its app page.
- **Milestone 9 (Experimental, post-MVP opt-in):** #44 hub + restore point + Disable idle while playing, #45 Interrupts
  view and per-device interrupt policy.
- **Milestone 2 (Lab):** hypotheses H2-H4, H6, H7 (#7-#12), PresentMon analysis script #5, Battlefield 6 scene #4.
- **Milestone 8 (Distribution):** #18 signing, installer, releases.

## Product decisions not in an ADR

- Names: **Game Sessions** (per-game profile + chain + power) and **Process Sets** (per-app rules). "Game Mode" is
  Windows' feature, do not reuse it.
- The app has no lab jargon and no benchmarking; benchmarks stay in `tools/lab`.
- Anything that may not help or changes the system persistently goes to the **Experimental** area, opt-in, with a
  restore-point prompt: Disable idle (session plan only, blocked on battery), MPO switch, interrupt policy.
- Game art comes from the local Steam cache; any network download is opt-in.
- Intel hybrid first; AMD multi-CCD after the app (ADR-0008). Lab game: CS2 benchmark map (ADR-0010).
