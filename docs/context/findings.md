# Lab findings in one page

All numbers are CS2 on the community benchmark map, i7-14700K, 1280x960 low, average FPS / 1% low, 3 runs per config
unless noted. Full method and raw-data locations are in the linked notes.

## CPU Sets and policies

| Finding | Note |
| --- | --- |
| Stock ~660 / 222. In-game "Only P-cores" +3.8% to +6.8%; CS2 sizes its pool from physical cores (7 vs 19 workers) | [cs2-baseline](../research/2026-12-09-cs2-baseline.md) |
| zSets Game alone +0.9% (H8 holds); Inverse neutral on an idle desktop | [cs2-zsets-policies](../research/2026-12-09-cs2-zsets-policies.md) |
| Steam on E-cores causes 20-47 ms hitches → `steam*` is built-in never-touch for background; Discord on E is fine | same note |
| Game chain (launcher + helpers on P): game +5.4%, inverse-game +5.4% with best 0.1% low; Only P-cores + chain +8% | same note, ADR-0014 |
| Task Manager's leaf needs EcoQoS + Idle: with Inverse (EcoQoS + BelowNormal) all 7 Spotify processes had EcoQoS but only the renderer Chromium had put in Idle showed the leaf. Children started during a session inherited BelowNormal and kept it after restore (fixed: journaled as inherited) | [applying](../applying.md) |

## Power

| Finding | Note |
| --- | --- |
| `HETEROPOLICY` 4 is the one setting that pays: +6% on stock, ~740 vs ~668 with `cs2-game` (confirmed 4 rounds). It moves DPCs and interrupts off CPU 0 / P-cores to E-cores, also when every core is unparked | [power-and-isolation](../research/2026-12-12-power-and-isolation-candidates.md) |
| `cs2-game-power` = `cs2-game` + `HETEROPOLICY` 4 + USB selective suspend off (shipped `boost` plan) | [power.md](../power.md) |
| No gain: P-core parking (`CPMINCORES1` has no effect; `CPMINCORES` acts on all cores), isolation, no-SMT, skip CPU 0/1 (-1%, option kept off), EPP 0 (maybe 0.1% low) | same note, [hypotheses](../research/hypotheses.md) H5, H9-H11 |
| Placebo or not worth it: USB suspend/ASPM for FPS, maxing time check interval or idle thresholds (HWP decides) | [power-plan-tweaks](../research/2026-12-12-power-plan-tweaks.md) |
| Disable idle: mouse polling p99 0.46 → 0.42 ms, no FPS data → Experimental opt-in only | same note |

## Interrupts

| Finding | Note |
| --- | --- |
| Windows' "Temporal" target sets are computed by Windows and identical under policy 0 and 4; steering picks a CPU inside them, `HETEROPOLICY` changes the class preference | [interrupt-affinity](../research/2026-12-12-interrupt-affinity.md) |
| Hidden steering modes (`SUB_INTSTEER`): mode 1 -1%, mode 4 -8% → default kept | same note |
| No user-mode per-device steering: `NtSetSystemInformation` `0xAA` (interrupt CPU sets) only matches line GSIVs, MSI devices are tracked as `Gsiv 0xFFFFFFFF`; line IRQ 17 refused every mask. ETW provider `Microsoft-Windows-Kernel-Interrupt-Steering` shows live retargets (#62) | [interrupt-cpu-sets](../research/2026-12-15-interrupt-cpu-sets.md) |
| Steering ignores `Affinity Policy` (line and MSI); with steering off (`InterruptSteeringFlags` `0x1`) each device sits on the first LP of a small block, masks never spread. Global flags: `0x10` puts interrupts back on P-cores under `HETEROPOLICY` 4, `0x4` removes the interleaved partitions, `0x2` no effect (#65) | [interrupt-cpu-sets](../research/2026-12-15-interrupt-cpu-sets.md) |
| Per-device Affinity Policy / MSI edits are persistent and need a device restart → read-only by default, opt-in Experimental later (#45) | same note |

## Display

| Finding | Note |
| --- | --- |
| Lab GPU exposes 3 MPO planes (build 26300); CS2 runs 100% Hardware Composed: Independent Flip | [mpo-and-presentation-path](../research/2026-12-12-mpo-and-presentation-path.md) |
| MPO off (`DisableOverlays` + `OverlayTestMode`) + reboot → 99.9% Composed: Flip, ~94 ms until displayed with a stretched resolution. Warn stretched players | same note, ADR-0018 |
| Plane count comes from `D3DKMTGetMultiPlaneOverlayCaps`; `dxdiag /x` says "Unknown" | same note |

## Open questions

Does `HETEROPOLICY` 4 hold on other games (Battlefield 6)? Native-resolution MPO off was not tested.
