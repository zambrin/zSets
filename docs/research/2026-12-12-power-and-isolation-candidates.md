# Power plan, scheduler and isolation candidates (2026-12-12)

Desk research for the next round of CS2 experiments on the lab i7-14700K, after the session power plan (PR #28,
[ADR-0015](../adr/0015-session-power-plan-follows-the-game.md)) shipped with `CPMINCORES1 = 100`. It ranks what else
could matter, separates evidence from folklore, and defines the experiment profiles shipped for it. Nothing here is
a measured result yet: each candidate is closed by the benchmark, not by this note.

## Ranked candidates

| Rank | Candidate | Evidence | How zSets would do it | Invasiveness |
| --- | --- | --- | --- | --- |
| 1 | Energy performance preference 0 (`PERFEPP`, `PERFEPP1`) while the game runs | Mechanism documented (HWP EPP hint: faster ramp, higher clocks at partial load). No public game benchmark on Raptor Lake; some platforms ignore EPP | Session power plan | None: copy of the active plan, restored on exit |
| 2 | Isolation: nothing but the game on the P-cores | Sound in principle, but the gain is capped by the CPU time other work spends on the P-cores during a match, which is unmeasured (H10) | Level 2 below (`includeServices`) | None to low |
| 3 | `HETEROPOLICY` 4 instead of 0 | Values are undocumented by Microsoft. Community notes: 0 = Windows 11 default, hybrid-aware parking by "minimum cores for performance placement", park order SMT siblings, then E-cores, then P-cores; 4 = Windows 10 default, utilization-based parking; 1-3 change between builds. With `CPMINCORES1 = 100` it mostly affects E-core parking. Interrupts follow unparked processors, so it can move them indirectly (H1) | Session power plan | None |
| 4 | Read-only interrupt/DPC map per logical processor | Interrupts default to few processors; if they land on game cores, removing those from the game's CPU Set is the non-invasive version of interrupt affinity | `ceiling-cs2.ps1` now; a `zsets diag` section later | None (read-only) |
| 5 | Opt the game out of power throttling (`SetProcessInformation`, `ProcessPowerThrottling`) | Documented API; a foreground game is already high QoS, so little expected | Applier action | Process handle with `PROCESS_SET_INFORMATION` |

## Not recommended

| Candidate | Why not |
| --- | --- |
| USB selective suspend off | A mouse in use is not suspended; the 2-5 ms wake figures come from vendors, not tests. Effectively placebo for FPS and for an active input device |
| PCIe ASPM off | The link stays in L0 while the GPU is busy. No controlled test found; expected effect on FPS is zero |
| C-states off / `IDLEDISABLE` | Heat and power, Raptor Lake Vmin concerns; improvements reported only as anecdotes |
| `SCHEDPOLICY` / `SHORTSCHEDPOLICY` "prefer performant" | The game is already confined by CPU Sets; this would pull background work onto the P-cores, the opposite of Inverse |
| `HETEROINCREASETHRESHOLD` / `HETERODECREASETHRESHOLD` | Govern P-core unparking, moot with `CPMINCORES1 = 100` |
| `GlobalTimerResolutionRequests` | Timer resolution is per process since Windows 10 2004 and CS2 requests its own |
| MSI mode / interrupt affinity in the registry | Admin, device restart or reboot, reset by driver updates, evidence from forums only |

## Parking P-cores to concentrate load at higher clocks

Idea: let P-cores park so the game runs on fewer cores at a higher turbo bin, and unpark on demand.

- The turbo bin depends on how many cores are **active** (in C0), not on how many are unparked. An unparked idle core
  sits in a C-state and does not cost clock. Parking only raises the bin indirectly, by making the scheduler pack
  threads onto fewer cores.
