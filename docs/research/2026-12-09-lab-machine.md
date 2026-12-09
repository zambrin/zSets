# Lab machine inventory (2026-12-09)

Reference machine for every milestone until AMD support starts. Collected with read-only commands; raw files are in
`C:\zsets-lab` on the machine.

## CPU and topology

Source: Sysinternals Coreinfo v4.02 (`coreinfo64 -accepteula`).

| Item | Value |
| --- | --- |
| CPU | Intel Core i7-14700K (Raptor Lake Refresh), family 6 model 183 stepping 1, signature `000B0671` |
| Cores | 8 P-cores with Hyper-Threading + 12 E-cores = 20 cores, 28 logical processors |
| P-cores | Logical 0–15, SMT pairs (0,1) … (14,15). L1D 48 KB, L1I 32 KB, **2 MB L2 per core** |
| E-cores | Logical 16–27. L1D 32 KB, L1I 64 KB per core. **4 MB L2 per cluster of 4**: (16–19), (20–23), (24–27) |
| L3 | 33 MB, shared by all 28 logical processors |
| NUMA / groups | One NUMA node, one processor group |
| ISA | x86-64-v3 (AVX2); no AVX-512 |
| Hybrid flag | `HYBRID *` |

The full Logical to Physical Processor Map is stored as a test fixture
(`tests/ZSets.Core.Tests/Fixtures/i7-14700K.coreinfo-map.txt`) and `zsets topology` must reproduce it line by line.

### What Windows reports (`zsets topology`, 2026-12-09 17:43 UTC)

The JSON fixture `i7-14700K.json` is the real output of `zsets topology --out` on this machine, captured at idle.
It matches Coreinfo exactly (same core map, same three 4 MB E-core L2 clusters, 33 MB L3) and adds what Coreinfo does
not show:

| Field | Value | Meaning for zSets |
| --- | --- | --- |
| CPU Set IDs | `0x100`–`0x11B` (= `0x100` + logical index) | Policies must use these IDs, never the logical index |
| `CoreIndex` | P-cores: index of the first thread (0, 2, … 14); E-cores: own index | SMT siblings share `CoreIndex`, as assumed |
| `EfficiencyClass` | P = 1, E = 0 | Two-tier hybrid |
| `LastLevelCacheIndex` | 0 for all | One L3 domain |
| `SchedulingClass` | **P4 and P5 (logical 8–11) = 2**, other P-cores = 1, E-cores = 0 | P4 and P5 are the favored cores (highest turbo). The game's main thread benefits most from them, so Inverse must never place background work there |
| Parked flags | At idle, 21 of 28 logical processors parked; at least one thread of P1, P2, P4, P5 awake, all E-cores parked | Stock Balanced parks aggressively (consistent with `CPMINCORES1` = 0%); hypothesis H5 |

## Firmware

| Item | Value |
| --- | --- |
| Board firmware | AMI, BIOS `F13b`, released 2026-11-08 (SMBIOS 3.6) |
| Microcode | Revision **0x137** (Coreinfo "Microcode signature"), newer than the 0x12B / 0x12F Vmin-shift fixes for Raptor Lake |
| Intel power profile | **Intel Default** |
| HT / E-cores | Both enabled (Coreinfo shows 28 logical processors and `HTT *`) |

Note: the registry value saved in `microcode.txt` did not come out as readable text; Coreinfo's value is the one used.

## Operating system settings

| Setting | State |
| --- | --- |
| Hypervisor | **Present** (Coreinfo `HYPERVISOR *`; `VMX -` because the hypervisor hides it). Most likely VBS / Memory Integrity or another Hyper-V feature. |
| Game Mode | On |
| Game Bar | On |
| Hardware-accelerated GPU scheduling (HAGS) | On |
| Overlays | Off |
| Power plan | Stock Balanced, never edited. Reset path: `powercfg -restoredefaultschemes` |
| Restore point | Created ("before zSets") |

Balanced plan values captured on 2026-10-24 (`powercfg /qh`): `SCHEDPOLICY`/`SHORTSCHEDPOLICY` = 5 (automatic),
`HETEROPOLICY` = 0, `CPMINCORES` = 4%, `CPMINCORES1` (P-cores) = 0% (all P-cores may park),
`HETEROCONTAINMENTPOLICY` = 1, `PERFEPP` = 33 on AC, `PERFBOOSTMODE` = 2, `PERFAUTONOMOUS` = 1.

**Why the hypervisor matters:** with VBS on, Windows runs as the root partition of Hyper-V. Scheduling still sees the
real topology (Coreinfo reports P/E cores correctly), but interrupt and timer behavior can differ slightly. Every
baseline must record whether VBS is on (`msinfo32` → "Virtualization-based security"), and we do not ask users to turn it
off.

## Background software (Inverse policy candidates)

Top processes by accumulated CPU time at capture, grouped. None of these should share cores with a game.

| Group | Processes |
| --- | --- |
| Browsers and web views | `chrome` (many), `msedgewebview2` |
| Media and chat | `Spotify`, `Discord` |
| Game launchers | `steam`, `steamwebhelper`, `Battle.net`, `EADesktop`, `EABackgroundService`, `EACefSubProcess`, `EpicGamesLauncher`, `XboxPcApp` |
| Overlays | `EOSOverlayRenderer-Win64-Shipping`, `NVIDIA Overlay` |
| Peripherals and cooling | `SteelSeriesEngine`, `SteelSeriesGGEZ`, `RazerAppEngine`, `FanControl` |
| Sync and other apps | `GoogleDriveFS`, `CrossDeviceService`, desktop chat and assistant apps |
| Windows | `MsMpEng` (Defender), `SearchIndexer`, `WmiPrvSE`, `svchost` |

**Never touch** (system or latency-critical), also present: `dwm` (runs at High), `csrss`, `lsass`, `services`,
`audiodg`, `System`, `Memory Compression`, `NVDisplay.Container`, `nvcontainer`.

Notes for the policy engine:

- `dwm` runs at High priority and must keep access to P-cores.
- `Spotify` and one `chrome` process run at AboveNormal; Inverse lowers them only during the session.
- Peripheral engines (SteelSeries, Razer) are moved to E-cores but **not** EcoQoS'd until the lab checks input latency.
- `MsMpEng` is a protected process; CPU Sets calls on it are expected to fail with access denied and must be skipped.

## Measurement tools

PresentMon and CapFrameX are **not installed yet**. See [the baseline runbook](../runbooks/baseline-cs2-presentmon.md).
