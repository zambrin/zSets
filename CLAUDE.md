# zSets: notes for coding agents

zSets keeps games on the right CPU cores on Windows 11 (Intel hybrid first, AMD multi-CCD later) with the documented
CPU Sets API, plus reversible session power plans and opt-in display/interrupt tools. It must never look like a cheat:
no memory access to other processes, no injection, no driver, no `SeDebugPrivilege` ([ADR-0005](docs/adr/0005-non-invasive-by-design.md)).

Read this file first, then only the docs the task needs. [docs/context/](docs/context/README.md) holds short digests of
the project state, lab findings and working rules so you do not have to reread every research note.

## Stack and commands

- C# / .NET 10 (`global.json`, Microsoft.Testing.Platform), CsWin32 for P/Invoke, xUnit v3, central package versions,
  MinVer. Windows projects target `net10.0-windows10.0.22621.0`.
- Linux container: install the SDK with `apt-get install -y dotnet-sdk-10.0` (the dot.net installer host is blocked).
- `dotnet build` (warnings are errors) and `dotnet test --project tests/ZSets.Core.Tests` run on Linux. Win32, CLI and
  service code only builds there; it runs in CI (`windows-latest`, job `build`, required by the `main` ruleset) and
  on the lab PC.

## Repo map

| Path | What |
| --- | --- |
| `src/ZSets.Core` | Pure logic: topology, policy engine, profiles, applier, journal, watching, power, process sets, display |
| `src/ZSets.Win32` | CsWin32 interop: CPU Sets, processes, power, ETW, D3DKMT |
| `src/ZSets.Cli` | `zsets.exe` (also hosts the service: `zsets service run`) |
| `src/ZSets.Service` | Windows service host, pipe `\\.\pipe\zSets` (JSON-RPC 2.0) |
| `profiles/`, `power-plans/` | Shipped profile and power plan JSON, embedded in Core |
| `tests/` | `ZSets.Core.Tests` (fixtures of real CPUs), `ZSets.Hardware.Tests` (`ZSETS_HARDWARE_TESTS=1`) |
| `tools/lab/` | PowerShell lab scripts (bench, ceiling, IRQ, parking, input latency) |
| `docs/` | [index](docs/README.md): architecture, ADRs, research, runbooks, plans, UI design |

## Rules

- Everything in GitHub is in **English** (code, UI strings, docs, issues, PRs, commits). The maintainer talks to
  agents in Brazilian Portuguese; answer in pt-BR.
- Flow ([CONTRIBUTING.md](CONTRIBUTING.md)): issue → branch `claude/<topic>` → draft PR with `Closes #n` and the
  template → green `build` → ready → maintainer squash-merges. Conventional Commit titles.
- A design decision gets an ADR in the same PR ([docs/adr/](docs/adr/README.md), next free number).
- Every system change goes through the write-ahead undo journal and is undone on game exit, kill or reboot
  ([ADR-0013](docs/adr/0013-write-ahead-undo-journal-and-hold-mode.md)). Never-touch list wins ([ADR-0012](docs/adr/0012-never-touch-list-and-session-scope.md)).
- Keep the GitHub Project board, issues, milestones and PRs in sync with the work, and file every new idea as an
  issue. After a merge: tick the done checkboxes in the PR body and delete the branch. Details and API limits:
  [docs/context/github-workflow.md](docs/context/github-workflow.md).
- Real-hardware checks happen on the maintainer's lab PC (i7-14700K) in `C:\zsets-lab`:
  [docs/context/lab-workflow.md](docs/context/lab-workflow.md).

## Gotchas

- System.Text.Json source generation overwrites defaults of `init` properties: profile DTOs use `set`.
- The enum is `PriorityClass` (not `ProcessPriorityClass`, which clashes with System.Diagnostics).
- The GitHub runner test host runs at BelowNormal priority and children inherit it.
- Windows PowerShell 5.1 is the lab shell: keep `.ps1` files ASCII, `Tee-Object` has no `-Encoding` (use `Out-File`),
  `Start-Process` exit codes need `.Handle` read first. The CLI writes UTF-16 to a real console and the console code
  page when redirected (PR #48).
- The WinUI app (`src/ZSets.App`, not in `zSets.slnx`) only builds on Windows; CI is its compiler. Unpackaged, it still
  needs `EnableMsixTooling=true` (builds the `.pri`); its crashes land in `%LocalAppData%\zSets\logs\app-crash.log`.
- App notifications (Windows App SDK) silently do nothing in an elevated process: open the app from Explorer, not an
  admin shell. CI starts a medium-integrity copy with `tools/ci/Start-MediumIntegrity.ps1` to check them.