- The i7-14700K has Turbo Boost Max 3.0 on its two favored cores (P4, P5) but no Thermal Velocity Boost.
- Stock Balanced already does this (`CPMINCORES1 = 0`), so config A vs B is exactly this test. Unparking is
  reactive (it waits for the core parking engine's check interval and `CPINCREASETIME`), which is what tends to hurt
  1% lows.
- CS2 sizes its job pool from the cores in its CPU Set (H8), not from unparked cores, so with parking its workers
  queue on the cores that are awake.
- The deterministic version of "fewer, faster cores" is a smaller CPU Set (`cs2-game-nosmt`, or the in-game "Only
  P-cores"), not parking.

`ceiling-cs2.ps1` logs the effective clock of busy P-cores, so A vs B shows whether parking actually buys clock.
A middle profile (for example `CPMINCORES1 = 50`) is only worth adding if A matches or beats B. (Later finding:
`CPMINCORES1` has no effect on this machine at all, see "Per-class parking" below.)

## Isolation levels

Windows has no `isolcpus`. In order of invasiveness:

1. **Game CPU Set + Inverse for the user's session** (shipped): `cs2-inverse-game`.
2. **Same, services included** (no registry): `cs2-isolate`. Kernel threads, DPCs, interrupts and protected processes
   can still run on the P-cores. Risk seen before: Inverse + Game hurt the 1% low while Steam ran on the E-cores
   ([2026-12-09 note](2026-12-09-cs2-zsets-policies.md)); watch for the same with services.
3. **System Reserved CPU Sets** (kernel registry value, admin, reboot, persistent, disables parking on reserved
   cores, ignored by Windows Update; freezes reported when mixed with affinity rules). Only worth designing if H10
   shows a large ceiling.
4. **Interrupt affinity per device** in the registry. Out of scope for a non-invasive tool.

## Experiment

Same conditions as the [2026-12-09 policies note](2026-12-09-cs2-zsets-policies.md) (1280x960 low, VSync off, Reflex
On + Boost, `fps_max 1000`, in-game "Game CPU usage" = No preference). 3 runs of 60 s per configuration, order
A B C D E then E D C B A if time allows.

| Config | Profile | Isolates |
| --- | --- | --- |
| A | `cs2-game` | reference |
| B | `cs2-game-power` | H5, P-cores never parked |
| C | `cs2-game-power-epp0` | H9, EPP 0 |
| D | `cs2-isolate` | H10, isolation level 2 (compare with C) |
| E | `cs2-game-power-hetero4` | H1, `HETEROPOLICY` 4 (compare with C) |
| F | `cs2-game-nosmt` | one logical processor per P-core, as both community guides advise (compare with A) |

Before the benchmark, with A applied and the map running, `tools/lab/ceiling-cs2.ps1 -Config cs2-game` records the
isolation ceiling (CPU time of other work on the P-cores, interrupt and DPC time per core class, context switches).
Repeat it under E to see whether interrupt and DPC time moves between P- and E-cores (H1).

## Results (2026-12-12, build `5a79a63`)

Run by the user 02:28-03:27Z in the order A to F, one block of 3 x 60 s runs each, conditions as above. Raw files in
`C:\zsets-lab\bench\2026-12-12_*`. PresentMon `FrameTime`, means of 3 runs; CPUBusy is the game's CPU time per frame.

| Config | Profile | Avg FPS | 1% low | 0.1% low | p99 | CPUBusy | Runs (avg FPS) | Map console avg |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A | `cs2-game` | 670.1 | 224.8 | 183.5 | 4.18 ms | 1.42 ms | 670 / 668 / 672 | 739 / 723 / 731 |
| B | `cs2-game-power` | 667.2 | 221.6 | 180.2 | 4.24 ms | 1.42 ms | 670 / 664 / 668 | 736 / 722 / 719 |
| C | `cs2-game-power-epp0` | 667.0 | 227.0 | 202.5 | 4.20 ms | 1.42 ms | 668 / 668 / 665 | 725 / 722 / 742 |
| D | `cs2-isolate` | 666.2 | 224.3 | 199.0 | 4.25 ms | 1.43 ms | 663 / 672 / 664 | 733 / 721 / 736 |
| E | `cs2-game-power-hetero4` | **729.1** | **241.1** | **212.5** | **3.97 ms** | **1.29 ms** | 731 / 730 / 727 | 791 / 788 / 790 |
| F | `cs2-game-nosmt` | 662.9 | 225.7 | 186.6 | 4.17 ms | 1.43 ms | 664 / 662 / 663 | 721 / 717 / 718 |

Isolation ceiling (`ceiling-cs2.ps1`, 6 samples of 2 s; the "other on P-cores" figure was rounded to whole logical
processors by a bug, fixed after this run):

| | Under A (`HETEROPOLICY` 0) | Under E (`HETEROPOLICY` 4) |
| --- | --- | --- |
| P-cores busy / cs2.exe busy (logical processors) | 5.48 / 4.47 | 5.86 / 4.99 |
| E-cores busy | 0.15 | 0.65 |
| P-core interrupt / DPC | 0.105 / 0.078 | 0.085 / 0.047 |
| E-core interrupt / DPC | 0.018 / 0 | 0.103 / 0.208 |
| CPU 0 interrupt / DPC | 4.8% / 5.8% | 2% / 0% |
| Effective clock of busy P-cores | 5,447 MHz | 5,444 MHz |

Reading:

- **H5 (P-core parking) does not hold**: A and B are the same, and so is the effective P-core clock (5.44 GHz). The
  "park P-cores for higher clocks" idea gets nothing either way on this machine.
- **H9 (EPP 0)**: no change in average or 1% low; the 0.1% low rises from about 180 to 200 in all three configs
  that use it (C, D, E) and frames over 20 ms disappear. Suggestive, within what 3 runs can show.
- **H10 (isolation)**: D is no better than C. The P-cores carry about 1 logical processor of non-cs2 work, most of it
  the game chain itself (Steam), which isolation does not move.
- **H1 (`HETEROPOLICY`) holds, with a large effect**: with policy 4 the E-cores unpark, DPCs and interrupts move from
  CPU 0 and the P-cores to the E-cores, and the game's CPU time per frame falls 9% at the same clock: +8.8% average
  FPS, +7% 1% low, p99 -5%. All three runs agree and F, run right after, is back to baseline, so it is not drift.
  The exact mechanism (DPC preemption of game threads on the P-cores, or different thread placement inside the game's
  CPU Set) is not proven; an ETW CPU trace of C vs E would show it.
- **No SMT (F)**: no gain over A.

## Confirmation round (2026-12-12 03:44-04:34Z, build `ece7350`)

Interleaved C E G C E, 3 x 60 s each, same conditions. A first C2 block (04:09Z) was stopped after two runs and
redone at 04:17Z; its two runs (653 / 654 FPS) agree with C. The `conditions.txt` of C1 shows Balanced as the active
plan when the script started, so C1 may have run without the session plan; its numbers match C and A anyway.

| Block | Profile | Avg FPS | 1% low | 0.1% low | p99 | CPUBusy | Runs (avg FPS) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| C1 | `cs2-game-power-epp0` | 670.0 | 225.3 | 187.9 | 4.20 ms | 1.42 ms | 678 / 665 / 666 |
| E1 | `cs2-game-power-hetero4` | 730.7 | 239.9 | 200.6 | 3.96 ms | 1.29 ms | 735 / 730 / 727 |
| G | `cs2-game-hetero4` (now `cs2-game-power`) | 727.7 | 238.5 | 192.1 | 3.96 ms | 1.29 ms | 727 / 729 / 728 |
| C2 | `cs2-game-power-epp0` | 664.4 | 225.9 | 189.7 | 4.19 ms | 1.43 ms | 654 / 655 / 684 |
| E2 | `cs2-game-power-hetero4` | 724.8 | 237.7 | 196.7 | 3.99 ms | 1.30 ms | 730 / 725 / 720 |

Ceiling under G: E-cores busy 1.2, E-core DPC 0.26 vs P-core DPC 0.01, CPU 0 DPC 0%, P-cores at 5,446 MHz.

Conclusions:

- **`HETEROPOLICY` 4 is confirmed**: every policy-4 block (E1, G, E2 and E of the first round, 12 runs) lands at
  720-735 FPS, every policy-0 block at 654-684. About +9% average FPS, +6% 1% low, -5% p99, -9% game CPU time per
  frame at the same clock.
- **`HETEROPOLICY` 4 alone (G) carries the whole gain.** EPP 0 and `CPMINCORES1 = 100` add nothing measurable; the
  0.1% low difference seen in the first round does not repeat.
- The likely mechanism is DPC and interrupt placement: with policy 4 the E-cores stay unparked and take the DPCs
  that policy 0 put on CPU 0 and the P-cores. Not proven without an ETW trace.

## Stock scheduling with policy 4 (2026-12-12 04:41-05:12Z)

No zSets running; only `HETEROPOLICY` changed on the active Balanced plan with `powercfg` (and set back to 0 after).

| Block | Setting | Avg FPS | 1% low | p99 | CPUBusy | Runs (avg FPS) |
| --- | --- | --- | --- | --- | --- | --- |
| S0a | stock | 668.8 | 227.6 | 4.18 ms | 1.42 ms | 674 / 659 / 674 |
| S4a | stock + policy 4 | 705.4 | 232.4 | 4.03 ms | 1.33 ms | 704 / 704 / 708 |
| S0b | stock | 652.0 | 216.5 | 4.33 ms | 1.46 ms | 647 / 655 / 654 |
| S4b | stock + policy 4 | 696.6 | 230.7 | 4.10 ms | 1.36 ms | 694 / 701 / 695 |

Summary across all rounds (average FPS): stock about 660, stock + policy 4 about 701 (+6%), `cs2-game` about 668,
`cs2-game` + policy 4 about 728 (+10% over stock). Policy 4 is the main lever; the game's P-core CPU Set adds about
4% on top of it but little on its own.

## ETW traces (stock, policy 0 vs 4)

`wpr -start CPU` for 15 s on the benchmark map, stock scheduling, once per policy (FPS drops while tracing; only
the comparison matters). The WPR CPU profile has context switches and 1 kHz samples but no DPC/ISR events, so DPC
time is read indirectly: a sample whose instruction pointer is in kernel space while a game thread is current is
kernel work charged to that thread, which includes interrupts and DPCs that preempt it. Parsed with a small script
(`/tmp/ana/etl_dpc.py` during the analysis; not kept in the repository).

| | Policy 0 | Policy 4 |
| --- | --- | --- |
| Main game thread (most samples): share of its samples on CPU 0 | 35% | 40% |
| Main game thread on CPU 0: kernel share | **36.0%** | **20.8%** |
| Second-busiest thread seen on CPU 0: kernel share there | 34.8% | 15.9% |
| Main game thread, kernel share over all CPUs | 29.1% | 24.1% |
| Game samples on P-cores in kernel mode | 17.3% | 14.9% |
| CPU 0 idle samples | 3,485 | 441 |

Reading: the game's main thread spends much of its time on CPU 0, where Windows services most interrupts and DPCs by
default. With policy 0 over a third of its time there is kernel work; with policy 4, where the E-cores stay unparked
and take the DPCs (ceiling script), that drops to a fifth. This supports the DPC-placement explanation, without
proving it event by event.

It also suggests the next lever: keep the main thread off CPU 0 (and its sibling CPU 1) by leaving them out of the
game's CPU Set, the non-invasive version of the community guides' "interrupts on CPU 0, game elsewhere".

## Keeping the game off CPU 0 (H11, 2026-12-12 05:45-06:16Z, build `5673826`)

`cs2-game-power` (game chain on 16 P-core threads + `HETEROPOLICY` 4) against `cs2-game-power-skip0` (same without
logical 0-1, 14 threads), interleaved P K P K, 3 x 60 s each.

| Block | Profile | Avg FPS | 1% low | 0.1% low | p99 | CPUBusy | Runs (avg FPS) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| P1 | `cs2-game-power` | 745.4 | 247.3 | 214.9 | 3.86 ms | 1.26 ms | 752 / 742 / 742 |
| K1 | `cs2-game-power-skip0` | 734.7 | 241.6 | 201.9 | 3.92 ms | 1.28 ms | 741 / 738 / 725 |
| P2 | `cs2-game-power` | 733.7 | 243.4 | 214.2 | 3.93 ms | 1.28 ms | 733 / 734 / 735 |
| K2 | `cs2-game-power-skip0` | 729.8 | 240.2 | 200.2 | 3.94 ms | 1.29 ms | 726 / 734 / 729 |

**H11 does not hold**: leaving CPU 0 out costs about 1% average FPS and 6% of the 0.1% low. With `HETEROPOLICY` 4
the DPCs already moved to the E-cores, so CPU 0 is no longer worth avoiding, and the game loses one P-core.
`skipFirstCore` stays available for other games or for policy 0, off by default.

`cs2-game-power` itself confirms its gain a fourth time (734-745 FPS against about 668 for `cs2-game`).

- Open: whether policy 4 holds on other games.

## Per-class parking and `HETEROPOLICY` (2026-12-12 06:33Z idle, 06:43Z CS2 menu)

Question: does policy 4 still honour the per-class parking minimums (`CPMINCORES` for class 0 = E, `CPMINCORES1` for
class 1 = P), and does it move interrupts only through parking? `tools/lab/parking-classes.ps1` sets six
combinations on a temporary copy of the active plan (policy 0 and 4, each with E/P minimums 0/0, 100/0 and 0/100),
samples the `ProcessorInformation` counters for 20 s each and restores the original plan. No zSets running.

Idle (CS2 closed):

| Case | P parked (of 16) | E parked (of 12) | DPC % CPU 0 | Int/s P | Int/s E |
| --- | --- | --- | --- | --- | --- |
| policy 0, E 0, P 0 | 13.3 | 12 | 0.85 | 12305 | 1455 |
| policy 0, E 100 | 0 | 0 | 0 | 3169 | 6831 |
| policy 0, P 100 | 13.5 | 12 | 0.6 | 10161 | 1358 |
| policy 4, E 0, P 0 | 15.8 | 10 | 0 | 1000 | 6875 |
| policy 4, E 100 | 0 | 0 | 0 | 2323 | 7032 |
| policy 4, P 100 | 16 | 10 | 0 | 680 | 6529 |

CS2 open in its main menu:

| Case | P parked | E parked | DPC % CPU 0 | DPC % sum P | DPC % sum E |
| --- | --- | --- | --- | --- | --- |
| policy 0, E 0, P 0 | 8 | 2 | 10.6 | 11.5 | 0.3 |
| policy 0, E 100 | 0 | 0 | 10.4 | 10.7 | 0 |
| policy 0, P 100 | 8 | 2 | 11.5 | 12.4 | 0.3 |
| policy 4, E 0, P 0 | 8 | 2 | 1.6 | 1.9 | 13.7 |
| policy 4, E 100 | 0 | 0 | 0 | 0.3 | 16.9 |
| policy 4, P 100 | 8 | 2.1 | 0 | 1.5 | 16.8 |

- **The per-class minimums do not act per class, under either policy.** `CPMINCORES = 100` unparks all 28 logical
  processors (P included); `CPMINCORES1 = 100` changes nothing. This is why `CPMINCORES1 = 100` never showed a gain
  (configs B, C, D): on this machine it is a no-op. It stays in the experiment profiles only as a record.
- **Park order differs.** Idle, policy 0 keeps the favored P-cores (logical 8-11) unparked and parks every E-core;
  policy 4 parks every P-core and keeps two E-cores. Under load both park the 8 SMT siblings of the P-cores (policy 4
  exactly the odd logical processors) and about two E-cores.
- **Policy 4 moves DPCs by itself, not only through parking.** With every core unparked (`CPMINCORES = 100`), policy 0
  still runs about 10% DPC time on CPU 0, while policy 4 runs it on the E-cores and leaves CPU 0 at 0. This corrects
  the earlier reading that the effect was only indirect (interrupts avoiding parked cores): the policy changes which
  processors take DPCs. How (the default interrupt target set, `IrqPolicyMachineDefault`, or the DPC target
  processor) is not established here; studied separately.
- Interrupts/s counts include timer and inter-processor interrupts, so DPC time is the better signal here.

## Community guides reviewed

Two widely shared guides, [valleyofdoom/PC-Tuning](https://github.com/valleyofdoom/PC-Tuning) and Calypto's Latency
Guide (Google Doc), read on 2026-12-12 for items relevant to zSets:

| Item | Guides say | Verdict for zSets |
| --- | --- | --- |
| Game affinity on P-cores, every other logical processor (no SMT) | Both recommend; PC-Tuning insists on measuring core-count scaling because games size worker pools from core counts | Already shipped and measured (+5 to +8%). The no-SMT variant is config F |
| CPU Sets instead of affinity under anti-cheat | Calypto: CPU Sets are not blocked by EAC but are a soft policy | Matches ADR-0011 |
| Reserved CPU Sets | Both: reboot, needs 12+ cores, stress loads still use reserved cores; PC-Tuning: also keeps ISRs and DPCs off the reserved cores; never mix reserved and unreserved CPUs in one affinity | Isolation level 3; only after H10 shows a ceiling worth it |
| Interrupt affinity, MSI mode | Windows services many ISRs/DPCs on CPU 0 by default; measure with xperf first; redo after every driver update | Registry and reboot: out of scope. `ceiling-cs2.ps1` measures CPU 0 interrupt and DPC time; if high, a profile option to leave logical 0-1 out of the game's set is the non-invasive answer |
| XHCI interrupt moderation (IMOD) | Matters for 4-8 kHz mice with several devices on one controller; changed by writing controller registers at boot | Needs a kernel-level register tool, an anti-cheat risk; irrelevant at 1 kHz |
| Idle states off | PC-Tuning: keep them on for most users, avoid with Turbo Boost or SMT | Agrees with "not recommended" |
| Timer resolution | Per process since 2004; Windows 11 can restore the global behavior with a registry value; prefer per process | No action |
| USB device power management, ASPM, ALPM | Turn power saving off everywhere (BIOS and Device Manager) | No evidence for an active device; not in the plan |
| Fixed clocks and voltage on Raptor Lake, mitigations off, disabling devices and drivers | Calypto recommends | Overclocking, security and system changes, out of scope for zSets |
| `RawMouseThrottleDuration` | Windows 11 throttles raw input to background windows | Only background windows; the game is in the foreground |

Both guides stress benchmarking each change, which is what the experiment above does.

## Sources

- Microsoft: [SchedulingPolicy](https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configuration-for-hetero-power-scheduling-schedulingpolicy),
  [HeteroDecreaseThreshold](https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configuration-for-hetero-power-scheduling-heterodecreasethreshold),
  [timeBeginPeriod](https://learn.microsoft.com/en-us/windows/win32/api/timeapi/nf-timeapi-timebeginperiod),
  [CPU Sets](https://learn.microsoft.com/en-us/windows/win32/procthread/cpu-sets),
  [USB selective suspend](https://techcommunity.microsoft.com/blog/microsoftusbblog/demystifying-usb-selective-suspend/270736)
- `HETEROPOLICY` values: [YouShouldKnow note (zh)](https://3304711297.github.io/youshouldknow/CPU%E4%B8%8E%E5%BB%B6%E8%BF%9F/%E5%BC%82%E7%B1%BB%E7%BA%BF%E7%A8%8B%E8%B0%83%E5%BA%A6%E7%AD%96%E7%95%A5%E4%B8%8E%E5%A4%A7%E5%B0%8F%E6%A0%B8%E8%B0%83%E5%BA%A6/)
- Reserved CPU Sets: [Process Lasso docs](https://bitsum.com/apps/process-lasso/docs/rules/reserved-cpu-sets/),
  [freeze report](https://community.bitsum.com/forum/index.php?msg=73794)
- ASPM mechanism: [Red Hat power management guide](https://docs.redhat.com/de/documentation/Red_Hat_Enterprise_Linux/7/html/power_management_guide/aspm)
