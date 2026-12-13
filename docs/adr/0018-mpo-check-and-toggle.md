# 0018. Check the presentation path with bundled PresentMon and toggle MPO through both registry values

- **Status:** Accepted
- **Date:** 2026-12-12

## Context

Games get the lowest latency when Windows lets them flip straight to the display ("independent flip"), either on the
primary plane or on a multiplane overlay (MPO) plane. When the Desktop Window Manager (DWM) has to compose the frame
instead, latency goes up. Users ask two things that today need Special K, PresentMon and `dxdiag`:

1. Is my game on the right path? Special K and PresentMon report a *present mode* per frame:
   `Hardware: Independent Flip`, `Hardware Composed: Independent Flip` (on an MPO plane), `Hardware: Legacy Flip`
   (old exclusive fullscreen), `Composed: Flip`, `Composed: Copy with GPU GDI`, `Composed: Copy with CPU GDI`.
2. How many MPO planes does my display get, and can I turn MPO off when it misbehaves (flicker, black frames,
   stutter)?

Facts found while researching (details in
[2026-12-12-mpo-and-presentation-path.md](../research/2026-12-12-mpo-and-presentation-path.md)):

- The present mode comes only from ETW (DxgKrnl, DXGI, Win32k and DWM providers) put through PresentMon's state
  machine. Writing that again in C# is a large job that is easy to get wrong.
- PresentMon (Intel) is MIT-licensed, ships as one console executable, and is already the lab's tool of record.
- MPO plane counts come from `D3DKMTGetMultiPlaneOverlayCaps` (gdi32, user mode, no privilege) per display path from
  `QueryDisplayConfig`. `dxdiag /x` writes every MPO field as `Unknown` on the lab machine (build 26300); only
  `dxdiag /t` has the values, so parsing `dxdiag` is not an option.
- The old switch `HKLM\SOFTWARE\Microsoft\Windows\Dwm\OverlayTestMode = 5` (read when DWM starts) is reported to no
  longer work on recent Windows 11 builds. Its replacement is
  `HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\DisableOverlays = 1` (read when the display driver starts).
  Neither value is documented by Microsoft. Special K's launcher (SKIF) sets both and deletes both to undo.
  The user has confirmed from their own use that these two values do turn MPO off.
- `HKLM\SOFTWARE\Microsoft\Windows\Dwm\OverlayMinFPS = 0` is documented by Microsoft: it keeps MPO on but stops DWM
  from moving low frame rate swap chains off overlay planes.

## Decision

- **Display card (read only, the app).** For each active display path the app calls `D3DKMTOpenAdapterFromLuid` and
  `D3DKMTGetMultiPlaneOverlayCaps` and shows MaxPlanes, MaxRGBPlanes, MaxYUVPlanes, the stretch range and the caps
  flags. MPO counts as supported when MaxPlanes is above 1. The card also shows the three registry values and whether
  a restart is still pending.
- **Presentation check (the service).** With the game running, a *Check* button asks the service to run the bundled
  `PresentMon.exe` for 5 seconds on the game's process ID (`--process_id <pid> --timed 5 --terminate_after_timed
  --output_file <tmp.csv> --no_console_stats`), then parse the `PresentMode` column and report the share
  of frames per mode. Green: either independent flip mode. Amber: `Composed: Flip`, with the usual causes listed
  (an overlay such as Discord or the NVIDIA overlay, a window that does not cover the screen, scaling, HDR or
  10-bit SDR). Red: the GDI copy modes. The service runs it because it already holds the rights to start an ETW session;
  the app never needs elevation.
- **Route steps.** Next to the result the app shows four steps in a row, each with a check or a warning and one
  short line: *Game* (flip model or BitBlt), *Window* (exclusive, borderless or windowed, from the game's main window
  against its monitor), *Overlay plane* (planes free on that display, MPO on or off) and *Windows* (steps aside, or
  composes the frame and why). Under them a plain-language result names the PresentMon mode in small print, with
  **Check again** and **Learn more** (opens [presentation-path.md](../presentation-path.md)). The user picked this
  layout over a two-lane variant and a full route map (canvas "zSets presentation path"); the full map of every route,
  inspired by Special K's Sankey diagrams but drawn by us, lives only on the Learn more page.
- **MPO switch (the service, journaled).** Three states:
  - *Default*: neither value set.
  - *Keep overlays at low frame rates*: `OverlayMinFPS = 0`.
  - *MPO off*: `DisableOverlays = 1` and `OverlayTestMode = 5`, so it works on old and new builds.

  Before writing, the service records the previous data (or "absent") of each value in the journal; undo writes it
  back or deletes the value. This is a system setting, not a game-session setting: it stays until the user changes it
  and is not undone when the game exits. The change takes effect after a display driver and DWM restart or a reboot;
  the app offers *Restart graphics now* (screen goes black for a few seconds, Steam, Discord or a running game may
  close) or *At next restart*, then reads the planes again and says whether MPO is really off (MaxPlanes 0 or 1).
  The backup of the values found before zSets' first change lives in `%ProgramData%\zSets\mpo-backup.json`; *undo*
  writes them back. The CLI (`zsets mpo`) only asks for a restart; *Restart graphics now* comes with the app.
- **Pipe protocol.** Three additive methods on the service pipe (ADR-0017 v2): `getDisplays` (planes, caps, registry
  values, restart pending), `checkPresentation {pid}` (present mode shares, window mode, confirmed route) and
  `setMpoMode {mode}` with `mode` one of `default`, `lowFps`, `off`. The UI is in `docs/ui-design.md` (Experimental,
  Display and presentation).
- **Where it lives.** All three sit in the app's Experimental area, marked "may not help". None of this touches a
  game process, so ADR-0005 holds.

## Consequences

- zSets ships a second executable (PresentMon, ~1 MB) with its MIT notice in `THIRD-PARTY-NOTICES.md`, pinned by
  version and SHA-256 in the release workflow.
- PresentMon's column names and mode strings can change between versions; the parser maps known strings and shows
  unknown ones as-is.
- The registry values are undocumented and may change again. The app must verify the result through the plane count
  instead of trusting the write.
- Restarting the display driver needs `SetupDi`/`CM` calls on the display adapter class; restarting DWM needs
  terminating `dwm.exe` (Windows restarts it). Both run in the service only on the user's click.

## Alternatives considered

- **Native ETW present tracking in the service.** No extra binary, but it means porting PresentMon's state machine;
  can replace the bundled tool later without changing the UI.
- **Parse `dxdiag /t`.** Slow (10 to 30 s), localized text, and the XML form has no MPO data.
- **Only `OverlayTestMode`.** Does not work on current builds.
- **Only `DisableOverlays`.** May not cover older builds that read only the DWM value; writing both costs nothing.
