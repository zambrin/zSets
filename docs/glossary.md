# Glossary

| Term | Meaning |
| --- | --- |
| **Logical processor (LP)** | A hardware thread the scheduler can run code on. A P-core with Hyper-Threading has two. |
| **Physical core** | One execution core. Coreinfo calls it "Physical Processor". |
| **P-core / E-core** | Intel hybrid Performance and Efficient cores. Windows tells them apart by `EfficiencyClass`. |
| **EfficiencyClass** | Number Windows reports per CPU Set. Higher means faster and less efficient. |
| **SMT / Hyper-Threading / HT** | Two logical processors sharing one physical core. Their pair is called *siblings*. |
| **L2 cluster** | Cores sharing one L2 cache. On Raptor Lake, four E-cores share 4 MB of L2. |
| **CCD** | Core Complex Die on AMD Ryzen. Each CCD has its own L3; crossing CCDs costs latency. |
| **LLC** | Last-level cache (L3). `LastLevelCacheIndex` groups cores by LLC. |
| **CPU Set** | Windows abstraction (since Windows 10) for a logical processor that processes and threads can be steered to. Soft: the OS can still run the thread elsewhere if it must. |
| **CPU Set ID** | The number passed to `SetProcessDefaultCpuSets`. Not the same as the logical processor index (`0x100` + index on current Windows). |
| **Affinity** | Hard restriction of a process or thread to a mask of logical processors. zSets avoids it ([ADR-0003](adr/0003-cpu-sets-over-affinity.md)). |
| **Parked** | A core the power manager has put to sleep. Shown in `zsets topology` as `Parked`. |
| **EcoQoS** | Power throttling mode for a process (`ProcessPowerThrottling`). Windows prefers E-cores and low clocks for it. |
| **Thread Director** | Intel hardware feedback that tells Windows which threads benefit from P-cores. |
| **Game / Inverse / Inverse + Game** | zSets policies: steer the game, steer the background away, or both ([ADR-0004](adr/0004-three-policies-game-inverse-combined.md)). |
| **Undo journal** | File (`%LOCALAPPDATA%\zSets\journal.json`) where zSets records every change and the previous value before applying it; `zsets restore` replays it ([applying.md](applying.md)). |
| **Holding** | `zsets apply` staying open, picking up new processes every 2 s and restoring when stopped ([ADR-0013](adr/0013-write-ahead-undo-journal-and-hold-mode.md)). |
| **Process key** | Process ID plus creation time; tells a process apart from a later one that reuses its ID. |
| **Baseline** | Performance measured with zSets off, used to judge every policy. |
| **1% low** | Average FPS of the slowest 1% of frames. |
| **p99 frame time** | Frame time below which 99% of frames fall. |
| **PresentMon** | Intel's open-source tool that records per-frame timing through ETW. |
| **ETW** | Event Tracing for Windows. zSets uses it to see processes start and stop without polling. |
| **VBS / HVCI** | Virtualization-based security / Memory Integrity. When on, Windows runs on a hypervisor (Coreinfo shows `HYPERVISOR *`). |
| **Game Sessions** | The per-game mode: profile, game chain, policy and optional session power plan while the game runs. Not Windows' own *Game Mode* ([ADR-0019](adr/0019-process-sets-mode.md)). |
| **Process Sets** | The per-app mode: a rule that puts an app and its children on chosen cores, always, with no profile or power plan ([process-sets.md](process-sets.md)). |
| **Profile** | JSON file that names a game's executables, a policy and its core layout ([policies.md](policies.md)). |
| **Plan** | What the policy engine decides for one profile on one machine: cores, actions, skipped processes, warnings. `zsets plan` prints it. |
| **Never-touch list** | Processes no policy ever steers (`audiodg`, `dwm`, `csrss`, driver hosts, anti-cheat, ...). Profiles can add to it, never remove ([ADR-0012](adr/0012-never-touch-list-and-session-scope.md)). |
| **Preferred / favored cores** | Cores with the highest `SchedulingClass` (P4 and P5 on the i7-14700K). They never get background work. |
| **No-SMT profile** | Game gets one thread per P-core; the SMT siblings stay idle and are not given to the background. |
