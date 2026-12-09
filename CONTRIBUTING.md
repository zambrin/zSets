# Contributing

## Workflow

zSets uses trunk-based development. `main` is always buildable and only changes through pull requests with a green
`build` check.

```mermaid
flowchart LR
    I[Issue] --> B["Branch<br/>owner/area-topic"]
    B --> D[Draft PR<br/>Closes #n]
    D --> CI{CI build}
    CI -- red --> B
    CI -- green --> R[Ready for review]
    R --> T[Test the artifact<br/>on real hardware]
    T -- problem --> B
    T -- ok --> M[Squash merge<br/>by the maintainer]
```

1. Every change starts from an issue. Use the templates: **Task**, **Experiment** or **Bug report**.
2. Branch from `main` with a short-lived branch named `<owner>/<area>-<topic>`, for example `claude/core-topology`.
3. Open the pull request as a draft, link the issue with `Closes #n`, and fill in the template's safety checklist.
4. When CI is green, mark it ready. Changes that touch Win32 behavior are tested on real hardware with the CI artifact
   (see [testing a PR build](docs/runbooks/testing-a-pr-build.md)).
5. The maintainer squash-merges. One commit per task lands on `main`.

## Commit messages

[Conventional Commits](https://www.conventionalcommits.org/): `feat:`, `fix:`, `docs:`, `test:`, `refactor:`, `build:`,
`ci:`, `chore:`. Add a scope when it helps: `feat(core): ...`. The squash commit uses the PR title, so the PR title
follows the same format. These messages feed the changelog.

## Language

Everything in the repository is in English: code, UI strings, docs, issues, pull requests and commit messages.

## Layout

| Path | Contents | Runs on Linux? |
| --- | --- | --- |
| `src/ZSets.Core` | Topology model, policy engine, profiles. Pure code, no Win32 | Yes |
| `src/ZSets.Win32` | Interop through CsWin32: CPU Sets, processes, power, ETW | Builds only |
| `src/ZSets.Cli` | `zsets.exe` | Builds only |
| `src/ZSets.Service`, `src/ZSets.App` | Service and WinUI 3 tray app (later milestones) | Builds only |
| `tests/ZSets.Core.Tests` | Unit tests with JSON fixtures of real CPUs | Yes |
| `tests/ZSets.Hardware.Tests` | Tests that need a real hybrid CPU. Skipped unless `ZSETS_HARDWARE_TESTS=1` | Windows only |
| `docs/` | Architecture, ADRs, research, runbooks, plans | |

## Building and testing

```bash
dotnet build            # warnings are errors
dotnet test             # Core tests run everywhere; hardware tests skip
```

On a Windows machine with a hybrid CPU:

```powershell
$env:ZSETS_HARDWARE_TESTS = "1"
$env:ZSETS_EXPECT_FIXTURE = "i7-14700K"   # optional: compare with a fixture
dotnet test
```

Tests use xUnit v3 on Microsoft.Testing.Platform (configured in `global.json`).

## Adding a CPU fixture

Run `zsets topology --out <cpu-name>.json` on the machine and put the file in `tests/ZSets.Core.Tests/Fixtures/`.
Add a Coreinfo map (`coreinfo64 -accepteula -c`) next to it if you can, so the report test can compare both.

## Decisions

A change that makes or reverses a design decision adds an ADR in `docs/adr/` in the same pull request. Copy
[the template](docs/adr/template.md) and take the next number.

## Labels

| Group | Labels |
| --- | --- |
| Type | `type:task`, `type:bug`, `type:experiment`, `type:docs` |
| Area | `area:core`, `area:win32`, `area:cli`, `area:power`, `area:service`, `area:app`, `area:lab`, `area:ci` |
| Risk | `risk:anticheat`, `risk:system-state` |
| Other | `good first issue`, `blocked`, `needs-hardware`, `dependencies` |
