# Roadmap

Each milestone matches one GitHub milestone and one line of work. Milestones 2, 3 and 4 run in parallel after the
foundation.

```mermaid
flowchart LR
    M1["1 · Foundation<br/>solution · CI · docs<br/>zsets topology"]
    M2["2 · Lab<br/>baselines · A/B matrix<br/>open hypotheses"]
    M3["3 · Policy engine<br/>profiles · Game / Inverse /<br/>Inverse + Game"]
    M4["4 · Power<br/>session plan · backup<br/>guaranteed restore"]
    M5["5 · Applier and CLI<br/>apply · restore · diag<br/>undo journal · dry run"]
    M6["6 · Service and detection<br/>Worker Service · ETW"]
    M7["7 · Tray app<br/>WinUI 3"]
    M8["8 · Distribution<br/>signing · installer · releases"]
    M9["9 · Experimental<br/>opt-in tweaks that may not help"]

    M1 --> M2 & M3 & M4
    M2 -. data .-> M5
    M3 --> M5
    M4 --> M5
    M5 --> M6 --> M7
    M6 --> M8
    M7 --> M9
```

| # | Milestone | Done when | Status (2026-12-15) |
| --- | --- | --- | --- |
| 1 | Foundation | `zsets topology` matches Coreinfo on the i7-14700K and CI is green | Done |
| 2 | Lab | Baseline and every manual configuration have numbers, including the test power plan | Open: H4 EcoQoS (#9); Battlefield 6 work (#4, #12) moved to milestone 8 |
| 3 | Policy engine | Unit tests cover the three policies on the i7-14700K fixture | Done |
| 4 | Power | No test scenario (close, kill, reboot) leaves the power plan changed | Done (session plan, zSets power plans ADR-0020); app page goes with #17 |
| 5 | Applier and CLI | Inverse applied and undone with no residue; Game policy validated on the lab game (CS2) | Done |
| 6 | Service and detection | Opening the game applies by itself and closing undoes it, even if the service dies in between | Done |
| 7 | Tray app | A profile created in the UI is applied | In progress: WinUI 3 app #17; then Apps #42, PC check #43, MPO wiring #35 |
| 8 | Distribution | Signed installer; Game policy tested on Battlefield 6 | Not started (#18; then Battlefield 6 #4, #12) |
| 9 | Experimental | Opt-in options (Disable idle, interrupts, MPO) in the app's Experimental area, each with a warning | Not started (#44, #45); after milestone 7 |

The GitHub [project board](https://github.com/users/zambrin/projects/2) and milestones are the live source; this table
is refreshed when a milestone closes.

Platform order: Intel hybrid first ([ADR-0008](adr/0008-intel-hybrid-first.md)), AMD multi-CCD after milestone 5.
