# Research

Findings from the lab machine and experiments. Raw data (CSV, ETL, benchmark logs) stays outside the repository; each
note here summarizes it and says where the raw files live.

| Note | Summary |
| --- | --- |
| [2026-12-09-lab-machine.md](2026-12-09-lab-machine.md) | Inventory of the reference machine (i7-14700K): topology, firmware, OS settings, background software |
| [2026-12-09-cs2-baseline.md](2026-12-09-cs2-baseline.md) | First stock CS2 baseline: VSync on vs off, run-to-run noise, CPU/GPU balance |
| [2026-12-09-cs2-zsets-policies.md](2026-12-09-cs2-zsets-policies.md) | First `zsets apply` A/B on CS2: Inverse neutral on an idle desktop, Game +0.9% (H8 holds), Inverse + Game hurts the 1% low while Steam runs on the E-cores (Steam now never touched); Only P-cores stays best (+6.8%) |
| [2026-12-12-power-and-isolation-candidates.md](2026-12-12-power-and-isolation-candidates.md) | Desk research: ranked power, scheduler and isolation candidates, what is folklore, the experiment profiles for H1, H9 and H10, and a review of two community tuning guides |
| [2026-12-12-interrupt-affinity.md](2026-12-12-interrupt-affinity.md) | Where per-device interrupt settings live (MSI, IrqPolicy, temporal target set), why `HETEROPOLICY` 4 moves interrupts to E-cores (steering inside unchanged target sets), why zSets only reads them, and the hidden interrupt steering modes (idle sweep; in CS2 mode 1 -1%, mode 4 -8%, default kept) |
| [2026-12-12-power-plan-tweaks.md](2026-12-12-power-plan-tweaks.md) | Which power plan settings could deserve an app switch: Bitsum Highest Performance, stock plan diff on the lab machine, why maxing the time check interval or idle thresholds saves nothing (HWP, fixed-clock OC), ranked shortlist and the next CS2 bench (`hpcpu`, `links`, optional `noidle`) |
| [2026-12-12-mpo-and-presentation-path.md](2026-12-12-mpo-and-presentation-path.md) | Present modes (independent flip vs composed), how to count MPO planes (`D3DKMTGetMultiPlaneOverlayCaps`, not `dxdiag /x`), the registry values that turn MPO off on old and new builds, and the lab machine's MPO caps (3 planes, build 26300) |
| [2026-12-15-interrupt-cpu-sets.md](2026-12-15-interrupt-cpu-sets.md) | Runtime per-interrupt CPU sets: the undocumented `NtSetSystemInformation` class `0xAA`, kernel symbols, the `Microsoft-Windows-Kernel-Interrupt-Steering` ETW provider; MSI devices have no GSIV for steering, so no user-mode per-device lever exists |
| [hypotheses.md](hypotheses.md) | Open questions the lab milestone must answer, with how to test each |

New experiments start as an issue with the **Experiment** template and end as a note here.
