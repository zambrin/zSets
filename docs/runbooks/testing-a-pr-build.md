# Testing a pull request build

Every pull request builds `zsets.exe` on GitHub Actions. To try it on the lab machine:

1. Open the pull request → **Checks** → **ci** → the run's **Summary** page.
2. Under **Artifacts**, download `zsets-<commit>`. It is a zip with `zsets.exe` inside.
3. Unzip into `C:\zsets-lab\builds\<commit>\`. Windows SmartScreen may warn because the exe is not signed yet
   (code signing comes in milestone 8): choose *More info → Run anyway* only for builds from this repository.
4. Run the command the pull request asks for, in a normal PowerShell unless the PR says admin is needed.
5. Check the build: `.\zsets.exe --version` prints the version and a commit hash. On pull request builds that hash is
   GitHub's temporary merge commit, so it differs from the `<commit>` in the artifact name; that is expected.
6. Send the output (or the files the PR asks for) back in the pull request or chat.

## Milestone 1 check

```powershell
.\zsets.exe topology
.\zsets.exe topology --out C:\zsets-lab\topology-i7-14700K.json
```

Pass when the "Logical to physical map" block is identical to Coreinfo's "Logical to Physical Processor Map", there are
three shared L2 clusters of four E-cores, and no command asked for admin rights.
