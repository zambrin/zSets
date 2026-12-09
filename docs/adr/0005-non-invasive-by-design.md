# 0005. Stay non-invasive: no memory access, no drivers, no debug privilege

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

zSets runs next to games protected by anti-cheat systems (Battlefield 6 uses EA Javelin with a kernel component; CS2
uses VAC). Anti-cheats look for handles with memory rights, debug privilege, injected modules and unsigned drivers.
Being mistaken for a cheat could get a user banned.

## Decision

zSets only uses documented user-mode APIs that Windows components and Task Manager also use, with these rules:

1. Never `ReadProcessMemory`, `WriteProcessMemory`, `CreateRemoteThread`, hooks or DLL injection.
2. Never install or load a driver.
3. Never enable `SeDebugPrivilege`. A process that denies access is skipped and logged.
4. Open processes with the smallest right: `PROCESS_SET_LIMITED_INFORMATION` to set CPU Sets and power throttling,
   `PROCESS_QUERY_LIMITED_INFORMATION` to read; `PROCESS_SET_INFORMATION` only where priority class requires it, and
   never on the game.
5. Close handles right after use; hold none on the game during play.
6. Read-only commands open no process handle at all.
7. The Game policy on a kernel anti-cheat title is tested only after code signing and outside ranked play.

## Consequences

- Some processes (protected services, anti-cheat) cannot be steered; that is accepted.
- The Inverse policy becomes the safe default because it never touches the game.
- The PR template carries a safety checklist that reviews these rules on every change.
