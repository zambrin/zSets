# MPO and the presentation path (2026-12-12)

Desk research plus a read-only inventory of the lab machine, for the MPO check and switch in
[ADR-0018](../adr/0018-mpo-check-and-toggle.md). Raw files: `C:\zsets-lab\mpo\2026-12-12_inventory\` on the lab
machine (`dxdiag.xml`, `dxdiag.txt`, `summary.txt`).

## Present modes

How a frame reaches the display, as PresentMon's `PresentMode` column and Special K's widget name it:

| Mode | Meaning | zSets verdict |
| --- | --- | --- |
| Hardware: Independent Flip | Flip model, DWM stepped aside, the game's buffer is scanned out directly | Good |
| Hardware Composed: Independent Flip | Same, on a dedicated MPO plane | Good |
| Hardware: Legacy Flip | Classic exclusive fullscreen (the game owns the display) | Good, old path |
| Composed: Flip | Flip model, but DWM composes the frame | Check causes |
| Composed: Copy with GPU GDI / CPU GDI | Legacy blt model, DWM copies and composes | Poor |

Special K's wiki ("SwapChain Science" and "Presentation Model" pages) explains, with two Sankey diagrams, how the
swap effect, the display mode, the Fullscreen Optimizations toggle, Windows 11's windowed optimizations and MPO
availability lead to each mode. MPO also lets DirectFlip work when the buffer is scaled (panel fitter) or covers only
part of the screen. Known blockers seen in forums: overlays that stay hooked even when hidden (Discord), custom GPU
scaling, 10-bit SDR. Overlays on screen should not be trusted to read the mode; read it from PresentMon's CSV.

## Counting MPO planes

`D3DKMTGetMultiPlaneOverlayCaps` (gdi32, Windows 10+) takes an adapter handle from `D3DKMTOpenAdapterFromLuid` and a
VidPN source ID from `QueryDisplayConfig`. It returns MaxPlanes, MaxRGBPlanes, MaxYUVPlanes, the stretch and shrink
factors and the caps flags (`D3DKMT_MULTIPLANE_OVERLAY_CAPS`: Rotation, VerticalFlip, HorizontalFlip, DeinterlaceDXVA,
StretchRGB, StretchYUV, BilinearFilter, HighFilter, Shared, Immediate, Plane0ForVirtualModeOnly, Version3DDISupport).
SKIF (Special K's launcher) shows this in its Settings tab and treats MaxPlanes > 1 as "MPO supported". NVIDIA
usually assigns all its planes to one display and none to the others.

`dxdiag /x` on the lab machine writes every MPO field as `Unknown`; only `dxdiag /t` has the values.

## Turning MPO off

| Value | Where | Read when | Notes |
| --- | --- | --- | --- |
| `OverlayTestMode` = 5 | `HKLM\SOFTWARE\Microsoft\Windows\Dwm` | DWM starts | Classic switch (NVIDIA's support article ships it as a .reg file). Reported to stop working on recent Windows 11 builds. Undocumented. |
| `DisableOverlays` = 1 | `HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers` | Display driver starts | The replacement on current builds (forum and tool reports, e.g. Winhance uses it for 25H2+). Undocumented. |
| `OverlayMinFPS` = 0 | `HKLM\SOFTWARE\Microsoft\Windows\Dwm` | DWM | Documented by Microsoft (DWM registry values). Keeps MPO, stops DWM dropping low frame rate swap chains from overlay planes; fixed composed/independent flip flapping for some 24H2 users. |

SKIF writes both disable values and deletes both to undo, then offers to restart the display driver and DWM (warning
that Steam, Discord or games may close). The result must be checked with the plane count or PresentMon:
with MPO off a fullscreen game should show `Hardware: Independent Flip` instead of `Hardware Composed: Independent Flip`;
a windowed one falls back to `Composed: Flip`.

## Lab machine (read only, 2026-12-12)

- Windows 11 build 26300.10251 (26H2), one GPU: RTX 5070 Ti, driver 32.0.16.2147, WDDM 3.2, hardware scheduling on.
- 2560x1440 at 480 Hz, SDR (HDR capable, off).
- MPO: MaxPlanes 3; caps RGB, YUV, BILINEAR, HIGH_FILTER, STRETCH_YUV, STRETCH_RGB, SHARED, IMMEDIATE, HDR (MPO3);
  stretch 10x to 0.5x; media hints resizing and colorspace conversion; formats NV12. Panel fitter caps match.
- No MPO value set: `OverlayTestMode`, `OverlayMinFPS`, `EnableOverlay`, `DisableOverlays` all absent.
- `DirectXUserGlobalSettings` = `VRROptimizeEnable=1;` (no per-game entry for cs2.exe).
- PresentMon 2.6.1 in `C:\zsets-lab\tools`.

## Lab result: `zsets mpo` on build 26300 (2026-12-13)

Build 67f1c03, `mpo-checks.ps1` (outputs in `C:\zsets-lab\builds\2026-12-12_2328Z_67f1c03\outputs`):

| Step | Registry | `zsets display` |
| --- | --- | --- |
| Before | all three absent | 3 planes (2 RGB, 2 YUV), stretch 10x to 0.5x, caps StretchRgb, StretchYuv, BilinearFilter, HighFilter, Shared, Immediate, Version3DdiSupport |
| `mpo off`, reboot | `DisableOverlays` 1, `OverlayTestMode` 5 | 1 plane, stretch 1x, caps none: MPO off |
| `mpo undo`, reboot | all three absent again, backup deleted | 3 planes, same caps as before |

The two values together turn MPO off on 26300 and undo brings it back. Which of the two does it alone was not
isolated; zSets writes both, so it does not need to know. A CS2 bench capture from 2026-12-12 shows CS2 at 100%
`Hardware Composed: Independent Flip` with MPO on.

## Lab result: `zsets present` on CS2 with MPO on and off (2026-12-13)

Build ddb06a5, `present-checks.ps1` (outputs in `C:\zsets-lab\builds\2026-12-13_0616Z_ddb06a5\outputs`), CS2 at
1280 x 960 stretched on a 2560 x 1440 480 Hz display, 10 s per capture with PresentMon 2.6.1, game in front. Scenes
were not the same in each run, so frame rates are not comparable; the present mode is the result.

| Step | `zsets display` | Present mode | Median MsUntilDisplayed |
| --- | --- | --- | --- |
| MPO on (default) | 3 planes | 100% Hardware Composed: Independent Flip | 0.8 ms |
| `mpo off`, reboot | 1 plane, caps none | 99.9% Composed: Flip, 0.1% Hardware: Legacy Copy to front buffer | 94 ms (p99 ~1 s) |
| `mpo undo`, reboot | 3 planes | 100% Hardware Composed: Independent Flip | 1.5 ms |

With a stretched resolution the scaling is done by an overlay plane. With MPO off there is no plane to scale on, so
DWM composes every frame: the game falls off the direct path. MPO off is therefore harmful for players who use a
stretched or non-native resolution. The large MsUntilDisplayed with MPO off is PresentMon's figure for composed
frames and is taken as a sign, not a precise latency.

The first live run found a bug: `zsets present cs2.exe` did not match the process, because snapshot names carry no
`.exe` (fixed in the same change as this table).

## Open

- Does CS2 at native resolution stay on `Hardware: Independent Flip` with MPO off (not tested: lab plays stretched)?

## Sources

- Special K wiki: [SwapChain Science](https://wiki.special-k.info/en/SwapChain),
  [Presentation Model](https://wiki.special-k.info/presentation-model)
- SKIF source: `src/tabs/hardware.cpp`, `src/SKIF.cpp`, `src/utility/utility.cpp` in
  [SpecialKO/SKIF](https://github.com/SpecialKO/SKIF)
- [PresentMon console README](https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md)
- [DWM registry values (Microsoft)](https://learn.microsoft.com/en-us/windows/win32/dwm/registry-values)
- [D3DKMT_GET_MULTIPLANE_OVERLAY_CAPS (Microsoft)](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/d3dkmthk/ns-d3dkmthk-_d3dkmt_get_multiplane_overlay_caps)
- [NVIDIA support: Multi-Plane Overlay](https://nvidia.custhelp.com/app/answers/detail/a_id/5157)
- [Winhance issue #494](https://github.com/memstechtips/Winhance/issues/494)
