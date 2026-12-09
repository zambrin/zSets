# Testing a pull request build

Every pull request builds `zsets.exe` on GitHub Actions.

On the lab machine builds live in `C:\zsets-lab\builds\<UTC timestamp>_<commit>\`, for example
`builds\2026-12-09_1756Z_e3cda7a\zsets.exe`. The agent publishes the same commit with the same settings as CI and copies
it there with a `SHA256.txt`; the steps below are for doing it by hand.

1. Open the pull request → **Checks** → **ci** → the run's **Summary** page.
2. Under **Artifacts**, download `zsets-<commit>`. It is a zip with `zsets.exe` inside.
3. Unzip into `C:\zsets-lab\builds\<UTC timestamp>_<commit>\`. Windows SmartScreen may warn because the exe is not signed yet
   (code signing comes in milestone 8): choose *More info → Run anyway* only for builds from this repository.
4. Run the command the pull request asks for, in a normal PowerShell unless the PR says admin is needed.
5. Check the build: `.\zsets.exe --version` prints the version and a commit hash. On pull request builds that hash is
   GitHub's temporary merge commit, so it differs from the `<commit>` in the artifact name; that is expected.
6. Send the output (or the files the PR asks for) back in the pull request or chat.

## Milestone 3 check (policy engine)

```powershell
.\zsets.exe profiles
.\zsets.exe plan cs2-inverse-game
.\zsets.exe plan cs2-game-nosmt
```

Run them with CS2 closed, then again with CS2 open at the main menu. Pass when: the game cores and background cores match
the table in [policies.md](../policies.md#layouts-on-the-i7-14700k); `cs2` shows up as "running as" with only a CPU Set
action (never EcoQoS or priority); `audiodg`, `dwm`, `csrss` and your peripheral software are under "Left alone"; nothing
asked for admin rights. Nothing is changed by these commands.

## Milestone 1 check

```powershell
.\zsets.exe topology
.\zsets.exe topology --out C:\zsets-lab\topology-i7-14700K.json
```

To look at a saved snapshot again, or one from another machine: `.\zsets.exe topology --from <file.json>`.

Pass when the "Logical to physical map" block is identical to Coreinfo's "Logical to Physical Processor Map", there are
three shared L2 clusters of four E-cores, and no command asked for admin rights.
