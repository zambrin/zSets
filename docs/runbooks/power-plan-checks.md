# Power plan checks

Proves the issue #14 rule: close, kill and reboot all end with your original plan active and no `zSets session` plan
left. Use a PR build (see [testing-a-pr-build.md](testing-a-pr-build.md)) and an **elevated** PowerShell in the build
folder. Each check starts from your normal plan.

Before each check:

```powershell
powercfg /getactivescheme          # note the GUID: this is your plan
.\zsets.exe power cs2-game-power    # read-only: current values and what the profile changes
```

## 1. Game exits while holding

1. `.\zsets.exe apply cs2-game-power`, then start CS2 from Steam.
2. Within ~2 s the console prints `power plan: zSets session (cs2-game-power) active`. `powercfg /getactivescheme`
   shows the copy; `.\zsets.exe power` shows `CPMINCORES1 100`.
3. Quit CS2. The console prints `power plan: back to ...`. Your plan is active again and `powercfg /list` has no
   `zSets session` entry. `zsets apply` keeps holding.
4. Press Enter. Expected: `Restore: ...` and exit code 0.

## 2. Close (Enter, Ctrl+C, closing the window)

Repeat step 1-2, then stop zsets with Enter, then again with Ctrl+C, then by closing the window. Each time, while CS2
still runs, your plan must be back and the copy gone.

## 3. Kill

1. Steps 1-2 of check 1.
2. Kill `zsets.exe` in Task Manager. The copy stays active (expected: nothing runs after a kill).
3. `.\zsets.exe status` lists the `power plan` entry. Run `.\zsets.exe apply cs2-game-power` again: it prints
   `Undoing 1 change(s) left by an earlier session` first. Or run `.\zsets.exe restore`.

## 4. Reboot

1. Steps 1-2 of check 1, then reboot without stopping zsets.
2. After logon a console window flashes (`zsets restore` from `RunOnce`). Windows starts `Run`/`RunOnce` entries
   with a delay: on the lab machine it ran about a minute after the desktop appeared (2026-12-10: logon, then
   `restore ... restored` at 06:39:22Z), so check after that.
3. `powercfg /getactivescheme` shows your plan, `powercfg /list` has no `zSets session`, `.\zsets.exe status` shows
   no changes.

If anything is left: [reset-system-state.md](reset-system-state.md).
