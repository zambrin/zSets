# 0014. Treat the game's process chain as one unit

- **Status:** Accepted
- **Date:** 2026-12-10

## Context

Until now "the game" was the processes whose image name matched the profile's `executables` (`cs2.exe`). The CS2 lab
of 2026-12-09/10 ([research note](../research/2026-12-09-cs2-zsets-policies.md)) showed why that is not enough:

- The game calls its launcher synchronously. With Steam confined to the E-cores, CS2 hitched for 20-55 ms and its
  0.1% low fell by 49%. PR #24 added `steam*` to the built-in never-touch list as a stopgap, which only fixes Steam.
- Inverse with Steam left free was the best zSets result (1% low 225.8 vs 218.6 stock).
- The Game policy only ever moved `cs2.exe`, never its launcher and helpers, so it has not been tried the way tools such
  as Process Lasso show the game: as a tree (`steam.exe → cs2.exe` and their children).
- Default CPU Sets are not inherited by child processes (H3, #8), so children have to be found and set one by one.

## Decision

From the game processes, zSets builds the **game chain** on every plan:

1. **Up.** Follow parent process IDs. The walk stops *at* a known launcher and includes it (`steam`,
   `EpicGamesLauncher`, `Battle.net`, `EADesktop`, `EALauncher`, `GalaxyClient`, `UbisoftConnect`, `upc`,
   `RiotClientServices`, `XboxPcApp`, `GameLaunchHelper`, plus the profile's `chain.launchers`). It stops *before*
   shell and session processes (`explorer`, `sihost`, `userinit`, `winlogon`, `wininit`, `services`, `svchost`,
   `csrss`, `smss`, `RuntimeBroker`, Start and shell hosts) and before any process in another session. Processes between
   the game and that ceiling (bootstrappers) join as ancestors.
2. **Launcher tree.** When the walk ends at a launcher, the launcher's other descendants join too
   (`steamwebhelper.exe`, which draws the overlay). A profile can turn this off with `chain.includeLauncherTree`.
3. **Down.** Every descendant of the game joins.
4. **PID reuse.** A parent counts only when it was created before the child. Windows keeps a child's parent ID after
   the parent exits, and the ID may then belong to a newer, unrelated process.

The chain takes the game's side of every policy:

| Policy | Game chain | Other processes in the game's session |
| --- | --- | --- |
| Game | Default CPU Set = game cores, nothing else | Untouched |
| Inverse | Untouched | Background cores, EcoQoS, priority |
| Inverse + Game | Game cores | Background cores, EcoQoS, priority |

Rules that stay:

- The never-touch list still wins, with one exception: the `GameClients` category (`steam*`) only means "never move to
  the background". A game client inside the chain may get the game's cores. Outside a chain (game not running) Steam
  stays protected, so the stopgap of PR #24 stays as a safety net.
- The profile's own `neverTouch` wins inside the chain as well.
- Chain members only ever get a CPU Set: no EcoQoS, no priority change (ADR-0005).

The process list comes from `NtQuerySystemInformation(SystemProcessInformation)`, which gives parent IDs and creation
times without opening any process (ADR-0005, rule 6).

Launchers are shared between games and outlive them, so while holding, the applier **releases** changes as soon as a
running process leaves the side it was set for: Steam's CPU Set goes back when the game exits, and a process that was
moved to the background goes back to normal when it joins the chain. Releases use the undo journal and the same
"only if the value is still ours" rule as `zsets restore` (ADR-0013).

## Consequences

- Inverse protects whatever launcher starts the game, not only Steam, without a fixed list per store.
- The Game policy moves the launcher and its helpers with the game. Whether that beats moving `cs2.exe` alone is
  measured in the lab (#25).
- A game started from a terminal or an IDE takes that terminal or IDE into its chain (everything below `explorer`).
  The plan report prints the chain and warns when no known launcher was found.
- Children are found by the 2 s re-plan of `zsets apply`; event-driven detection stays in #16.
- `chain.enabled: false` gives back the old behavior, for comparison runs.

## Alternatives considered

- **Keep a fixed list of launcher names on never-touch.** Works for Inverse only, and never lets Game move the launcher.
- **Stop at the first parent.** Misses bootstrappers (`launcher.exe → game.exe`) and the launcher's helpers.
- **Walk up to the session root.** Would put `explorer.exe`, and with it the whole desktop, in the chain.
- **Toolhelp snapshots.** Gives parent IDs but no creation times, so PID reuse cannot be detected without opening
  every process.
