# Architecture decision records

One file per decision, numbered in order. A decision is never edited after it is accepted: a new ADR supersedes it.
New ADRs start from [template.md](template.md) and land in the same pull request as the change they describe.

| # | Decision | Status |
| --- | --- | --- |
| [0001](0001-record-architecture-decisions.md) | Record architecture decisions | Accepted |
| [0002](0002-dotnet-10-and-cswin32.md) | Use C# on .NET 10 with CsWin32 for interop | Accepted |
| [0003](0003-cpu-sets-over-affinity.md) | Steer processes with CPU Sets, not affinity | Accepted |
| [0004](0004-three-policies-game-inverse-combined.md) | Offer three policies: Game, Inverse, Inverse + Game | Accepted |
| [0005](0005-non-invasive-by-design.md) | Stay non-invasive: no memory access, no drivers, no debug privilege | Accepted |
| [0006](0006-session-scoped-power-plan.md) | Scope power plan changes to the game session, with an undo journal | Accepted |
| [0007](0007-winui3-for-the-tray-app.md) | Build the tray app with WinUI 3 | Accepted |
| [0008](0008-intel-hybrid-first.md) | Support Intel hybrid CPUs first, AMD multi-CCD later | Accepted |
| [0009](0009-trunk-based-flow-and-windows-ci.md) | Trunk-based flow, Windows CI, everything in English | Accepted |
| [0010](0010-cs2-benchmark-map-as-lab-game.md) | Use CS2 on the community benchmark map as the lab game | Accepted |
| [0011](0011-pure-policy-engine-and-profile-format.md) | Plan policies with a pure engine from JSON profiles | Accepted |
| [0012](0012-never-touch-list-and-session-scope.md) | Protect a built-in never-touch list and keep Inverse to the game's session | Accepted |
| [0013](0013-write-ahead-undo-journal-and-hold-mode.md) | Apply through a write-ahead undo journal and hold by default | Accepted |
| [0014](0014-game-process-chain.md) | Treat the game's process chain as one unit | Accepted |
| [0015](0015-session-power-plan-follows-the-game.md) | Run the session power plan only while the game runs, with a logon safety net | Accepted |
| [0016](0016-windows-service-with-etw-detection.md) | Run as a LocalSystem service that reacts to ETW process events | Accepted |
| [0017](0017-app-talks-to-the-service-through-pipe-protocol-v2.md) | Let the app talk to the service through pipe protocol v2 | Accepted |
| [0018](0018-mpo-check-and-toggle.md) | Check the presentation path with bundled PresentMon and toggle MPO through both registry values | Accepted |
| [0019](0019-process-sets-mode.md) | Add Process Sets: CPU Sets for any app and its children, without a profile | Accepted |
| [0020](0020-zsets-power-plans-for-games-and-apps.md) | Manage zSets power plans on their own and attach them to games and apps | Accepted |
| [0021](0021-pc-check-reads-without-wmi-or-elevation.md) | Read the PC check from the registry, SMBIOS and graphics APIs, without WMI or elevation | Accepted |
