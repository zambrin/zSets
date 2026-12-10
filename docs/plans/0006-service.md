# Plan: milestone 6 · Service and detection

**Goal:** apply profiles automatically when a game starts and undo them when it exits (issue #16).

**Done when:** opening the game applies by itself, closing undoes, and killing the service mid-session and restarting
it leaves no residue.

## Steps

1. **Controller in Core** — `ZSets.Core.Watching.AutoApplyController`: snapshot in, start/update/end session out;
   reuses `PolicyEngine`, `Applier` (with `Release`, ADR-0014) and `Restorer`. Pause, resume, profile changes,
   leftover journal recovery, entries kept when they cannot be undone.
2. **Settings and pipe protocol in Core** — `ServiceConfig` (`service.json`), `ServiceRpc` (JSON-RPC 2.0, one message
   per line) with `IServiceApi`.
3. **ETW in Win32** — `ProcessEventWatcher`: real-time session on Microsoft-Windows-Kernel-Process through CsWin32,
   replaces a leftover session of the same name.
4. **SCM in Win32** — `ServiceInstaller`: create with description, restart-on-crash and required privileges; delete.
5. **Service project** — `ZSets.Service`: Generic Host with `AddWindowsService`, `WatchService` loop (debounce 250 ms,
   60 s sweep, polling fallback), `PipeServer` with its ACL, `%ProgramData%\zSets` with a protected ACL, profile
   catalog by name.
6. **CLI** — `zsets service run | install | uninstall | start | stop | status | use | pause | resume | restore`;
   `zsets apply` refuses while the service applies.
7. **Tests** — Core tests for the controller and protocol; Windows tests for the ETW watcher (ping.exe) and the pipe
   server; CI installs the real service on the runner and drives it.
8. **Docs** — ADR-0016, [service.md](../service.md), lab runbook, architecture, README.

## Out of scope

- Power plan in the service (milestone 4 lands separately; the hook goes into the controller after both merge).
- The tray app and any pipe method it needs beyond status, profiles and pause (milestone 7).
- Signed installer (milestone 8).
