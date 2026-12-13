# zSets

[![ci](https://github.com/zambrin/zSets/actions/workflows/ci.yml/badge.svg)](https://github.com/zambrin/zSets/actions/workflows/ci.yml)

**zSets** keeps games on the right CPU cores on Windows 11. It targets hybrid CPUs (Intel P-cores and E-cores) first and
multi-CCD AMD Ryzen CPUs later, using the documented **CPU Sets** API instead of hard affinity, and it moves background
noise out of the game's way.

> [!IMPORTANT]
> zSets is early work. `zsets apply` makes real, reversible changes: it records each one in an undo journal before
> making it and puts everything back when you stop it (`zsets restore` does the same after a crash). Every other
> command only reads.

## Why

Windows' scheduler and Intel Thread Director do a good job most of the time, but games still lose frames when background
apps (launchers, browsers, RGB and peripheral software) land on the same cores as the game's main and render threads.
zSets applies a small, reversible policy for the length of a game session:

| Policy | What it does |
| --- | --- |
| **Game** | Gives the game process a default CPU Set (for example, all P-cores) |
| **Inverse** | Moves background apps to E-cores with EcoQoS and lower priority. Never touches the game |
| **Inverse + Game** | Both, with no overlap between the two sets |

See [docs/policies.md](docs/policies.md) for the layouts, the profile format and the never-touch list.

Next to these **Game Sessions**, **Process Sets** keep any app and the processes it starts on the cores you choose, all
the time, with no profile (for example OBS on the E-cores). A Process Sets rule always wins over a game session. See
[docs/process-sets.md](docs/process-sets.md).

## Not a cheat

zSets is built to stay far away from anything an anti-cheat looks for. It never reads or writes another process's
memory, never injects code, never loads a driver and never enables `SeDebugPrivilege`. It only uses public Win32 APIs
that Task Manager and Windows itself use, and every change is undone when the game exits.
The full set of rules is in [SECURITY.md](SECURITY.md) and [ADR-0005](docs/adr/0005-non-invasive-by-design.md).

## Quick start

1. Open the latest green run of the [ci workflow](https://github.com/zambrin/zSets/actions/workflows/ci.yml) and download
   the `zsets-<commit>` artifact.
2. Unzip it and run, in a normal (non-admin) terminal:

   ```powershell
   .\zsets.exe topology
   .\zsets.exe topology --out topology.json   # also saves the raw snapshot
   .\zsets.exe topology --from topology.json  # shows a saved snapshot
   .\zsets.exe profiles                       # profiles shipped with zSets
   .\zsets.exe plan cs2-inverse-game          # what that profile would do here (dry run)
   .\zsets.exe apply cs2-inverse              # apply it; Enter or Ctrl+C restores everything
   .\zsets.exe status                         # is anything applied?
   .\zsets.exe restore                        # undo whatever the journal still holds
   .\zsets.exe power                          # active power plan and the processor settings zSets knows
   .\zsets.exe diag                           # zip with topology, logs and journal for a bug report
   ```

   How applying works, what changes and how it is undone: [docs/applying.md](docs/applying.md).

3. To have zSets apply a profile by itself whenever the game starts, install the service from an **elevated**
   terminal:

   ```powershell
   .\zsets.exe service install cs2-game      # copies zsets.exe to Program Files and starts the zSets service
   .\zsets.exe service status                # Idle, then Active while CS2 runs
   .\zsets.exe service uninstall             # stops it (restoring everything) and removes it
   ```

   With the service running, Process Sets work from a normal terminal:

   ```powershell
   .\zsets.exe sets add obs64 --cores efficiency  # OBS and its children on the E-cores, from now on
   .\zsets.exe sets                              # rules, the processes they cover and their cores
   .\zsets.exe sets remove obs64                 # restores OBS and deletes the rule
   ```

   Details: [docs/service.md](docs/service.md), [docs/process-sets.md](docs/process-sets.md).

On an Intel Core i7-14700K the core map matches Sysinternals Coreinfo line by line:

```text
**--------------------------  Physical Processor 0    [P-CORE] (Hyperthreaded)
...
----------------*-----------  Physical Processor 8    [E-CORE]
```

## Status and roadmap

| Milestone | Scope | State |
| --- | --- | --- |
| 1 · Foundation | Solution, CI, docs, `zsets topology` | Done |
| 2 · Lab | Baselines with PresentMon (CS2 benchmark map, Battlefield 6), open hypotheses | Planned |
| 3 · Policy engine | Profiles and the pure policy engine (Game, Inverse, Inverse + Game), `zsets plan` | Done |
| 4 · Power | Session power plan while the game runs, guaranteed restore ([docs/power.md](docs/power.md)) | In progress |
| 5 · Applier and CLI | `zsets apply / restore / status / diag`, undo journal, `--dry-run` | In progress |
| 6 · Service and detection | Windows service, ETW process detection, `zsets service` | In progress |
| 7 · Tray app | WinUI 3 app: live status, profile editor, topology view | Planned |
| 8 · Distribution | Code signing, installer, releases, anti-cheat matrix | Planned |

The dependency graph is in [docs/roadmap.md](docs/roadmap.md).

## Documentation

- [Architecture](docs/architecture.md), with diagrams
- [Policies and profiles](docs/policies.md)
- [Applying profiles](docs/applying.md): commands, undo journal, restore
- [The zSets service](docs/service.md): automatic apply and restore, ETW, pipe protocol
- [Architecture decision records](docs/adr/README.md)
- [Research notes and lab results](docs/research/README.md)
- [Runbooks](docs/runbooks/README.md): baseline measurement, applying a profile, testing a PR build, resetting the system
- [Glossary](docs/glossary.md)
- [Contributing](CONTRIBUTING.md)

## Building from source

Requirements: .NET 10 SDK. Windows is needed to run; Core and its tests also build and run on Linux and macOS.

```bash
dotnet build
dotnet test
dotnet publish src/ZSets.Cli -c Release -r win-x64   # self-contained, trimmed single-file zsets.exe
```

## License

[MIT](LICENSE).
