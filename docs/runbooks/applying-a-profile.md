# Applying a profile in the lab

Goal: measure a zSets profile on the CS2 benchmark map against the stock baseline, under the conditions of
[baseline-cs2-presentmon.md](baseline-cs2-presentmon.md). Every change is undone at the end of each configuration.

## Before the first run

1. Fixed conditions exactly as in the baseline (1280x960 low, VSync off, Reflex On + Boost, same background apps).
2. Turn on **Do Not Disturb** in Windows (notifications pop up on the game's cores and skew the 1% low).
3. Check nothing is left from an earlier session:

   ```powershell
   zsets status
   ```

## Configurations

| Config name | In-game "Game CPU usage" | zSets | Compared with |
| --- | --- | --- | --- |
| `stock` | No preference | off | (baseline) |
| `onlyp` | Only P-cores | off | (baseline, config E) |
| `inverse` | No preference | `zsets apply cs2-inverse` | `stock` |
| `game` | No preference | `zsets apply cs2-game` (whole chain: Steam, helpers, cs2) | `stock` and `onlyp` (H8, ADR-0014) |
| `game-exe` | No preference | `zsets apply cs2-game-exe` (cs2.exe alone, as before ADR-0014) | `game` |
| `inverse-game` | No preference | `zsets apply cs2-inverse-game` | `stock` and `onlyp` |

## Each configuration

1. Start CS2 and let it sit in the menu for 1 minute.
2. In a **normal** PowerShell window (not admin), apply the profile and leave the window open:

   ```powershell
   C:\zsets-lab\builds\<build>\zsets.exe apply cs2-inverse
   ```

   Check the output: the `Chain` line should read `steam.exe (…) [launcher] → cs2.exe (…)` with the web helpers; if it
   says `none` or warns about no known launcher, CS2 was not started from Steam. `Result:` should show the processes as `applied`; `access denied` on a few elevated processes
   is expected. With the Game policy, `cs2` must show `CPU Set → GAME (16): applied`.
3. In an **admin** PowerShell, run the measurement script with the config name:

   ```powershell
   C:\zsets-lab\tools\bench-cs2.ps1 -Config inverse -Runs 3
   ```

4. Go back to the zsets window and press **Enter**. It prints `Restore: N restored` and exits with code 0.
5. `zsets status` must say "No zSets changes are active".

A CS2 restart between configurations is not needed for background changes, but the Game policy's CPU Set stays on
`cs2.exe` until it is restored or the game exits: restore before switching configurations.

## Scripted runs

For unattended runs, `--duration` restores by itself:

```powershell
Start-Process C:\zsets-lab\builds\<build>\zsets.exe -ArgumentList 'apply','cs2-game','--duration','600'
```

`zsets restore` from any terminal stops a holding `zsets apply` (it restores on its way out).

## If something goes wrong

Send the output of `zsets diag` (a zip in the current folder) and see
[reset-system-state.md](reset-system-state.md).
