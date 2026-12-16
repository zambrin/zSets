# Runtime per-interrupt CPU sets (2026-12-15)

Can a user-mode tool steer one device's interrupts at runtime, the way the power plan steers them, without a driver and
without the persistent `Affinity Policy` registry keys? Short answer: **no**. Windows has the mechanism, but the only
user-mode entry point cannot address MSI devices (GPU, USB, NIC) and refused every mask on a line interrupt. Issue #61.

Context: under `HETEROPOLICY` 4 the maintainer felt a slight latency cost in game. Interrupts and their DPCs land on
E-cores (the DPC runs where the ISR ran), which are slower and sit in shared-L2 clusters away from the game's P-cores,
much like a second CCD. Pinning the GPU to a spare P-core with `Affinity Policy` works but takes the device out of
steering and is persistent ([interrupt affinity](2026-12-12-interrupt-affinity.md)). The question was whether the
steering engine itself can be told "steer this device, but only inside this set".

## The kernel's steering engine

Public symbols for the lab kernel (ntoskrnl 10.0.26100.10248, `ntkrnlmp.pdb` from the Microsoft symbol server) name
the parts:

- `KiIntSteer*` (connect, distribute, periodic rebalance, `KiIntSteerSetDestination`), driven by power settings through
  `PopIntSteerSetMode`, `PopIntSteerSetPerProcTrigger`, `PopIntSteerSetTimeUnparkTrigger` (`GUID_INTSTEER_MODE`,
  `..._LOAD_PER_PROC_TRIGGER`, `..._TIME_UNPARK_TRIGGER`, the hidden `SUB_INTSTEER` subgroup).
- A CPU set restriction per interrupt: `KeIntSteerAssignCpuSet` (per interrupt object, **not exported**) and
  `KeIntSteerAssignCpuSetForGsiv` (per GSIV), reached from user mode by `NtSetSystemInformation` class `0xAA`.

## The user-mode entry points

| Class | Name | Direction | Buffer | Lab result (elevated) |
| --- | --- | --- | --- | --- |
| `0xAA` | `SystemInterruptCpuSetsInformation` | set | `{ULONG Gsiv @0; USHORT Group @4; ULONGLONG CpuSets @8}`, 16 bytes; needs `SeIncreaseBasePriorityPrivilege` | see below |
| `0xAD` | `SystemAffinitizedInterruptProcessorInformation` | query | `KAFFINITY_EX` | OK, `0xFFFFFFF` (all 28 LPs) |
| `0xB4` | `SystemInterruptSteeringInformation` | query (Ex) | in `{Gsiv, Controller, Edge, Primary, GROUP_AFFINITY}`, out `ULONG` (bit 0 Enabled) | `STATUS_ACCESS_DENIED` for every input, even as admin |

How `0xAA` behaves, from the symbols and the lab runs:

- `KeIntSteerAssignCpuSetForGsiv` walks the steering engine's list of tracked interrupt lines and matches the GSIV. No
  match returns `STATUS_NOT_FOUND`. GSIV `0xFFFFFFFF` clears the assignment of every line (lab: `STATUS_SUCCESS`,
  a useful "undo all").
- On a match, a line that is not under steering returns `STATUS_NOT_SUPPORTED`, a group mismatch
  `STATUS_INVALID_PARAMETER`. The `CpuSets` value is turned into an affinity mask that must be non-empty, in the same
  group and inside the line's allowed affinity, else `STATUS_UNSUCCESSFUL`.

| Run | GSIV | Mask | Status |
| --- | --- | --- | --- |
| Wi-Fi (MSI, Device Manager IRQ -62) | `0xFFFFFFC2` | `0xFFFFFFF` | `0xC0000225` NOT_FOUND |
| GPU (MSI, IRQ -60) | `0xFFFFFFC4` | `0x3`, `0xFFFFFFF` | `0xC0000225` NOT_FOUND |
| NVIDIA HDMI audio (line IRQ 17) | `0x11` | `0xFFFFFFF`, `0x3`, `0x9`, `0x1111` | `0xC0000001` UNSUCCESSFUL |
| Clear all | `0xFFFFFFFF` | `0x0` | `0x00000000` |

