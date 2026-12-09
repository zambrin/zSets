# Baseline: CS2 benchmark map with PresentMon

Goal: numbers for **stock Windows, zSets off**, that every later policy is compared with. Nothing here changes the
system.

## One-time setup

1. **PresentMon (console).** Download the newest `PresentMon-2.x.y-x64.exe` from
   [GameTechDev/PresentMon releases](https://github.com/GameTechDev/PresentMon/releases) and save it as
   `C:\zsets-lab\tools\PresentMon.exe`. (CapFrameX is optional; it uses PresentMon underneath.)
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

Do **3 runs** (5 is better). For each run `N`:

1. In CS2: Play → Workshop Maps → **CS2 FPS BENCHMARK** → Go.
2. As soon as the map loads, in an **admin** PowerShell:

   ```powershell
   C:\zsets-lab\tools\PresentMon.exe --process_name cs2.exe `
     --output_file C:\zsets-lab\bench\cs2-stock-runN.csv `
     --delay 5 --timed 60 --terminate_after_timed --v2_metrics --no_console_stats
   ```

   This waits 5 seconds and records 60 seconds of frames.
3. When the map ends, open the console (`` ` `` key) and copy the result lines (average FPS and P1) into
   `C:\zsets-lab\bench\cs2-stock-runN.txt`.
4. Go back to the main menu, wait 30 seconds, next run.

## What to send

Zip `C:\zsets-lab\bench\` and send it in the chat, together with the fixed conditions above. The lab milestone turns
the CSVs into:

| Metric | From |
| --- | --- |
| Average FPS | `1000 / mean(MsBetweenPresents)` |
| 1% low FPS | Average FPS of the slowest 1% of frames |
| p99 frame time | 99th percentile of `MsBetweenPresents` |
| CPU-bound share | Share of frames where `MsCPUBusy` is close to the frame time |
| Run-to-run noise | Spread between the runs; a policy must beat it to count |

## Optional: CPU trace

For hypotheses H1 and H2, one 30-second trace during the map (large file, compress before sending):

```powershell
wpr -start CPU -filemode
# ... 30 seconds of the benchmark map ...
wpr -stop C:\zsets-lab\bench\cs2-stock.etl
```
