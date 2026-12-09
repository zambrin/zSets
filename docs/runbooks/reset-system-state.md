# Resetting the system state

Use this if anything looks changed after zSets ran. Each step is safe to run even if nothing changed.

## 1. Let zSets undo its own changes

From milestone 5 on:

```powershell
zsets restore
```

This replays the undo journal: power plan, priorities, EcoQoS and CPU Sets of background processes.

## 2. Power plan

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