`0x1111` is exactly the set ETW showed IRQ 17 being steered across (LPs 0, 4, 8, 12), so the `CpuSets` encoding is not
a plain logical-processor mask; it stays unresolved. Nothing was ever applied (every set failed; clear-all succeeded).

## ETW: the steering engine's own log

The kernel registers the manifested provider **`Microsoft-Windows-Kernel-Interrupt-Steering`**
`{951b41ea-c830-44dc-a671-e2c9958809b8}` (keyword `IntSteer`); `tracerpt` decodes it. 30 s capture with a video playing
(`logman start intsteer -p "{951b41ea-c830-44dc-a671-e2c9958809b8}" 0xFFFFFFFFFFFFFFFF 0xFF -o ... -ets`):

| Event | Fields | Count |
| --- | --- | --- |
| `InterruptSteeringProcChange` | ProcIndex, DeviceInterrupts | 28,420 |
| `InterruptSteeringMaskChange` | LoadPercent, GsivCount (86), MaskCount, GroupCount, Mask (e.g. `0x505`, `0x606`) | 1,015 |
| `InterruptSteeringStateRetarget` | Gsiv, Group, NewTarget, OldTarget, Vector, ServiceRoutine, IsrLoad, DpcLoad | 409 |

The key finding: **every MSI interrupt is tracked with `Gsiv = 0xFFFFFFFF`** (vectors 0x51, 0x61 and 0xA0 in the
capture). Only line interrupts carry a real GSIV (IRQ 17 was retargeted between LPs 0, 4, 8 and 12). Since `0xFFFFFFFF`
means "clear all" to `0xAA`, the GSIV path can never name a single MSI device. The per-object call would, but it is not
exported, so using it needs kernel code, which [ADR-0005](../adr/0005-non-invasive-by-design.md) rules out.

## Follow-up: flags, policies and partitions

The maintainer asked for a per-device "device to core group" map that keeps steering. Everything below was measured on
the lab i7-14700K (28 LPs: P-core *n* = LPs 2n and 2n+1, E-core modules 16-19, 20-23, 24-27) with `HETEROPOLICY` 4,
VBS/HVCI on, a video playing (CS2 open for the policy A/B), one reboot per flag value and a 30 s capture of the
steering provider ([`intsteer-capture.ps1`](../../tools/lab/intsteer-capture.ps1), summarized by
[`intsteer-summary.py`](../../tools/lab/intsteer-summary.py)). Device sets come from
[`irq-inventory.ps1`](../../tools/lab/irq-inventory.ps1).

### `InterruptSteeringFlags`

`HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Kernel\InterruptSteeringFlags` (REG_DWORD, read at boot) feeds
`KiInterruptSteeringFlags` through the `CmControlVector`. It is undocumented. Bits found in `KiIntSteerInit` and
`IntPartGetProcessorEfficiencyClass`, then tested. `0x10` makes `IntPartGetProcessorEfficiencyClass` return class 0 for every LP, so
the interrupt partitions stop seeing P and E (it does not restrict interrupts to P-cores); `0x4` changes the argument
`KiIntSteerInit` passes to `IntPartCreate`; `0x1` makes `KiIntSteerInit` skip setup.

| Value | Effect measured | Scope |
| --- | --- | --- |
| none | Two interleaved partitions, `0x9999999` (one thread of every P-core, 6 E-cores) and `0x6666666` (the rest); steering moves interrupts inside each; device interrupts P 33% / E 67% under `HETEROPOLICY` 4 | global |
| `0x1` | **Steering off**: the provider logs nothing. Each device gets a small static block (0-3, 4-7, 8-11, 12-15, 16-23, 24-27, or a single LP) and is delivered to the **first LP of it**, never moved | global |
| `0x2` | No change (skips the active-group check; only matters past 64 LPs) | global |
| `0x4` | **No partitions**: every device's set is `0xFFFFFFF`; steering still runs, retargets ~15x more often and uses one thread per P-core | global |
| `0x10` | Changes the efficiency class used for interrupts: under `HETEROPOLICY` 4 device interrupts go back to P-cores (P 33% -> 72%) | global |
| `0x14` | Both: one partition (`0xFFFFFFF`) and class-blind. Steering masks are mostly one thread per P-core (plus at most one E-core), P 72% / E 28%, and the busy group barely moves (4 retargets in 30 s, LP 0 <-> LP 2); LP 0 showed 15.5% DPC time right after boot | global |

