# Interrupt affinity on the lab machine (2026-12-12)

Why `HETEROPOLICY` 4 moves interrupt and DPC work off CPU 0 (H1), where Windows keeps per-device interrupt settings,
and whether zSets should read or change them. Raw data: `C:\zsets-lab\outputs\irq-inventory-pol0-2026-12-12_0655Z`
and `...-pol4-2026-12-12_0655Z` on the lab machine, captured with [`tools/lab/irq-inventory.ps1`](../../tools/lab/irq-inventory.ps1)
(read-only, idle desktop, 10 s per policy).

## Where the settings live

Everything sits under the device's hardware key,
`HKLM\SYSTEM\CurrentControlSet\Enum\<bus>\<device>\<instance>\Device Parameters\Interrupt Management\`:

| Key \ value | Written by | Meaning |
| --- | --- | --- |
| `MessageSignaledInterruptProperties\MSISupported` | Driver INF (admins and tuning tools too) | 1 = use message-signaled interrupts (MSI / MSI-X) instead of a line |
| `MessageSignaledInterruptProperties\MessageNumberLimit` | Driver INF | Most vectors to allocate: MSI 1/2/4/8/16, MSI-X up to 2048 |
| `Affinity Policy\DevicePolicy` | Driver INF or admin | `IRQ_DEVICE_POLICY`: 0 MachineDefault (absent = 0), 1 AllCloseProcessors, 2 OneCloseProcessor, 3 AllProcessorsInMachine, 4 SpecifiedProcessors, 5 SpreadMessagesAcrossAllProcessors, 6 reserved |
| `Affinity Policy\AssignmentSetOverride` | Admin | KAFFINITY mask (REG_BINARY little endian, DWORD or QWORD); used only with policy 4 |
| `Affinity Policy\DevicePriority` | Driver INF or admin | 1 Low, 2 Normal, 3 High |
| `Affinity Policy - Temporal\TargetSet`, `TargetGroup` | Windows | Undocumented. The target set Windows assigned when the device started |
| `Routing Info` | Windows | Undocumented (`Flags`, `StaticVector`) |

Windows reads the policy keys only when the device starts (`IRP_MN_FILTER_RESOURCE_REQUIREMENTS` hands them to the
driver as `u.Interrupt.AffinityPolicy` / `TargetedProcessors`), so a change needs a device restart or a reboot.
Intel's hybrid optimization guide asks drivers to keep `IrqPolicyMachineDefault` so that Windows can steer interrupts
together with core parking.

Community tools: [SheMelody/interrupt-checker](https://github.com/SheMelody/interrupt-checker) only reads
`Affinity Policy - Temporal\TargetSet` (as 32 bits) and prints the cores; its README warns that what Windows reports may
not be the truth. [spddl/GoInterruptPolicy](https://github.com/spddl/GoInterruptPolicy) finds devices with IRQ
resources through SetupAPI and `CM_Get_First_Log_Conf` / `CM_Get_Next_Res_Des(ResType_IRQ)`, reads the PCI interrupt
capabilities (`DEVPKEY_PciDevice_InterruptSupport`, `...InterruptMessageMaximum`), writes the two subkeys above and
restarts the device with `DICS_PROPCHANGE`.

## What the lab machine has

- No device has an `AssignmentSetOverride`; every device is MachineDefault except the NVMe controller (policy 5,
  priority High, from its INF). Nothing to undo from earlier tuning.
- `Affinity Policy - Temporal\TargetSet` splits the machine into two interleaved halves, `0x9999999` (LP 0,3,4,7,8,...)
  and `0x6666666` (LP 1,2,5,6,9,...), each with 8 P and 6 E logical processors. The RTX 5070 Ti (1 MSI vector), the
  Intel xHCI and HD Audio sit in the half that contains LP 0.
- The temporal target sets are **identical** under policy 0 and policy 4. They are not where the policy acts.

## What `HETEROPOLICY` changes

Interrupts per second and DPCs queued per second, idle desktop, sums per class:

| | P interrupts/s | E interrupts/s | LP 0 interrupts/s | LP 0 % interrupt + % DPC |
| --- | --- | --- | --- | --- |
| Policy 0 | 22 735 | 4 103 | 5 098 | 13.5 + 2.2 |
| Policy 4 | 11 338 | 10 706 | 1 033 | 0 + 0 |

The allowed target sets did not change, yet half of the interrupt load moved from P to E (LP 16 and LP 24 take most of
it). So the processor that services an interrupt is picked dynamically inside the static target set (interrupt
steering), and `HETEROPOLICY` changes which class that choice prefers. Together with the parking-class test (DPCs on
CPU 0 under policy 0 even with every processor unparked) this is consistent with H1 and with the user's reading that
policy 4 inverts the default preference. Microsoft documents none of this; it is an inference from measurements.

## Interrupt steering in the power plan

The temporal target set is state that Windows writes when the device starts, not a setting: a value written there is
replaced at the next device start, and nothing documents it. What decides the processor *inside* that set is the hidden
power subgroup `SUB_INTSTEER` (`48672f38-7a9a-4bb2-8bf8-3d85be19de4e`, "Interrupt Steering Settings"), read on the lab
machine with `powercfg /qh SCHEME_CURRENT 48672f38-7a9a-4bb2-8bf8-3d85be19de4e` (Balanced, values are AC = DC):

| Setting | Alias | GUID | Lab value | Range |
| --- | --- | --- | --- | --- |
| Interrupt Steering Mode | `MODE` | `2bfc24f9-5ea2-4801-8213-3dbae01aa39d` | 0 Default | 0 Default, 1 Any processor, 2 Any unparked processor with time delay, 3 Any unparked processor, 4 Lock Interrupt Routing, 5 Processor 0, 6 Processor 1 |
| Target Load | `PERPROCLOAD` | `73cde64d-d720-4bb2-a860-c755afe77ef2` | 50 (5.0 %) | 0-10000, tenths of a percent |
| Unparked time trigger | `UNPARKTIME` | `d6ba4903-386f-4c2c-8adb-5c21b3328d25` | 100 ms | 0-100000 ms |

The settings are `ATTRIB_HIDE` and Microsoft does not document what each mode does; the names are all there is.
Because they are power settings, a zSets profile can already set them per session, with no restart and the same undo
journal as `HETEROPOLICY`, by naming them as GUID pairs, for example
`"48672f38-7a9a-4bb2-8bf8-3d85be19de4e/2bfc24f9-5ea2-4801-8213-3dbae01aa39d": 3`. ### Idle sweep (2026-12-12 07:01Z)

[`tools/lab/intsteer-sweep.ps1`](../../tools/lab/intsteer-sweep.ps1) set `HETEROPOLICY` 0/4 and `MODE` 0/1/3/4 on the
active plan, ran `irq-inventory.ps1` for 10 s each on an idle desktop and restored both to 0 (checked with
`powercfg /qh`). Raw data: `C:\zsets-lab\outputs\intsteer-sweep-2026-12-12_0701Z`. A Remote Control session was running,
so absolute rates are higher than in the first capture; compare rows, not captures.

| Policy | Mode | P int/s | E int/s | P DPC/s | E DPC/s | LP 0 int/s | Busiest LPs |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 0 | 0 Default | 39 659 | 4 237 | 7 196 | 294 | 11 174 | 0P 8P 10P 2P |
| 0 | 1 Any processor | 42 598 | 5 195 | 7 697 | 381 | 11 796 | 0P 9P 10P 2P |
| 0 | 3 Any unparked | 32 514 | 4 949 | 6 123 | 369 | 8 251 | 0P 8P 10P 2P |
| 0 | 4 Lock routing | 27 237 | 4 013 | 4 288 | 304 | 6 967 | 0P 8P 11P 2P |
| 4 | 0 Default | 15 414 | 12 861 | 1 828 | 2 555 | 3 425 | 16E 8P 20E 0P |
| 4 | 1 Any processor | 18 800 | 12 548 | 2 553 | 2 518 | 761 | 9P 16E 10P 20E |
| 4 | 3 Any unparked | 21 111 | 13 149 | 3 208 | 2 525 | 2 088 | 8P 16E 24E 10P |
| 4 | 4 Lock routing | 14 797 | 12 929 | 1 747 | 2 510 | 850 | 16E 8P 24E 20E |

`HETEROPOLICY` matters far more than the steering mode: under policy 0 every mode keeps the load on the P-cores and on
LP 0; under policy 4 about half the interrupts and most DPCs go to the E-cores whatever the mode. Within policy 4, modes
1 and 4 leave LP 0 almost idle, and mode 4 has the lowest P-core load. Ten-second idle samples are noisy, so this only
picks candidates: the experiment profiles `cs2-game-power-steer1` and `cs2-game-power-steer4` (`cs2-game-power` plus
mode 1 or 4) go to the CS2 benchmark against `cs2-game-power`.

### CS2 benchmark (2026-12-12 07:10-07:34Z)

Benchmark map, same settings as the power experiments, `bench-cs2.ps1`, 3 runs x 60 s per config, one round
(A, B, C; the planned second round was skipped, so confidence is lower than for earlier rounds). Each run's
`conditions.txt` shows the zSets session plan of the right profile. Raw data: `C:\zsets-lab\bench\2026-12-12_07*Z_cs2_steer*`.

| Config | Profile | Avg FPS (runs) | Mean | 1% low mean | p99 ms |
| --- | --- | --- | --- | --- | --- |
| A | `cs2-game-power` (steering default) | 754.6 / 746.0 / 745.6 | 748.7 | 249.0 | 3.84 |
| B | `cs2-game-power-steer1` (Any processor) | 739.0 / 744.1 / 738.4 | 740.5 (-1.1 %) | 241.6 (-3.0 %) | 3.91 |
| C | `cs2-game-power-steer4` (Lock Interrupt Routing) | 669.3 / 665.4 / 722.7 | 685.8 (-8.4 %) | 231.7 (-6.9 %) | 4.11 |

Mode 4 clearly hurts: locking interrupt routing keeps interrupts where they were first placed, so they can no longer
follow the policy-4 preference while the game loads the P-cores. Mode 1 is within run-to-run noise or slightly worse.
Freeing LP 0 on an idle desktop did not translate into frames, as with `skipFirstCore` (H11). **Decision: keep the
default steering mode; `HETEROPOLICY` 4 alone stays in `cs2-game-power`.** The two profiles stay as documented
experiments.

## Should zSets change per-device policy?

- **Read:** yes, safely. Registry, PnP properties and performance counters only; a `zsets irq` (or a `zsets diag`
  section) can show the table above.
- **Write:** not as part of automatic apply. The change is machine-wide and persistent, it needs a device restart
  (screen blanks for the GPU, input and network drop for USB and NIC) or a reboot, so it cannot follow the game
  session, and driver updates reset it. Forcing MSI on a controller that cannot handle it can stop the machine from
  booting. A fixed mask (policy 4) would also take the device out of steering. It does not touch the game process, so
  anti-cheat is not the concern; reversibility is. If ever added, it is an opt-in, journaled "persistent tuning"
  action, and only after a benchmark shows it beats `HETEROPOLICY` 4, which already gets the gain per session with no
  restart. The steering power settings above are the session-scoped way to influence placement; in CS2 none beat the default.

Sources: [Interrupt affinity](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/interrupt-affinity-and-priority),
[IRQ_DEVICE_POLICY](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/wdm/ne-wdm-_irq_device_policy),
[Enabling MSI in the registry](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/enabling-message-signaled-interrupts-in-the-registry),
[Intel: Optimizing software for hybrid architecture](https://cdrdv2-public.intel.com/685869/optimizing%20_software_for_performance_hybrid_architecture.pdf).
