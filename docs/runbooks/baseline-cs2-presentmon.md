# Baseline: CS2 benchmark map with PresentMon

Goal: numbers for **stock Windows, zSets off**, that every later policy is compared with. Nothing here changes the
system.

## One-time setup

1. **PresentMon (console).** Download the newest `PresentMon-2.x.y-x64.exe` from
   [GameTechDev/PresentMon releases](https://github.com/GameTechDev/PresentMon/releases) and save it as
   `C:\zsets-lab\tools\PresentMon.exe`. Copy `tools/lab/bench-cs2.ps1` next to it.
2. **Benchmark map.** In Steam, open the CS2 Workshop, search for **"CS2 FPS BENCHMARK"** by *Angel*, and subscribe.
   Write down the map's "Updated" date: it goes in every result.
3. **CS2 launch options** (Steam → CS2 → Properties): `-console`. This opens the developer console where the map prints
   its result.
4. **Folders:** create `C:\zsets-lab\bench\` for CSVs and logs. These files stay outside the repository.

## Fixed conditions (write them down once)

Keep these identical for every run of every configuration:

- Same CS2 video settings. Prefer a **CPU-bound** setup: native resolution is fine, but use low/medium settings so
  the GPU is not the limit. Note resolution, preset, NVIDIA Reflex mode, `fps_max` (use `fps_max 0` for uncapped).
- Same background apps open: Steam, Discord, one browser window, Spotify paused, peripheral software. Do not open or
  close anything between runs.
- Power plan: stock Balanced. Game Mode, Game Bar and HAGS as they are now (on). Overlays off.
- Machine idle for 2 minutes after boot before the first run. Let CS2 sit in the menu for 1 minute after launching.
- Record whether VBS is on: `msinfo32` → System Summary → "Virtualization-based security".

## Each run

The script `tools/lab/bench-cs2.ps1` does the PresentMon part and names everything consistently. On the lab machine it
is at `C:\zsets-lab\tools\bench-cs2.ps1`. In an **admin** PowerShell:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
C:\zsets-lab\tools\bench-cs2.ps1 -Config stock -Runs 3
```

For each run it asks you to start the map, waits `-Delay` seconds (5), records `-Seconds` seconds (60) of `cs2.exe`
frames, asks you to paste the map's console result, and prints average FPS, 1% low and p99 frame time. Between runs,
go back to the main menu and wait 30 seconds. Results go to `C:\zsets-lab\bench\<UTC timestamp>_cs2_<config>\`
with `conditions.txt` (fill in the map version and video settings), `runN.csv`, `runN.txt` and `summary.csv`.

By hand, each run is:

```powershell
C:\zsets-lab\tools\PresentMon.exe --process_name cs2.exe `
  --output_file C:\zsets-lab\bench\cs2-stock-runN.csv `
  --delay 5 --timed 60 --terminate_after_timed --v2_metrics --no_console_stats
```

## Why PresentMon and not CapFrameX

Both measure the same thing: CapFrameX records through PresentMon. PresentMon's console exe is the tool of record here
because it runs from a script with fixed parameters, writes plain CSV that the analysis tool (#5) and later
`zsets` can read, and needs no UI clicks that could vary between runs. CapFrameX is still handy to look at frame-time
graphs; use it as a viewer, not for the runs that go into results.

## What to send

Zip `C:\zsets-lab\bench\` and send it in the chat, together with the fixed conditions above. The lab milestone turns
the CSVs into:

| Metric | From (PresentMon 2.x `--v2_metrics` columns) |
| --- | --- |
| Average FPS | `1000 / mean(FrameTime)` |
| 1% low FPS | `1000 / mean` of the slowest 1% of `FrameTime` |
| p99 frame time | 99th percentile of `FrameTime` |
| CPU vs GPU limit | `CPUBusy` against `GPUBusy` per frame |
| Run-to-run noise | Spread between the runs; a policy must beat it to count |

Note: the map's own "P1" in the console covers the whole map and is computed differently, so it does not match
PresentMon's 1% low over the 60-second window. Compare like with like.

**Use VSync off (NVIDIA Control Panel "Use the 3D application setting", in-game VSync off) for zSets measurements.**
With G-Sync + VSync on, the frame rate is held under the monitor's refresh rate, so CPU-side gains do not show.

## Optional: CPU trace

For hypotheses H1 and H2, one 30-second trace during the map (large file, compress before sending):

```powershell
wpr -start CPU -filemode
# ... 30 seconds of the benchmark map ...
wpr -stop C:\zsets-lab\bench\cs2-stock.etl
```
