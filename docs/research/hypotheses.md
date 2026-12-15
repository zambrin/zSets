# Open hypotheses

Each hypothesis becomes an **Experiment** issue in the Lab milestone. A hypothesis is closed with numbers or a trace,
never by reasoning alone.

| # | Hypothesis | Why it matters | How to test |
| --- | --- | --- | --- |
| H1 | **Holds (2026-12-12):** `HETEROPOLICY` affects where interrupts and DPCs run, not only threads (steering inside unchanged target sets, see [interrupt affinity](2026-12-12-interrupt-affinity.md)) | Changing it could move driver work onto P-cores used by the game | `ceiling-cs2.ps1` under `cs2-game-power-epp0` vs `cs2-game-power-hetero4` (interrupt and DPC time per core class); ETW CPU trace if it moves |
| H2 | **Not planned (2026-12-15, #7).** The short-thread threshold (`SHORTSCHEDPOLICY`) default sends short game threads to E-cores | Short render-submit threads on E-cores hurt frame pacing | Trace thread placement of the game during the benchmark map |
| H3 | **Does not hold (2026-12-15, #8).** A process's default CPU Set is inherited by child processes. On build 26300 a parent with sets 0x110/0x111 started powershell, cmd, ping and conhost children and a grandchild: all had no default CPU Set and full affinity (`tools/lab/h3-inherit.ps1`; job objects and attribute lists not tested) | Launchers start games as children; Inverse on a launcher could leak to the game | Set CPU Sets on a test parent, start a child, read `GetProcessDefaultCpuSets` on it |
| H4 | EcoQoS on background processes reduces game frame-time variance without hurting input latency | It is the core idea of the Inverse policy | A/B on the CS2 benchmark map with a fixed background set; check `MsAllInputToPhotonLatency` |
| H5 | **Does not hold (2026-12-12).** Keeping P-cores unparked (`CPMINCORES1` > 0) during a session improves 1% lows on the 14700K | Stock Balanced lets every P-core park | A/B with the zSets test plan vs stock, 3 runs each |
| H6 | **Not planned (2026-12-15, #11).** VBS / Memory Integrity changes the size of any gain | The lab machine runs with a hypervisor | Record VBS state in every result; one optional run with VBS off, restored afterwards |
| H7 | 24 job threads on 16 P-core logical processors queue up | Game policy on all P-cores may lose to stock on Battlefield 6 | Compare Game (P only) vs P + 2 E clusters with matching job count |
| H8 | A default CPU Set of P-cores leaves CS2's thread pool at 19 workers, unlike the in-game "Only P-cores" (7) | The game sizes its pool from physical cores; 19 workers on 16 P-core threads may queue and lose to the built-in option | Apply the `cs2-game` profile with zSets (`zsets plan` already warns about it), read `sys_info` in the console, and A/B against config E of the CS2 baseline |
| H9 | Energy performance preference 0 (`PERFEPP`, `PERFEPP1`) during a session raises 1% lows at high FPS | Cores ramp faster at partial load; stock Balanced uses 33 | A/B `cs2-game-power` vs `cs2-game-power-epp0` |
| H10 | Other work uses a meaningful share of the P-cores during a match | It caps what any isolation (services, Reserved CPU Sets, interrupt steering) can win | `tools/lab/ceiling-cs2.ps1` under `cs2-game`; then A/B `cs2-game-power-epp0` vs `cs2-isolate` |
| H11 | **Does not hold (2026-12-12), -1% FPS.** Leaving logical 0-1 out of the game's CPU Set keeps the main thread away from interrupts and DPCs and raises FPS on top of `HETEROPOLICY` 4 | The main thread spends 35-40% of its time on CPU 0 (traces) | A/B `cs2-game-power` vs `cs2-game-power-skip0` |
