# 0016. Run as a LocalSystem service that reacts to ETW process events

- **Status:** Accepted
- **Date:** 2026-12-10

## Context

Milestone 6 (issue #16) has to apply a profile when the game starts and undo it when the game exits, without the user
starting `zsets apply` by hand, and without leaving changes behind if the service dies. The plan named a Worker
Service, TraceEvent for ETW and StreamJsonRpc for the tray app's pipe. Constraints found while building it:

- `zsets.exe` is a trimmed, self-contained single file (~11 MB) that the user copies to the lab PC. TraceEvent relies
  on reflection-heavy parsers and ships extra native DLLs; StreamJsonRpc pulls in a large dependency graph. Neither
  is a good fit for a trimmed single file, and the service needs only two events and four calls.
- LocalSystem holds `SeDebugPrivilege`, which ADR-0005 rules out: with it, opening a process would bypass its
  security descriptor.
- A LocalSystem service whose executable lives in a user-writable folder (such as `C:\zsets-lab`) is a privilege
  escalation path.
- The CLI's `zsets apply` and the service must not steer the same processes at the same time.

## Decision

- **One executable.** `zsets.exe` hosts the service (`zsets service run`, a .NET Generic Host with
  `AddWindowsService`). `zsets service install` copies it to `%ProgramFiles%\zSets`, registers the `zSets` service
  (own process, LocalSystem, automatic start, restart 5 s after a crash) and starts it. `uninstall` stops it, which
  restores everything, and removes it.
- **Only two privileges.** The service is registered with required privileges `SeChangeNotifyPrivilege` and
  `SeCreateGlobalPrivilege`; the SCM strips every other privilege from its token, so `SeDebugPrivilege` is gone and
  the service opens processes exactly as an elevated `zsets apply` does.
- **ETW, read directly.** A real-time ETW session (`zSets-ProcessWatch`) on `Microsoft-Windows-Kernel-Process`,
  keyword `WINEVENT_KEYWORD_PROCESS`, through CsWin32 (`StartTrace`, `EnableTraceEx2`, `OpenTrace`, `ProcessTrace`).
  Only the process ID (the first field of ProcessStart and ProcessStop) is read. Events are batched for 250 ms, then
  the service takes one process snapshot (the same `NtQuerySystemInformation` list the CLI uses) and decides. A
  60-second sweep covers events ETW might drop. If the session cannot start, the service polls every 2 s and reports
  `polling` in its status.
- **Decisions in Core.** `ZSets.Core.Watching.AutoApplyController` holds the logic with no Windows call: first enabled
  profile whose game runs in a user session (never session 0) wins; while it runs, every pass releases and applies
  (ADR-0014); when the last game process exits, the journal is restored and deleted. Pause restores at once and
  survives a restart.
- **Own journal, replayed on start.** The service keeps its journal in `%ProgramData%\zSets\journal.json` (the CLI keeps
  its own under `%LOCALAPPDATA%`). On start it restores any journal left by a killed service or a power loss before it
  looks at processes. Entries that cannot be undone are retried when the next session starts and never dropped.
- **Protected state.** `%ProgramData%\zSets` gets a protected ACL: SYSTEM and Administrators full control, Users read.
  Profiles are chosen by name only: shipped ones, or files an administrator puts in `%ProgramData%\zSets\profiles`.
- **Pipe protocol.** `\\.\pipe\zSets` speaks JSON-RPC 2.0, one message per line (the framing of StreamJsonRpc's
  newline-delimited handler, so the tray app may use StreamJsonRpc as a client). Methods: `getStatus`, `setProfiles`,
  `pause`, `resume`. The pipe's ACL allows SYSTEM, Administrators and INTERACTIVE users, and denies NETWORK.
- **No double steering.** `zsets apply` refuses to run while the service has a profile applied; the service leaves a
  session alone while a `zsets apply` holds it (it checks for `Session\<id>\zSets.Apply.Stop`).

## Consequences

- Opening the game applies by itself within about a second (ETW's flush timer); closing it restores, and Steam leaves
  the chain the same way it does under `zsets apply`.
- A killed or crashed service is restarted by the SCM and replays its journal first; if it does not come back,
  `zsets service restore` (elevated) replays it by hand.
- The executable grows by about 1 MB (Generic Host and logging); no reflection-based dependency was added, and the
  trimmed publish stays warning-free.
- Updating the service means running `zsets service install` again from the new build: it stops the old one (which
  restores), copies the new exe and starts it.
- The pipe has four methods today; the tray app (milestone 7) will add more under the same framing.

## Alternatives considered

- **TraceEvent** (`Microsoft.Diagnostics.Tracing.TraceEvent`): full parsers for every provider, but heavy for two
  events and not made for trimming.
- **WMI `Win32_ProcessStartTrace`**: simple, but WMI is slower, polls internally and adds COM interop.
- **Polling only** (the CLI's 2 s re-plan): works, but costs a snapshot every 2 s forever and reacts later.
- **StreamJsonRpc on the server**: same wire format, larger dependency; kept as an option for the client.
- **A separate `zsets-service.exe`**: a second file to copy and keep in step for no gain.
- **Running from the folder the user copied zsets.exe to**: simplest, but a user-writable LocalSystem binary.
