# Plan: milestone 5 · Applier and CLI

**Goal:** carry out engine plans on the real system, reversibly, and give the user commands to drive and inspect it
(issue #15).

**Done when:** Inverse is applied and undone with no residue, the Game policy is validated on CS2, and `--dry-run`
prints actions without changing anything.

## Steps

1. **Process control seam** — `IProcessControl` in `ZSets.Core.Applying`: identify (pid + creation time), get/set
   default CPU Sets, power throttling and priority class. Pure Core code stays testable with a fake.
2. **Journal** — `Journal` JSON schema 1 with polymorphic entries (`cpuSets`, `ecoQoS`, `priority`), `FileJournalStore`
   (temp + flush + rename), `JournalSession` saving on every add/remove.
3. **Applier** — read, record, change; remove the entry on failure; skip on access denied; never raise a priority;
   remember handled processes so re-planning only opens new ones.
4. **Restorer** — newest first; only if the process is the same instance and still holds zSets' value; keep failures.
5. **Win32** — `Win32ProcessControl` with CsWin32: `OpenProcess` with minimal rights, `GetProcessTimes`,
   `Get/SetProcessDefaultCpuSets`, `Get/SetProcessInformation(ProcessPowerThrottling)`, `Get/SetPriorityClass`.
6. **CLI** — `zsets apply` (hold, `--detach`, `--duration`, `--dry-run`), `restore`, `status`, `diag`; logs and journal
   under `%LOCALAPPDATA%\zSets`; Ctrl+C / close / shutdown restore.
7. **Tests** — Core tests with the fake (no residue, write-ahead, PID reuse, access denied, changed by others); Windows
   tests on a throwaway `ping.exe` child in CI; CI smoke for the new commands.
8. **Docs** — ADR-0013, [applying.md](../applying.md), lab runbook, README, architecture.

## Out of scope

- Power plan (milestone 4, #14): adds its own journal entry kinds.
- Automatic detection by ETW and a service (milestone 6).
- CPU Sets of the game's child processes and per-thread CPU Sets.

## Lab follow-ups

- H8: `cs2-game` vs CS2's own "Only P-cores" (baseline 662/222 no preference, 687/232 only P-cores, avg / 1% low).
- Inverse vs stock on the same map and settings.
