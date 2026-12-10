# Service checks on the lab machine

Checks the "done when" of issue #16 on the real i7-14700K: opening CS2 applies by itself, closing it undoes, and
killing the service mid-session leaves no residue.

## Before you start

- A build from the PR in `C:\zsets-lab\builds\<folder>\zsets.exe`.
- An **elevated** PowerShell in that folder.
- No `zsets apply` running (`.\zsets.exe status`).

## 1. Install with the CS2 Game profile

```powershell
.\zsets.exe service install cs2-game
```

Expect `Installed and started`, then `State Idle`, `Detection etw`, `Profiles cs2-game`.

## 2. Open and close the game

1. Start CS2 from Steam and wait for the main menu.
2. `.\zsets.exe service status` → `State Active`, `Applied cs2-game`, `Game cs2.exe (<pid>)`, a journal count.
3. Optional: Process Lasso or `zsets plan cs2-game` to see the chain on P-cores.
4. Quit CS2. Within a couple of seconds `.\zsets.exe service status` → `State Idle`, no journal.
5. `Get-Content "$env:ProgramData\zSets\logs\service-*.log" -Tail 60` shows `session started` and `session ended`
   with every entry `restored` or `process exited`.

## 3. Kill the service mid-session

1. Start CS2 again; wait for `State Active`.
2. Kill the service process: `Stop-Process -Name zsets -Force` (only the service runs from Program Files; check with
   `Get-Process zsets | Select-Object Id, Path`).
3. The SCM restarts it after 5 s. The log shows `recovered a journal left by an earlier run`, then a new
   `session started` because the game is still open.
4. Quit CS2 → `session ended`; `Test-Path "$env:ProgramData\zSets\journal.json"` is `False`.

## 4. Stop and clean up

```powershell
.\zsets.exe service stop          # restores if a game is open
.\zsets.exe service uninstall     # removes the service and C:\Program Files\zSets
```

If anything looks left over, follow [reset-system-state.md](reset-system-state.md); `zsets service restore`
(elevated, service stopped) replays the service journal by hand.
