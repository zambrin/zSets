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

## Conclusion

- No user-mode, per-device, session-scoped interrupt steering exists. The levers stay: `HETEROPOLICY` and the
  `SUB_INTSTEER` settings (global, session-scoped, already in profiles) or `Affinity Policy` policy 4 (per device,
  persistent, leaves steering).
- Even if the `CpuSets` encoding were found, `0xAA` would only reach line interrupts (HDMI audio, GPIO, I2C on the lab
  machine), not the devices that matter for games.
- The ETW provider is useful on its own: a live, read-only view of where Windows steers each interrupt, with ISR and
  DPC load. Issue #62 tracks a steering monitor built on it.

Tooling: [`tools/lab/intcpuset-probe.ps1`](../../tools/lab/intcpuset-probe.ps1) (`-Mode Query` read-only, `-Mode Set`
changes routing until reboot or `-Gsiv 0xFFFFFFFF -Mask 0x0`). Raw data on the lab machine:
`C:\zsets-lab\outputs\intcpuset-*-20261215-*`, `C:\zsets-lab\outputs\intsteer.etl` / `.xml`, kernel and symbols in
`C:\zsets-lab\re`.

Sources: [Geoff Chappell, ZwSetSystemInformation](https://www.geoffchappell.com/studies/windows/km/ntoskrnl/api/ex/sysinfo/set.htm),
[yardenshafir/InformationClasses](https://github.com/yardenshafir/InformationClasses),
[phnt ntexapi.h](https://github.com/winsiderss/phnt/blob/master/ntexapi.h),
[IRQ_DEVICE_POLICY](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/wdm/ne-wdm-_irq_device_policy),
[Interrupt affinity and priority](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/interrupt-affinity-and-priority).
