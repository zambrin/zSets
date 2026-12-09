# CS2: first zSets policies against the baseline (2026-12-09)

First A/B of the three zSets policies with `zsets apply` (build `2c685ed`, PR #22) on the CS2 benchmark map. Raw files
on the lab machine: `C:\zsets-lab\bench\2026-12-09_2205Z_cs2_stock\`, `..._2213Z_cs2_inverse\`, `..._2227Z_cs2_game\`,
`..._2235Z_cs2_inverse-game\`. Same conditions as config C of the [baseline](2026-12-09-cs2-baseline.md): 1280×960 low,
VSync off, Reflex On + Boost, `fps_max 1000`, in-game "Game CPU usage" = No preference, Do Not Disturb on. One warm-up
pass of the map before the first measured run; 3 runs of 60 s per configuration; `zsets apply` held in a normal
(non-admin) terminal during the runs and restored after each configuration (`zsets status` clean at the end).

## Results

PresentMon, 60-second window, `FrameTime`; means of 3 runs:

| Config | Profile | Avg FPS | 1% low | 0.1% low | p99 frame time | Mean CPUBusy | Frames > 20 ms (3 runs) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| stock (now) | — | 645.9 | 222.3 | 195.0 | 4.28 ms | 1.47 ms | 0 |
| inverse | `cs2-inverse` | 645.6 | 219.6 | 198.5 | 4.34 ms | 1.47 ms | 0 |
| game | `cs2-game` | 651.9 | 223.3 | 195.2 | 4.26 ms | 1.45 ms | 1 |
| inverse-game | `cs2-inverse-game` | 646.2 | **201.4** | **107.0** | 4.27 ms | 1.46 ms | **12** |
| C · stock (baseline, 18:32Z) | — | 662.2 | 222.4 | 193.3 | 4.28 ms | 1.43 ms | 1 |
| E · Only P-cores (baseline, 18:54Z) | in-game option | 687.3 | 232.3 | 197.7 | 4.07 ms | 1.37 ms | 1 |

Map console (whole map): stock 705.9 / 693.5 / 688.9 avg (P1 251.3 / 244.3 / 241.5); inverse 697.4 / 691.6 / 695.0
(242.1 / 250.1 / 236.1); game 718.9 / 719.4 / 721.1 (258.7 / 244.0 / 242.7); inverse-game 716.8 / 703.1 / 713.1
(247.9 / 243.6 / 237.8).

Versus stock measured in the same session:

| | Avg FPS | 1% low | p99 frame time |
| --- | --- | --- | --- |
| inverse | 0.0% | −1.2% | +1.4% |
| game | +0.9% | +0.4% | −0.5% |
| inverse-game | 0.0% | −9.4% | −0.2% |
| (baseline) Only P-cores vs its stock | +3.8% | +4.5% | −4.7% |

## Findings

1. **The machine drifted between sessions.** Stock fell from 662 to 646 average FPS (−2.5%) in three hours with the
   same settings; the 1% low did not move. Only same-session comparisons count, so Only P-cores must be measured again
   next to the zSets runs.
2. **Inverse does nothing measurable on an idle desktop** (all differences inside the ~1% noise). 168 processes were
   moved to the E-cores, but with Discord, Steam and a browser idle they barely ran on the P-cores anyway. H4 needs a
   loaded background (browser video, Discord call, a download) to be tested fairly.
3. **H8 holds: the Game policy is far from Only P-cores.** `cs2-game` gives +0.9% average where the in-game option gave
   +3.8%. CS2 keeps its 19-worker pool (the in-game option drops it to 7), and 19 workers plus the main and render
   threads on 16 P-core threads cost most of the gain of leaving the E-cores. The CPU Set alone is not enough for CS2.
4. **Inverse + Game hurts the tail.** Average FPS is unchanged, but the 1% low falls 9% and the 0.1% low almost halves,
   from 12 CPU-bound hitches of 20–47 ms (`CPUBusy` ≈ frame time, present mode unchanged) spread over all three runs.
   Neither policy alone shows this. A likely cause is a process the game waits on (Steam client, overlay, voice) now
   throttled with EcoQoS on the E-cores while the game has no spare core of its own; not yet confirmed.

## Next

- Do not ship `cs2-inverse-game` as a recommendation until finding 4 is explained. Repeat it, then bisect: EcoQoS off,
  priority unchanged, and Steam/overlay processes on the never-touch list.
- Measure in one session: stock, Only P-cores, and **Only P-cores + `cs2-inverse`** (the game's own pool sizing plus
  a quiet P-core side), which is the most promising combination now.
- H4 with a loaded background.
