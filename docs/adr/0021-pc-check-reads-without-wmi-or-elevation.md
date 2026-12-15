# 0021. Read the PC check from the registry, SMBIOS and graphics APIs, without WMI or elevation

- **Status:** Accepted
- **Date:** 2026-12-15

## Context

The PC check page (#43, [ui-design.md](../ui-design.md#pc-check)) shows Windows and hardware settings that matter for
games. The design named WMI for two of them (`Win32_DeviceGuard` for memory integrity, `Win32_PhysicalMemory` for
memory speed) and left a service method (`getSystemChecks`) for anything a normal user cannot read. The same checks are
wanted in `zsets.exe` (lab and support), which is published trimmed; `System.Management` is COM-based and not
trim-safe, and the app must stay unprivileged (ADR-0017).

## Decision

Every check reads as a normal user, in-process, through small readers behind interfaces (`ZSets.Core.SystemChecks`,
implemented in `ZSets.Win32`):

- Registry values for Game Mode, background recording, variable refresh rate, memory integrity, Windows version and
  the graphics driver (display adapter class key, filtered to the adapters D3DKMT lists now).
- SMBIOS type 17 from `GetSystemFirmwareTable('RSMB')` for memory speed (the table `Win32_PhysicalMemory` is built
  from), with the pre-3.1.1 MHz field read as transfers when it is half the rated speed.
- D3DKMT (WDDM 2.7 caps) for GPU scheduling, D3D12 `OPTIONS16.GPUUploadHeapSupported` for Resizable BAR,
  `EnumDisplaySettingsW` for refresh rates, the MPO reader of ADR-0018, and the active power plan.

A reader that fails gives Info "Could not read"; nothing elevates. `getSystemChecks` is added only if the lab shows a
check that needs the service.

## Consequences

- The CLI (`zsets check`, `zsets diag`) and the app print the same rows from the same code; tests cover every check
  with fake readers and hand-built SMBIOS tables.
- Two values are hand-laid interop (D3DKMT structures are in the WDK metadata, not CsWin32's), so they must be checked
  on real hardware (`zsets check` on the lab PC).
- Resizable BAR cannot tell "off in the BIOS" from "driver or Windows too old", so it is never "Worth a look".

## Alternatives considered

- **WMI (`System.Management`)**: one query per value, but COM interop that is not trim-safe in the CLI and slow to
  start; the values it returns come from the same registry and SMBIOS sources.
- **Service method for every check**: keeps the app minimal, but adds a protocol method and a round trip for values a
  normal user can read, and the PC check would not work while the service is missing.
