# Power plan tweaks for games: what is real, what is folklore (2026-12-12)

Desk research plus a read-only dump of the lab machine's plans, to decide which power plan settings deserve their own
opt-in switch in the app. `HETEROPOLICY` 4 is already proven (+9-10% on CS2, see
[power and isolation candidates](2026-12-12-power-and-isolation-candidates.md)); everything below is measured on top
of it, as `cs2-game-power`. Nothing here is a benchmark result yet.

## Sources and how much they are worth

- **Bitsum Highest Performance (BHP).** Bitsum's own page says the plan disables core parking and keeps the CPU at or
  above its base clock, and that Process Lasso switches to it only while chosen games run
  ([bitsum.com/bhp](https://bitsum.com/bhp/)). That is the same design as the zSets session plan. The plan ships only
  inside the ParkControl and Process Lasso installers. Exported from the lab machine after the user installed Process
  Lasso (see "Bitsum Highest Performance, exported" below).
- **valleyofdoom/PC-Tuning** (the most evidence-minded community guide): its "Power Options" section is literally
  "To be completed"; its CPU idle states section advises keeping idle states on for most readers and against
  disabling them with SMT on or when relying on Turbo Boost.
- **Calypto's Latency Guide** and similar guides: recommend disabling idle, parking and throttling, with no
  controlled numbers.
- **Microsoft documentation**: defines the settings and their units, not their effect on games.
- **Forums** (Level1Techs, Blur Busters, KVR Audio, Intel Community, TechPowerUp): anecdotes in both directions; the
  viral "time check interval 5000 ms" tweak is challenged in every thread that discusses it.

No controlled frame-time benchmark of any single power plan setting turned up. The lab benchmark is the evidence.

## Lab machine: stock plans compared

`powercfg /qh` for Balanced, High performance and Power saver (`C:\zsets-lab\outputs\powerplans-2026-12-12_1726Z`).
The Bitsum plan is no longer installed on the lab machine. Settings that differ, AC values, gaming-relevant only:

| Setting | Balanced | High performance | Matters with HWP? |
| --- | --- | --- | --- |
| `PERFCHECK` time check interval | 30 ms | 15 ms | Yes, indirectly: it clocks parking and hetero decisions |
| `PERFINCPOL` / `PERFINCTHRESHOLD` / `PERFDECTHRESHOLD` / `PERFDECPOL` | 0 / 60 / 20 / 0 | 2 (rocket) / 30 / 10 / 1 | Only without autonomous HWP |
| `PERFBOOSTPOL` | 60 | 100 | Little with autonomous HWP |
| `PROCTHROTTLEMIN` (both classes) | 5 | 100 | Sets the HWP minimum: no clock below base |
| `PERFEPP` (both classes) | 33 | 5 | Yes (measured: no FPS change at 0, 0.1% low maybe) |
| `CPOVERUTIL` / `SOFTPARKLATENCY` | 85 / 10 | 60 / 1000 | Parking engine |
| `CPMINCORES` | 4 | 4 | High performance still parks |
| PCIe ASPM | 1 (moderate) | 0 (off) | Device link, not CPU |
| NVMe primary/secondary latency tolerance | 15 / 100 ms | 0 / 0 | Storage only |
| AHCI link power management | adaptive | off | SATA only |
| USB selective suspend / USB 3 link power management | on / moderate | on / moderate | Same in both plans |
| IO coalescing timeout | 0 | 0 | Same |
| Idle promote / demote, latency hint perf | 60 / 40, 99 | 60 / 40, 99 | Same in both plans |

## Bitsum Highest Performance, exported

`powercfg /qh` after Process Lasso was installed (`C:\zsets-lab\outputs\powerplans-bhp-2026-12-12_1850Z`). On AC, BHP
is High performance plus three changes:

| Setting | High performance | BHP | Comment |
| --- | --- | --- | --- |
| `CPMINCORES` / `CPMINCORES1` | 4 / 0 | 100 / 100 | Parking off. Measured here: no FPS effect (H5) |
| `SCHEDPOLICY` / `SHORTSCHEDPOLICY` | 5 / 5 (automatic) | 2 / 2 (prefer performant) | Pulls background work onto the P-cores, the opposite of what zSets does |
| `CPINCREASEPOL`, `CPDECREASETIME`, `HETERODECREASETIME` | 0, 3, 3 | 2, 20, 20 | Parking engine, moot with parking off |

It leaves `HETEROPOLICY` at 0, so it does not get the +9-10% that policy 4 gives on this machine (policy 0 keeps DPCs
on CPU 0 even with every core unparked, see the parking-class test). It does not touch idle disable, USB selective
suspend or USB 3 link power management. On DC it keeps Balanced values. Process Lasso as installed does not switch
plans by itself (Performance Mode off, no automatic game list, ProBalance off).

## Questions from the design discussion

### Is it safe to maximize the time check interval (`PERFCHECK`)?

No, and nothing is gained. The interval is the tick of the processor power management engine. Microsoft defines
`PERFINCTIME`, `PERFDECTIME`, `CPINCREASETIME`, `CPDECREASETIME` and `HETEROINCREASETIME` in units of this interval,
so it sets how fast cores unpark and how fast the hybrid policy reacts.

- **HWP (Speed Shift) on, autonomous mode** (the default on Raptor Lake): the hardware picks the clock inside the
  minimum, maximum and EPP that Windows writes. The OS frequency governor settings (`PERFINC*`, `PERFDEC*`,
  thresholds) do not apply. The interval still drives core parking and the heterogeneous policy, which is exactly
  what `HETEROPOLICY` 4 works through. A 5000 ms interval would make E-core unparking, and the interrupt and DPC
  moves that come with it, react in seconds.
- **HWP off in BIOS (legacy EIST)**: Windows picks P-states itself every interval. A long interval means slow clock
  ramps, the classic cause of low 1% lows.
- **Fixed multiplier overclock with EIST/C-states off**: there are no P-states to pick, so the interval only clocks
  parking and the hybrid policy. Same conclusion as with HWP.
- **Overhead**: one evaluation every 15-30 ms on one processor, about 33-67 per second, against 20-30 thousand
  interrupts per second measured on this machine
  ([interrupt affinity](2026-12-12-interrupt-affinity.md)). There is nothing to save.

The useful direction is the opposite: High performance uses 15 ms instead of 30 ms, which makes the hybrid policy
react twice as fast. That is part of the `cs2-game-power-hpcpu` experiment.

### With C-states or parking off, should idle promote/demote and the latency hint be maxed to save kernel checks?

- **They are not polling.** Promote and demote thresholds are read when an idle processor picks its idle state. That
  code runs on a processor that has nothing else to do, so it does not take time from the game. With C-states off in
  BIOS only C1 is left and the choice is trivial.
- **What costs time is the exit latency of the state, not the decision.** Waking from C1 is around a microsecond;
  deep package C-states cost more. `IDLEDISABLE` 1 removes even C1 by spinning, but a spinning SMT sibling takes
  execution resources from the game thread on the same core and uses power budget that turbo needs. That is why
  PC-Tuning advises against it with SMT on. It is one optional experiment block (`cs2-game-power-noidle`), not a
  candidate default.
- **The latency sensitivity hint is event driven** (input, window activation), not periodic. It briefly raises the
  minimum performance and unparks cores. With parking off and minimum state 100 it becomes redundant; turning it off
  removes a boost, maximizing it saves nothing.

## Ranked shortlist for the app

| Rank | Setting | Evidence | App switch? |
| --- | --- | --- | --- |
| 1 | `HETEROPOLICY` 4 | Measured four times, +9-10% avg, +7% 1% low | Already "Boost while playing" |
| 2 | High performance processor block: `PERFCHECK` 15, minimum state 100, rocket increase, boost policy 100 | Plausible: faster hybrid reaction, no clock below base. BHP's core idea. Unmeasured | Only if `cs2-game-power-hpcpu` beats `cs2-game-power` |
| 3 | EPP 0 | Measured: no avg change, 0.1% low maybe +10% | Candidate "maximum clocks" switch, low priority |
| 4 | PCIe ASPM off, NVMe latency tolerance 0, USB selective suspend and USB 3 LPM off | Mechanism real (link wake latency) but the links are awake while a game runs; anecdotes only | Only if `cs2-game-power-links` shows something; otherwise document as no effect |
| 5 | `IDLEDISABLE` 1 | Input test: p99 delivery interval -10% (0.46 -> 0.42 ms) on an idle desktop; heat, power, possible lower turbo | User decision (2026-12-12): opt-in switch in the Experimental area, session only, with warnings; FPS cost still to measure |
| - | Maxing `PERFCHECK`, idle thresholds, disabling the latency hint | Slower reaction, nothing saved | No |

## Input latency (8 kHz mouse)

FPS is the wrong metric for device settings; polling stability and the USB interrupt path are the right ones. Lab
inventory: the 8 kHz wireless mouse dongle and the wireless keyboard both sit on an ASMedia USB 3.1 xHCI controller
(a PCIe device behind the chipset, `MessageNumberLimit` = 1, no affinity policy), not on the Intel xHCI in the
chipset. Both guides advise the platform controller over third-party ones and separate controllers for mouse and
keyboard. At 8 kHz the controller raises about 8,000 interrupts per second for the mouse alone.

What can matter on this path, and what cannot:

- **Which controller** (moving the dongle to an Intel port): free, reversible, most likely the largest effect.
- **C-state exit latency** of the core that takes the xHCI interrupt: idle cores here spend 74-99% in C3.
  `cs2-game-power-noidle` becomes an input-latency test.
- **PCIe ASPM**: the ASMedia controller is behind a PCIe link that Balanced lets enter L1 (moderate on AC).
- **xHCI interrupt moderation (IMOD)**: Windows 10+ uses 50 us, below the 125 us poll interval of an 8 kHz mouse, so it
  only kicks in when several devices on the same controller interrupt together. Changing it needs RWEverything and
  disabling the vulnerable driver blocklist, which anti-cheats may refuse: out of scope for zSets.
- **Not on this path**: USB selective suspend (an active dongle is never suspended), USB 3 link power management (the
  dongle is USB 2), NVMe.

Measurement: polling interval jitter with MouseTester (both guides use it) and ISR/DPC time and CPU of `USBXHCI.sys`
with an xperf DPC/ISR trace, per configuration: [`tools/lab/input-latency.ps1`](../../tools/lab/input-latency.ps1)
records both into one folder with the conditions (plan, `HETEROPOLICY`, ASPM, idle disable, which controller the
mouse is on).

### Input latency results (2026-12-12 19:07-19:40Z, idle desktop)

MouseTester 1.7.2 (time stamps at `WM_INPUT` in the app) plus an xperf DPC/ISR trace per sample, 2 samples per row,
about 20 s of fast circles each. Session plans applied with lab profiles that target `MouseTester.exe`. Raw files and
`input-summary.csv` in `C:\zsets-lab\bench\*_input_*`.

| Config | DPI | Mean rate | p99 interval | p99.9 | Intervals > 0.25 ms | xHCI interrupt CPUs |
| --- | --- | --- | --- | --- | --- | --- |
| ASMedia, Balanced | 1600 | 6,762 Hz | 0.527 ms | 0.90 ms | 17.5% | P-cores, moving between runs |
| Intel xHCI, Balanced | 1600 | 6,746 Hz | 0.550 ms | 0.77 ms | 18.8% | 0/4/8/12, shared with the GPU |
| ASMedia, Balanced | 6400 | 6,843 Hz | 0.462 ms | 0.78 ms | 14.4% | P-cores |
| ASMedia, `HETEROPOLICY` 4 | 6400 | 6,790 Hz | 0.506 ms | 0.79 ms | 15.8% | mostly P14 or P10 |
| ASMedia, `HETEROPOLICY` 4 + ASPM off | 6400 | 6,788 Hz | 0.516 ms | 0.83 ms | 15.5% | P14 or E26 |
| ASMedia, `HETEROPOLICY` 4 + idle disable | 6400 | 6,837 Hz | **0.417 ms** | 0.71 ms | **13.6%** | E26 only (GPU on E27) |

Reading:

- The controller does not change polling: Intel and ASMedia tie. The ASMedia vendor driver has shorter DPCs (0.05% over
  8 us vs 11-16% for the Intel controller under WDF), and the Intel controller shares its processors with the GPU
  because both sit in the same temporal target set half.
- Delivery to the app tops out at about 6.8 kHz average with bursts (0.35 ms gaps followed by 0.01 ms ones) in every
  configuration; higher DPI removes part of the long gaps (hand speed), not the bursts.
- `HETEROPOLICY` 4 and ASPM off: no gain, slightly worse p99 than Balanced (+10%, within two samples).
- Idle disable is the only change that helps: p99 -10% vs Balanced, lowest DPC times, and Windows steers all xHCI
  interrupts to one E-core and the GPU's to another. Whether the gain comes from no C-state exits or from that
  steering is not separated (a fixed interrupt affinity on an E-core without idle disable would separate it).
- Effect sizes are tens of microseconds at the 99th percentile, on an idle desktop where cores do sleep; during a game
  the cores are busier and C-state exits rarer.

## Decisions (2026-12-12, user)

- Stop here: the CS2 bench of `hpcpu`, `links` and `noidle` is not run. The three profiles stay as experiments.
- `cs2-game-power` also turns USB selective suspend off in its session plan.
- Background raw input throttling (`RawMouseThrottleDuration`) stays at the Windows default.
- Idle disable becomes an opt-in, session-only switch in the app's Experimental area, with warnings.

## Proposed CS2 bench (not run)

Same conditions as the earlier rounds (1280x960 low, VSync off, Reflex On + Boost, `fps_max 1000`, "Game CPU usage"
= No preference). 3 x 60 s per block, interleaved:

| Block | Profile | Tests |
| --- | --- | --- |
| P | `cs2-game-power` | reference |
| H | `cs2-game-power-hpcpu` | rank 2 |
| L | `cs2-game-power-links` | rank 4 (control: expected no change) |

Order P H L P H L. If H wins, split it (interval 15 alone vs minimum state 100 alone). Optional final block
`cs2-game-power-noidle` followed by P, watching CPU temperature. A setting earns an app switch only if it beats P by
more than the run-to-run spread (about 1% here) in both rounds.

Disabled-idle and parking questions are answered with the session plan only: every change is a copy of the active
plan and is restored when CS2 exits.
