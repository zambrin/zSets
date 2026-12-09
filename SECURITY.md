# Security and safety

zSets changes how Windows schedules other programs, so it has two kinds of risk: security bugs, and leaving the system
in a changed state. Both are treated as bugs of the highest priority.

## Rules the code follows

1. **No memory access to other processes.** No `ReadProcessMemory`, `WriteProcessMemory`, code injection, hooks or DLL
   loading into other processes.
2. **No drivers and no `SeDebugPrivilege`.** zSets never enables debug privilege. If Windows denies a handle, the process
   is skipped and logged.
3. **Least-privilege handles.** Process handles are opened with the smallest right the API needs
   (`PROCESS_SET_LIMITED_INFORMATION` for CPU Sets, `PROCESS_QUERY_LIMITED_INFORMATION` to read).
4. **Never-touch list.** System-critical and latency-sensitive processes (`csrss`, `dwm`, `audiodg`, `lsass`, `services`,
   `wininit`, `System`, peripheral driver hosts, anti-cheat services) are never changed.
5. **Everything is reversible.** Every change is written to an undo journal on disk before it is applied, and reverted
   when the game exits, when zSets exits, or on the next start after a crash. `zsets restore` reverts by hand.
6. **Read-only by default.** Commands that only read (`topology`, `diag`) never change anything.

See [ADR-0005](docs/adr/0005-non-invasive-by-design.md).

## Reporting a vulnerability

Please use GitHub's **private vulnerability reporting** (Security tab → *Report a vulnerability*) instead of a public
issue. Include the version (`zsets --version`), Windows build and steps to reproduce.

## Undoing everything by hand

See [docs/runbooks/reset-system-state.md](docs/runbooks/reset-system-state.md).