### Affinity Policy against steering

- **Steering on:** `DevicePolicy` 4 with `AssignmentSetOverride` `0x5500` (LPs 8, 10, 12, 14) on the HDMI audio
  controller was **ignored**, both as a line interrupt (IRQ 17) and after switching it to MSI. Its vector, identified
  by its ISR load counter resetting on a device restart, kept being retargeted to LPs 16, 14, 12, 11, 24 and 23.
- **Steering off (`0x1`):** the policy is honoured, but only as "pick a block". The GPU with `0x5500` got the 4-LP block
  8-11 and **all** its interrupts landed on LP 8 (4.6% interrupt time; 57/s on LP 8 without the policy). Without the
  policy a device restart moved it to block 12-15, again only on LP 12 (8.7% with CS2). A multi-LP mask never spreads
  load; this matches the community observation that multi-core masks must be contiguous and "stay on one core".
- Interrupts that share an LP at a steering decision are moved together, which is why several vectors show identical
  retarget histories. It is not a per-device group.

So, on this platform, only steering spreads a device's interrupt load over several cores, and only over time (each
MSI has one destination at a time). Steering takes no per-device input from the registry.

### Where the static blocks come from: x2APIC clusters

The blocks seen with steering off are the CPU's **x2APIC logical clusters**. In x2APIC cluster mode the cluster is
`APIC ID >> 4`, and an interrupt's logical destination can only name CPUs of one cluster. The ACPI MADT of the lab
machine ([`apic-topology.ps1`](../../tools/lab/apic-topology.ps1), read-only) gives:

| Cluster | APIC IDs | LPs |
| --- | --- | --- |
| 0 | 0, 1, 8, 9 | 0-3 (P-cores 0-1; each P-core takes 8 APIC IDs) |
| 1 | 16, 17, 24, 25 | 4-7 |
| 2 | 32, 33, 40, 41 | 8-11 |
| 3 | 48, 49, 56, 57 | 12-15 |
| 4 | 64-78 (even) | 16-23 (two E-core modules) |
| 5 | 80-86 (even) | 24-27 |

That is exactly 0-3, 4-7, 8-11, 12-15, 16-23 and 24-27. It also explains the community rule that an `Affinity Policy`
mask must be "contiguous, two cores": a mask that crosses clusters cannot be one hardware destination. The HAL picks a
cluster per device (`HalpInterruptNextCluster` rotates through them, which is why a restarted device can land in
another block) and the interrupt is delivered to one LP of it. With steering on, the same hardware is used; the kernel
just rewrites the destination over time. Boot options `MAXAPICCLUSTER` / `MAXPROCSPERCLUSTER` exist in the HAL
(`HalpInterruptMaxClusterSize`, `HalpInterruptForceClusterMode`) and change the cluster shape; not tested.

### KGroups: simulated hybrid classes

`HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Kernel\KGroups\<NN>` (NN = two-digit processor group) with a
`SmallProcessorMask` value makes Windows treat those LPs as the efficiency ("small") class. It is read once at boot by
`PoInitSystem` -> `PopDetectSimulatedHeteroProcessors` -> `PopReadLegacySimulatedArchitecturalClasses`; this build
accepts `REG_DWORD` or `REG_QWORD` (4 or 8 bytes), so all 64 LPs of a group can be covered. A newer format
(`PopReadSimulatedHGSClasses`, `PopReadSimulatedProcessorClass`) reads per-processor classes and `Efficiency`,
`Performance` and `HWFeedback` subkeys. On a dual-CCD Ryzen this could make the hetero scheduler, `HETEROPOLICY`,
per-class parking and the interrupt partitions treat CCD1 as E-cores. Not needed on the Intel lab machine; filed for
the AMD phase as #66 ([community notes](https://github.com/zodiacon/WindowsInternals/issues/25)).

