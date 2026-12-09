# CS2 baseline on the lab machine (2026-12-09)

First stock measurement, zSets off. Experiment issue: #3. Raw files: `C:\zsets-lab\bench\2026-12-09_1806Z_cs2_stock\`
and `...\2026-12-09_1816Z_cs2_stock\` on the lab machine.

## Conditions

| Item | Value |
| --- | --- |
| Map | CS2 FPS BENCHMARK (Workshop, updated Feb 1, 08:40) |
| Resolution | 1920×1440, borderless fullscreen; present mode "Hardware Composed: Independent Flip" |
| Video settings | Low preset (shaders, textures, shadows, particles, AO, parallax low; dynamic shadows on; 16× AF; no MSAA; FSR off) |
| Latency | NVIDIA Reflex On + Boost (`r_low_latency 2`), `fps_max 1000` |
| Windows | 11 Pro build 26300, VBS running, Balanced power plan, Game Mode / Game Bar / HAGS on |
| Game CPU usage | "No preference" (not "Prefer P-cores" / "Only P-cores"). This choice is not stored in the CS2 config files |
| Capture | PresentMon 2.6.1, `--v2_metrics`, 60 s per run starting 5 s after the map loads, 3 runs per configuration |

Three configurations, all stock:

- **A** — G-Sync on, VSync on in the NVIDIA Control Panel (VSync off in game).
- **B** — G-Sync on, NVIDIA Control Panel VSync "Use the 3D application setting", VSync off in game.
- **C** — as B, at **1280×960** (to move the limit to the CPU).

## Results

PresentMon, 60-second window, `FrameTime`:

| Config | Run | Frames | Avg FPS | 1% low | 0.1% low | p99 frame time | Mean CPUBusy | Mean GPUBusy |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A (VSync on) | 1 | 23,057 | 384.3 | 181.1 | 161.0 | 5.31 ms | 2.41 ms | 1.36 ms |
| A | 2 | 23,093 | 384.9 | 182.2 | 162.1 | 5.28 ms | 2.41 ms | 1.35 ms |
| A | 3 | 23,176 | 386.3 | 184.4 | 165.9 | 5.24 ms | 2.39 ms | 1.35 ms |
| B (VSync off) | 1 | 38,221 | 637.0 | 227.8 | 205.6 | 4.19 ms | 1.28 ms | 1.28 ms |
| B | 2 | 37,820 | 630.4 | 224.0 | 200.2 | 4.26 ms | 1.31 ms | 1.29 ms |
| B | 3 | 37,630 | 627.2 | 224.1 | 204.5 | 4.27 ms | 1.32 ms | 1.29 ms |
| C (960, VSync off) | 1 | 39,892 | 664.9 | 223.2 | 196.4 | 4.27 ms | 1.43 ms | 1.00 ms |
| C | 2 | 39,825 | 663.7 | 221.6 | 181.5 | 4.25 ms | 1.43 ms | 0.99 ms |
| C | 3 | 39,479 | 658.0 | 222.5 | 202.1 | 4.30 ms | 1.44 ms | 1.00 ms |

The map's own console result (whole map, its own P1 definition):

| Config | Run 1 | Run 2 | Run 3 |
| --- | --- | --- | --- |
| A | 389.5 avg / 249.6 P1 | 390.7 / 247.1 | 391.6 / 237.8 |
| B | 677.6 / 252.5 | 673.2 / 237.0 | 675.4 / 249.2 |
| C | 703.0 / 244.5 | 721.0 / 256.4 | 698.7 / 240.9 |

## Findings

1. **Config A is capped by the display.** With G-Sync + VSync + Reflex, the frame rate sits just under the monitor's
   refresh rate (~385–390 FPS). CPU work per frame looks larger only because the CPU waits inside the frame. A cap hides
   CPU-side gains, so **config B (VSync off) is the zSets baseline**.
2. **Noise is small.** In B the spread between runs is 1.6% for average FPS and 1.7% for the 1% low (PresentMon). A
   policy needs to beat roughly ±2% to count. The map's P1 varies more (237–252, ±3%), so PresentMon numbers are the
   ones to compare.
3. **CPU and GPU are balanced in B.** Mean `CPUBusy` and `GPUBusy` are both about 1.3 ms per frame, so at 1920×1440 low
   neither side clearly limits the average. Gains from zSets on the average FPS would be capped by the GPU.
4. **The interesting part is the tail.** Average frames take ~1.6 ms, but the slowest 1% take ~4.4 ms (about 2.8× the
   mean). Those spikes are where scheduling interference (background work, parked cores waking, threads on E-cores)
   would show, and they are what the Inverse and power policies target (hypotheses H4 and H5).

5. **At 1280×960 the CPU is the limit.** `CPUBusy` (1.43 ms) is now well above `GPUBusy` (1.00 ms), average FPS rises
   only ~5% over 1920×1440 and the 1% low does not move at all (~222). The spikes are CPU-side, which is what zSets can
   act on. Spread between runs is ~1% (average) and under 1% (1% low). Run 2 had one 23 ms hitch, which shows in its
   0.1% low.

**Reference baseline for zSets A/B: config C** (1280×960, low, VSync off, Reflex On + Boost, Game CPU usage
"No preference").

## Next

- Competing baselines at config C: the same 3 runs with Game CPU usage set to **"Prefer P-cores"** and to
  **"Only P-cores"**. These are the built-in equivalent of the zSets Game policy, so zSets has to beat or match them,
  and the Inverse policy can be combined with them.
- A/B against config C once the Inverse policy can be applied (milestone 5), and the H5 power plan test before that.
