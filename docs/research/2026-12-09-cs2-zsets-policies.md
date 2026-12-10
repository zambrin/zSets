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

## Third session: Steam vs Discord, and Only P-cores + fixed Inverse (2026-12-10, 04:08–04:45Z)

Build `bcfe9d1`. Same map, settings and method (3 runs after a warm-up). Two lab profiles split the
`ig-nosteam` change: `ig-keepsteam` leaves only `steam*` alone (Discord moves to the E-cores), `ig-keepdiscord`
leaves only `Discord*` alone (Steam moves). `onlyp-inverse2` is the in-game Only P-cores option plus the fixed
`cs2-inverse`.

| Config | Game CPU usage | Avg FPS | 1% low | 0.1% low | p99 frame time | Mid-run hitches > 20 ms |
| --- | --- | --- | --- | --- | --- | --- |
| stock3 | No preference | 645.9 | 218.6 | 179.6 | 4.31 ms | none |
| **ig-keepsteam** | No preference | 673.5 | **225.8** | 177.6 | 4.15 ms | **none** |
| ig-keepdiscord | No preference | 661.9 | 197.9 | 91.1 | 4.18 ms | 3 / 4 / 7 per run (22–57 ms) |
| **onlyp3** | Only P-cores | **689.5** | **236.0** | **198.8** | **4.00 ms** | none |
| onlyp-inverse2 | Only P-cores | 685.7 | 228.3 | 181.8 | 4.10 ms | none |

The only frames over 20 ms in stock3, ig-keepsteam, onlyp3 and onlyp-inverse2 are in the first ~5 s of the capture.

### Findings

9. **Steam is the cause.** With Steam on the E-cores the hitches come back (ig-keepdiscord: 0.1% low −49% vs
   stock3); with Steam left alone and Discord on the E-cores there are none (ig-keepsteam: average +4.3%,
   1% low +3.3% vs stock3). Discord on the E-cores is fine.
10. **Only P-cores is still the best result**, +6.8% average and +8.0% 1% low over stock3.
11. **Inverse adds nothing on top of Only P-cores** once Steam is left alone: onlyp-inverse2 is within noise of,
    and slightly below, onlyp3 (−0.6% average, −3.3% 1% low), with no hitches.

### Change

`steam*` is now on the built-in never-touch list (new category *Game clients*), so every profile leaves Steam
alone. The shipped `cs2-inverse` and `cs2-inverse-game` profiles drop their `steam*` and `Discord*` entries and keep
`EOSOverlay*`.

## Fourth session: the game chain (2026-12-10, 05:25–05:50Z)

Build 7e60a1e (PR #26, [ADR-0014](../adr/0014-game-process-chain.md)). The chain on the lab PC was
`steam [launcher] → cs2` plus 10 `steamwebhelper` processes; `gameoverlayui64` stays never-touch. Same settings and
method as session 3, 3 runs per config after a warm-up run. stock3 and onlyp3 from session 3 (1h40 earlier) are the
references; they were not repeated, so differences of 1–2% between sessions are within drift.

| Config | Game CPU usage | zSets | Avg FPS | 1% low | 0.1% low | p99 frame time | Mid-run hitches > 20 ms |
| --- | --- | --- | --- | --- | --- | --- | --- |
| stock3 | No preference | off | 645.9 | 218.6 | 179.6 | 4.31 ms | none |
| ig-keepsteam (session 3) | No preference | Inverse + Game, Steam left alone | 673.5 (+4.3%) | 225.8 (+3.3%) | 177.6 (−1.1%) | 4.15 ms | none |
| onlyp3 | Only P-cores | off | 689.5 (+6.7%) | 236.0 (+7.9%) | 198.8 (+10.6%) | 4.00 ms | none |
| **game-chain** | No preference | `cs2-game` (chain on P-cores) | 681.1 (+5.4%) | 226.7 (+3.7%) | 178.6 (−0.6%) | 4.12 ms | none |
| **ig-chain** | No preference | `cs2-inverse-game` (chain on P, rest on E) | 680.7 (+5.4%) | 229.2 (+4.8%) | 189.8 (+5.7%) | 4.12 ms | none |
| **onlyp-chain** | Only P-cores | `cs2-game` (chain on P-cores) | **699.0 (+8.2%)** | **236.7 (+8.3%)** | **200.1 (+11.4%)** | **3.99 ms** | none |

Percentages are against stock3. The only frames over 20 ms are in the first 0.5 s of each capture. Run-to-run
standard deviation of the average: game-chain 7.0 FPS, ig-chain 1.1, onlyp-chain 4.6.

### Findings

12. **Moving the launcher with the game makes the Game policy work.** Game on `cs2.exe` alone gave +0.9% (session 1);
    the whole chain on the P-cores gives +5.4% average and +3.7% 1% low, with no hitches. Still below the game's own
    Only P-cores, so H8 (thread pool sized for 20 cores) still costs something.
13. **ig-chain is the best zSets-only result** and the most consistent one: same average as game-chain, better
    1% and 0.1% lows (+5.7% where ig-keepsteam lost 1.1%), runs within 1 FPS of each other.
14. **Only P-cores + the chain is the best result so far** (+8.2% / +8.3% / +11.4%), but its lead over onlyp3
    (+1.4% average, +0.3% 1% low) is inside the run-to-run noise. Worth a same-session A/B before claiming it.

## Next

- Same-session A/B of `onlyp3` vs `onlyp-chain`, with a fresh stock, to see whether the chain adds anything on top
  of Only P-cores.
- `cs2-inverse-game` (ig-chain) is the candidate default for players who do not use Only P-cores.
- H4 with a loaded background.
