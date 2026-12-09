## Summary

<!-- What changes and why. Link the issue: "Closes #n". -->

## How it was tested

- [ ] `dotnet test` passes (CI `build` check is green)
- [ ] Tested on real hardware (say which CPU and which command), or not needed

## Safety checklist

- [ ] Nothing in this PR enables `SeDebugPrivilege`, injects code, or reads/writes another process's memory
- [ ] Any system change (CPU Sets, priority, EcoQoS, power plan) is recorded in the undo journal and reverted on exit
- [ ] Protected and never-touch processes (`audiodg`, `dwm`, `csrss`, anti-cheat services) are left alone

## Docs

- [ ] New decision → new ADR in `docs/adr/`
- [ ] User-visible behavior → README or runbook updated
