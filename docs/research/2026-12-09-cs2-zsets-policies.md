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

## Second session: bisecting Inverse + Game, and Only P-cores + Inverse (23:00–23:40Z)

Same conditions, one session, 3 runs each. `ig-noeco` = Inverse + Game with CPU Sets only (no EcoQoS, priority
unchanged); `ig-nosteam` = Inverse + Game with `steam*`, `gameoverlayui*`, `Discord*` and `EOSOverlay*` left alone.
Folders `C:\zsets-lab\bench\2026-12-09_2254Z_cs2_stock2\` to `..._2335Z_cs2_onlyp-inverse\`.

| Config | In-game option | Avg FPS | 1% low | 0.1% low | p99 frame time | Mean CPUBusy | Frames > 20 ms (3 runs) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| stock2 | No preference | 650.7 | 222.2 | 187.9 | 4.26 ms | 1.46 ms | 1 |
| inverse-game2 | No preference | 654.9 | 216.4 | 149.2 | 4.23 ms | 1.45 ms | 3 |
| ig-noeco | No preference | 652.1 | 210.0 | 127.9 | 4.22 ms | 1.45 ms | 6 |
| **ig-nosteam** | No preference | 654.3 | **225.2** | **200.9** | 4.24 ms | 1.45 ms | **0** (none over 15 ms) |
| onlyp2 | Only P-cores | **678.3** | **232.0** | 195.3 | **4.08 ms** | 1.39 ms | 1 |
| onlyp-inverse | Only P-cores | 674.2 | 209.5 | 109.1 | 4.11 ms | 1.40 ms | 9 |

The single > 20 ms frame of stock2, onlyp2 and inverse-game2 run 1 is at ~5.1 s, the first frames of the capture.

### Findings

5. **The hitches come from where Steam/Discord run, not from throttling them.** They come back in inverse-game2,
   stay with EcoQoS and priority off (ig-noeco), and disappear when Steam, its overlay and Discord are left alone
   (ig-nosteam: no frame over 15 ms in 3 runs, best 0.1% low of the session). CS2 talks to the Steam client and to
   overlays synchronously; with those confined to the E-cores, some game frames wait for them. Which of Steam and
   Discord matters is not split yet.
6. **Inverse on top of Only P-cores hurts too** (1% low −9.7%, 0.1% low −44% vs onlyp2) for the same reason: the
   shipped `cs2-inverse` also moved Steam and Discord.
7. **Only P-cores reproduces:** +4.2% average and +4.4% 1% low over stock2 in the same session. It remains the bar.
8. **ig-nosteam is the first zSets result above stock** (1% low +1.4%, 0.1% low +7%, average +0.6%), but below
   Only P-cores, as H8 predicts.

### Change

The shipped `cs2-inverse` and `cs2-inverse-game` profiles now leave `steam*`, `Discord*` and `EOSOverlay*` alone
(`gameoverlayui*` is already on the built-in list).

## Next

- Only P-cores + the new `cs2-inverse` (Steam and Discord left alone) in one session against Only P-cores alone.
- Split Steam vs Discord, and decide whether they belong on the built-in never-touch list for every game.
- Repeat `cs2-inverse-game` with the new profile before recommending it.
- H4 with a loaded background.
