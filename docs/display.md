# Display and presentation: `zsets display`, `zsets present`, `zsets mpo`

The command-line side of ADR-0018. The app's Experimental area (Display and presentation) will call the same code
through the service. Background: [presentation-path.md](presentation-path.md).

## `zsets display` (read only)

Lists every active display with its multiplane overlay (MPO) planes, read from the driver with
`D3DKMTGetMultiPlaneOverlayCaps`, and the three MPO registry values.

```text
\\.\DISPLAY1 · LG ULTRAGEAR+ · 2560 x 1440 @ 480 Hz
  MPO          supported
  Planes       3 (of which up to 2 take RGB and up to 2 take YUV)
  Stretch      10x to 0.5x
  Caps         StretchRgb, StretchYuv, BilinearFilter, HighFilter, Shared, Immediate, Version3DdiSupport

MPO setting   Windows default
  DisableOverlays  absent  SYSTEM\CurrentControlSet\Control\GraphicsDrivers
  OverlayTestMode  absent  SOFTWARE\Microsoft\Windows\Dwm
  OverlayMinFPS    absent  SOFTWARE\Microsoft\Windows\Dwm
```

MPO counts as supported with more than one plane. When the registry asks MPO off but a display still reports planes,
it says a restart is pending.

## `zsets present <game>` (read only)

Records a few seconds of the running game with PresentMon and shows the share of frames per present mode, a plain
verdict and, when the game is composed, the likely causes.

```powershell
zsets present cs2.exe                 # 5 seconds, PresentMon.exe next to zsets.exe or on PATH
zsets present cs2.exe --seconds 10 --presentmon C:\zsets-lab\tools\PresentMon.exe --keep C:\zsets-lab\mpo\cs2.csv
zsets present --from C:\zsets-lab\mpo\cs2.csv   # summarize a saved capture
```

PresentMon starts an ETW session, so run it from an elevated terminal (or as a member of Performance Log Users). Keep
the game in front while it records.

## `zsets mpo default|lowfps|off|undo` (elevated)

| Mode | Writes | Effect |
| --- | --- | --- |
| `default` | deletes all three values | Windows decides |
| `lowfps` | `OverlayMinFPS = 0` | MPO stays on; low frame rate games keep their overlay plane |
| `off` | `DisableOverlays = 1`, `OverlayTestMode = 5` | MPO off on current and older Windows builds |
| `undo` | the values from before zSets' first change | back to how it was |

Before its first change zsets saves the values it found in `%ProgramData%\zSets\mpo-backup.json` (or `ZSETS_HOME`);
`undo` puts them back and deletes the file. Only values that differ are written. This is a system setting: it stays
until changed, and game sessions do not undo it.

Nothing changes until the display driver and DWM restart: restart Windows, then check with `zsets display` (MaxPlanes
1 or less means MPO is off).
