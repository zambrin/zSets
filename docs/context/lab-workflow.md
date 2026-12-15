# Lab workflow

The reference machine is the maintainer's i7-14700K PC (8P + 12E, Windows 11 build 26300, RTX 5070 Ti, 480 Hz).
Inventory: [lab-machine note](../research/2026-12-09-lab-machine.md). Agents reach it through Remote Control or folder
access on `C:\zsets-lab`; the two are exclusive (stop one before using the other).

## Folders on the lab PC

| Path | Contents |
| --- | --- |
| `C:\zsets-lab\builds\<UTC yyyy-MM-dd_HHmmZ>_<sha7>\` | `zsets.exe`, `SHA256.txt` and the check script for that PR |
| `C:\zsets-lab\tools\` | PresentMon 2.6.1 (tool of record), lab scripts, MouseTester, ADK WPT |
| `C:\zsets-lab\profiles\` | Lab-only profiles |
| `C:\zsets-lab\bench\`, `outputs\` | Raw benchmark CSVs and script outputs (never in the repo) |

Files written there by Windows tools are often UTF-16.

## Getting a build to the PC

The CI artifact cannot be downloaded from the agent container (blob host blocked), so the agent publishes the same
commit itself (same `dotnet publish` command as the CI `build` job, ~12 MB single file) and copies it
to the builds folder above with a small `*-checks.ps1` script (`-Step` per stage, ASCII only).

## Who runs what

- Read-only commands: the agent runs them itself over Remote Control and records the result.
- System changes, elevation, reboots and anything with the game in focus: give the maintainer complete step-by-step
  command lines with the folders, and let them run it.
- Benchmarks: the maintainer runs `tools/lab/bench-cs2.ps1` in an admin PowerShell (warm-up run first, then 3 runs
  per config, interleaved like A B C A B C) and sends the bench folder. Do not automate CS2 itself.

## Writing results down

Each experiment ends as a note in [docs/research/](../research/README.md) and an update of
[hypotheses.md](../research/hypotheses.md), then a line in [findings.md](findings.md). Runbooks for repeated checks
live in [docs/runbooks/](../runbooks/README.md).