The same kernel table (`CmControlVector`) lists other undocumented `Session Manager\Kernel` values close to this work,
untested: `HeteroSchedulerOptions` / `HeteroSchedulerOptionsMask`, `CacheAwareScheduling`, `HeteroFavoredCoreFallback`,
`ForceParkingRequested`, `PerfIsoEnabled` / `CacheIsoBitmap`, and the `HgsPlus*` thresholds; under `Power`:
`HeteroMultiCoreClassesEnabled`, `HeteroMultiClassParkingEnabled`, `BootHeteroPolicyOverride`.

### Steering load threshold (`PERPROCLOAD`)

Power setting `SUB_INTSTEER` (`48672f38-7a9a-4bb2-8bf8-3d85be19de4e`) / `PERPROCLOAD`
(`73cde64d-d720-4bb2-a860-c755afe77ef2`), in tenths of a percent, default 50. With `InterruptSteeringFlags` 0x14,
`HETEROPOLICY` 0 and CS2 running, lower values spread interrupts sooner:

| PERPROCLOAD | Retargets / 30 s | LP 0 interrupt / DPC |
| --- | --- | --- |
| 50 | 0 | 4.4% / 10.8% |
| 20 | 0 | 6.3% / 8.6% |
| 10 | 16 | 4.5% / 5.8% |
| 5 | 104 | 2.6% / 2.9% |

`MODE` 1 (any processor) was worse: one mask of all 28 LPs, LP 0 at 10.4% / 13.4%.

> **Warning:** `PERPROCLOAD` **0** crashed the lab PC and it no longer booted (2026-12-16). Recovery: WinRE command
> prompt, `reg load` the offline `SYSTEM` hive and delete the setting's key under
> `ControlSet00x\Control\Power\User\PowerSchemes\<scheme>\48672f38-...\73cde64d-...`. Anything in zSets that writes
> this value must clamp it (minimum 5).

### MSI-X messages and steering

The GPU exposes 9 MSI-X messages, but its `MessageNumberLimit` is 1 by default. With the limit raised to 9 (registry
`MessageSignaledInterruptProperties`, device restart) on `0x14` / `HETEROPOLICY` 0 with CS2 running, a 5 s kernel ISR
trace ([`isr-capture.ps1`](../../tools/lab/isr-capture.ps1), [`isr-summary.py`](../../tools/lab/isr-summary.py)) showed:

- The driver really uses several messages: message 0 (11.6k ISRs, LP 1), message 2 (7.7k, LP 2), message 4 (48, LP 4),
  all through `dxgkrnl`'s ISR. `nvlddmkm` DPCs split evenly between LP 1 and LP 2 (with one message they all ran on
  one LP).
- Steering retargets each message on its own (vectors of messages 2 and 4 were moved separately). Message 0 stayed on
  LP 1 together with the ASMedia xHCI and a KMDF interrupt, the group that moves together all day.
- NVMe (policy 5, `SpreadMessagesAcrossAllProcessors`, from the inbox INF) keeps queue message N on LP N, not steered.

The limit of 1 is NVIDIA's default; whether raising it is stable long-term is not known yet.

### How policy 5 (spread) picks a processor

Read from `pci.sys` / `acpi.sys` 10.0.26100.10248 / .9818 with public symbols (lab copies in `C:\zsets-lab\re`):

- `pci.sys` owns the decision: `PciPopulateMsiRequirements` -> `PciGetMessagePolicy` -> `PciGetMessageDevicePolicy`
  reads `Interrupt Management\Affinity Policy`.
- `DevicePolicy` 5 with one message becomes `IrqPolicyOneCloseProcessor`, or `MachineDefault` when steering is on.
  With several messages, each message becomes `IrqPolicySpecifiedProcessors` with a single-bit mask.
- The bit comes from `PciGetMessageAffinityMask`: a global rotor (`PciRoundRobinIndex`) over NUMA nodes, each node
  with a "current CPU" cursor that advances to the next active LP and wraps. All spread devices share it; it is
  rebuilt only when the active CPU count changes. There is no efficiency class filter, so E-cores get messages.
- `acpi.sys` (IRQ arbiter, `ProcessorpFindIdtEntriesApic`) only picks the IDT vector on that CPU. Partition and
  class-aware selection (`ProcessorpSelectProcessorSetFromPartitions`, `IntPartArbInit`) runs only for steered
  interrupts with policy 6 (`AllProcessorsInMachineWhenSteered`).

