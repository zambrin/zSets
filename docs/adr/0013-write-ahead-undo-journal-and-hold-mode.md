# 0013. Apply through a write-ahead undo journal and hold by default

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

Milestone 5 makes the first real changes to the system: default CPU Sets, EcoQoS and priority class on processes zSets
did not start. ADR-0005 asks that everything be reversible and ADR-0006 asks for an undo journal shared with the power
milestone. A change can be lost in three ways: zsets crashes or the PC loses power between the change and its record,
Windows reuses a process ID for a different process before restore, or another tool (or the user) changes the same
setting after zSets did.

## Decision

- **Write-ahead journal.** For every action the applier reads the current value, writes a journal entry holding the old
  and the new value to disk (temporary file, flush, rename), and only then makes the change. A failed change removes
  its entry again. Restoring a value that was never changed is harmless, so a crash at any point leaves a journal that
  `zsets restore` can replay.
- **Process identity = process ID + creation time.** Every Windows call checks the creation time before it acts, so a
  reused process ID is reported as "process exited" and never touched.
- **Restore only what is still ours.** An entry is undone only if the process still holds the value zSets set;
  otherwise it is reported as "changed by something else" and left alone. Entries that fail (access denied) stay in
  the journal for a later `zsets restore`; the journal file is deleted once every entry is settled.
- **Never raise a priority.** The applier only lowers priority classes; a process already at or below the target is
  left as it is and nothing is recorded.
- **Hold by default.** `zsets apply` stays running, re-plans every 2 seconds (so a game started or restarted later is
  picked up), and restores on Enter, Ctrl+C, closing the window, log off or shutdown. `--detach` applies once and
  leaves the changes until `zsets restore`; `--duration` restores after a fixed time for scripted benchmark runs.
- **One applying zsets at a time.** A named event (`Local\zSets.Apply.Stop`) is both the lock and the stop signal:
  `zsets restore` sets it, and the holding zsets restores and exits.
- **Handles stay short.** Each call opens the process with the smallest rights (ADR-0005, rule 4), does one thing and
  closes it. A process handled once is not opened again while it keeps running, so the game sees one short handle per
  session.
- The journal is JSON (`%LOCALAPPDATA%\zSets\journal.json`, schema 1) with one entry kind per change (`cpuSets`,
  `ecoQoS`, `priority`). The power milestone adds its own kinds.

## Consequences

- A crash mid-session is recoverable with one command, and the journal can be read by a person.
- Processes started while `--detach` is in effect are not steered; holding mode (and later the service, milestone 6)
  covers them.
- Changes that something else made after zSets survive a restore. That is deliberate: zSets never fights another tool.
- Each journal save is a small synchronous disk write; with tens of processes that costs milliseconds, once per
  process.

## Alternatives considered

- **Record after the change.** Simpler, but a crash between the change and the record leaves a change nobody knows
  about.
- **Restore by process name.** Breaks on process ID reuse and on several instances of one app.
- **Apply once and exit by default.** Easy to forget that changes are active; holding makes the session visible and
  ties it to a window the user closes.
