# Resetting the system state

Use this if anything looks changed after zSets ran. Each step is safe to run even if nothing changed.

## 1. Let zSets undo its own changes

```powershell
zsets status    # is a profile applied, and what would be undone?
zsets restore   # stops a holding zsets apply and replays the undo journal
```

This replays the undo journal (`%LOCALAPPDATA%\zSets\journal.json`): priorities, EcoQoS, CPU Sets and the session
power plan. Exit code 3 means some entries could not be undone (usually an elevated process seen from
a normal terminal): run `zsets restore` again from an elevated terminal. See [applying.md](../applying.md).

## 2. Power plan

`zsets power` shows the active plan; `· created by zSets` means a session plan is still active, and `zsets restore`
puts your plan back. Leftover copies are named `zSets session (<profile>)` in `powercfg /list`; delete one with
`powercfg /delete <guid>` once another plan is active.

Check which plan is active:

```powershell
powercfg /getactivescheme
```

If it is not the plan you use (usually Balanced, `381b4222-f694-41f0-9685-ff5bb260df2e`):

```powershell
powercfg /setactive SCHEME_BALANCED
```

Last resort, which resets **every** power plan to Windows defaults and deletes custom plans:

```powershell
powercfg -restoredefaultschemes
```

## 3. Processes

CPU Sets, priority and EcoQoS live only as long as each process. Restarting the affected apps, or signing out, clears
them. A reboot clears everything zSets can change except the power plan.

## 4. System Restore

A restore point named "before zSets" exists on the lab machine (Control Panel → Recovery → Open System Restore).
zSets never needs it, but it is there.
