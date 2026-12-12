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

## Should zSets change per-device policy?

- **Read:** yes, safely. Registry, PnP properties and performance counters only; a `zsets irq` (or a `zsets diag`
  section) can show the table above.
- **Write:** not as part of automatic apply. The change is machine-wide and persistent, it needs a device restart
  (screen blanks for the GPU, input and network drop for USB and NIC) or a reboot, so it cannot follow the game
  session, and driver updates reset it. Forcing MSI on a controller that cannot handle it can stop the machine from
  booting. A fixed mask (policy 4) would also take the device out of steering. It does not touch the game process, so
  anti-cheat is not the concern; reversibility is. If ever added, it is an opt-in, journaled "persistent tuning"
  action, and only after a benchmark shows it beats `HETEROPOLICY` 4, which already gets the gain per session with no
  restart.

Sources: [Interrupt affinity](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/interrupt-affinity-and-priority),
[IRQ_DEVICE_POLICY](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/wdm/ne-wdm-_irq_device_policy),
[Enabling MSI in the registry](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/enabling-message-signaled-interrupts-in-the-registry),
[Intel: Optimizing software for hybrid architecture](https://cdrdv2-public.intel.com/685869/optimizing%20_software_for_performance_hybrid_architecture.pdf).