So the spread map is deterministic but depends on how many messages earlier devices took and on every device
restart. On the lab the NVMe started at LP 0 and the GPU (9 messages) at LP 18, so its busy messages landed on
E-cores. Spread is not a way to choose P-cores.

### Per-device steering exists only for drivers

`IoSteerInterrupt` (exported, undocumented) is the only caller of `KeIntSteerAssignCpuSet`: it gives one interrupt a
CPU set **inside** steering. It needs the interrupt connection object, which only the driver that connected the
interrupt has. Of 890 `.sys` files on the lab machine only `portcls.sys` (audio) imports it; no GPU, NIC, NVMe or USB
driver does. A third-party driver cannot call it for someone else's interrupt, and a filter driver can only change the
resource requirements, which is the same static policy as above. Kernel code is out of scope anyway
([ADR-0005](../adr/0005-non-invasive-by-design.md)), and a new driver in the GPU stack is exactly what anti-cheats
distrust.

### Hypervisor layer

With VBS on, Windows runs as the Hyper-V root partition and the hypervisor uses interrupt remapping
([`hv-interrupt-probe.ps1`](../../tools/lab/hv-interrupt-probe.ps1)). Retargets go through the HAL
(`HalpIsHvRemappingInterrupts`, `HvlRetargetDeviceInterrupt` hypercall); the decision itself is still made by the
kernel's steering engine, so there is no extra policy knob below it that user mode can reach. A run with
virtualization off is tracked in #64.

## Conclusion

- No user-mode, per-device, session-scoped interrupt steering exists, and no registry setting maps "device to core
  group" while keeping steering. Steering ignores `Affinity Policy`; without steering a device sits on one LP.
- The levers are global: `HETEROPOLICY` and the `SUB_INTSTEER` settings (session-scoped, already in profiles), and the
  boot-time `InterruptSteeringFlags` bits `0x10` (interrupts on P-cores under `HETEROPOLICY` 4) and `0x4` (one
  partition). The flags need a reboot, so they can only be opt-in Experimental items, never part of a game session.
- `0xAA` only reaches line interrupts (HDMI audio, GPIO, I2C on the lab machine), not the devices that matter for games.
- The ETW provider is useful on its own: a live, read-only view of where Windows steers each interrupt, with ISR and
  DPC load. Issue #62 tracks a steering monitor built on it.
- Performance of `0x10` and `0x4` in games is not measured yet (#65).

Tooling: [`tools/lab/intcpuset-probe.ps1`](../../tools/lab/intcpuset-probe.ps1) (`-Mode Query` read-only, `-Mode Set`
changes routing until reboot or `-Gsiv 0xFFFFFFFF -Mask 0x0`),
[`intsteer-capture.ps1`](../../tools/lab/intsteer-capture.ps1) (elevated, 30 s ETW capture plus conditions),
[`intsteer-summary.py`](../../tools/lab/intsteer-summary.py) and
[`hv-interrupt-probe.ps1`](../../tools/lab/hv-interrupt-probe.ps1) and
[`apic-topology.ps1`](../../tools/lab/apic-topology.ps1) (read-only), [`isr-capture.ps1`](../../tools/lab/isr-capture.ps1) (elevated) with
[`isr-summary.py`](../../tools/lab/isr-summary.py). Raw data on the lab machine:
`C:\zsets-lab\outputs\intcpuset-*-20261215-*`, `intsteer.etl` / `.xml`, `intsteer-*-20261215-*` and
`irq-inventory-*-2026-12-15_*`; kernel and symbols in `C:\zsets-lab\re`.

Sources: [Geoff Chappell, ZwSetSystemInformation](https://www.geoffchappell.com/studies/windows/km/ntoskrnl/api/ex/sysinfo/set.htm),
[yardenshafir/InformationClasses](https://github.com/yardenshafir/InformationClasses),
[phnt ntexapi.h](https://github.com/winsiderss/phnt/blob/master/ntexapi.h),
[IRQ_DEVICE_POLICY](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/wdm/ne-wdm-_irq_device_policy),
[Interrupt affinity and priority](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/interrupt-affinity-and-priority).
