# 0003. Steer processes with CPU Sets, not affinity

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

Windows offers two ways to keep a process on chosen cores:

- **Affinity** (`SetProcessAffinityMask`): a hard mask. The scheduler can never run the process elsewhere, even when those
  cores are busy. Games that size thread pools from the affinity mask also start fewer threads.
- **CPU Sets** (`SetProcessDefaultCpuSets`, Windows 10+): a soft preference that the scheduler honors under normal load
  but may override, and that interacts correctly with Thread Director, core parking and power management.

Opening a process for CPU Sets only needs `PROCESS_SET_LIMITED_INFORMATION`, the smallest right that exists.

## Decision

CPU Sets are the main lever. Affinity is a fallback only for cases where CPU Sets are proven not to work, behind an
explicit per-profile switch, and never the default.

## Consequences

- Steering is soft: a game can still use other cores under pressure, which avoids stutter from starvation.
- The game still sees all logical processors through `GetSystemInfo`, so its thread pool size does not change. Profiles
  must take that into account (risk: 24 job threads queued on 16 P-core threads).
- Whether CPU Sets are inherited by child processes is an open hypothesis for the lab milestone.

## Alternatives considered

- **Affinity everywhere** (what Process Lasso does by default): simpler, but hard and visible to the game.
- **Thread-level CPU Sets** (`SetThreadSelectedCpuSets`): finer control, but needs `THREAD_SET_LIMITED_INFORMATION` on
  each thread of the game and per-thread knowledge. Kept as a future option.
