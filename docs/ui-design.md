# The zSets app (design)

**Status:** design accepted 2026-12-13 (v2, simplified), milestone 7 ([#17](https://github.com/zambrin/zSets/issues/17)). No app code exists yet; implementation follows in #17.
Screens: [design canvas](https://claude.ai/artifact/TVRHJTXRAJTRkGVWZCDEiC). Decision record:
[ADR-0017](adr/0017-app-talks-to-the-service-through-pipe-protocol-v2.md).

The app is for people who play games on a hybrid CPU and want them to run better without learning how Windows
schedules threads. It shows what zSets is doing, lets the user choose which games it looks after and how, and proves
that everything is undone. It speaks plain language; the measurements and research that chose the defaults stay in
`docs/research`, not in the app.

## Principles

| Principle | What it means for the app |
| --- | --- |
| Simple first | Three choices per game at most on the first screen. Words a gamer knows: performance cores, efficiency cores, launcher, background apps. No lab numbers, no benchmark tooling, no registry or power GUIDs |
| Technical enough | The user can see which cores the game has, how busy each core is, and every change zSets made with its undo. Details sit one click away (expanders, the profile file) |
| Unprivileged | The app runs as the signed-in user (`asInvoker`). Only the service has administrator rights; installing it is the one UAC prompt |
| The service decides | The app never applies CPU Sets or power settings itself. It asks the service through the pipe |
| Native Windows 11 | Built from the controls in the WinUI Gallery, with the system theme, accent and Mica. It should look like a Windows settings page, not a gaming overlay |
| Quiet while playing | No overlay, no focus stealing, no work in the game process. The window can stay closed for weeks |

## Screens

| Screen | Purpose | WinUI controls |
| --- | --- | --- |
| **Home** | What zSets is doing now | `InfoBar` (optimized / paused / problem), "Now playing" card with a `ToggleSplitButton` (Optimizing ▾ Pause, Restore now, switch profile), core map, CPU usage `Chart` with a `SelectorBar` (1 min, 10 min, session) |
| **Games** | Which games it looks after | `CommandBar` (Add game, Scan libraries, Order), featured game banner (hero art + logo), `InfoBar` for new games found, `GridView` of cover cards with an Auto `ToggleSwitch`, `InfoBadge` on the nav item for games not set up |
| **Game settings** | How zSets helps one game | `BreadcrumbBar`, `SettingsCard` and `SettingsExpander` (Community Toolkit): Optimize automatically, optimization mode (`RadioButtons`), cores for the game (Hyper-Threading switch, efficiency core groups `NumberBox`, launcher and helpers switch), Boost while playing, apps to leave alone, Advanced (view file, reset) |
| **Apps** (Process Sets) | Keep any app and its children on chosen cores, always, no profile | `CommandBar` (Add app), `ListView` of rules (app icon, name, cores tag, processes now, `ToggleSwitch`), Add app `ContentDialog` (running apps list with icons and search, Browse for an exe, cores `RadioButtons`: Efficiency cores / Performance cores / Custom, "Include apps it starts" switch), `InfoBar` for rules that share cores with the game |
| **PC check** | Windows and hardware settings that matter for games | `InfoBar` summary, grouped rows (Graphics, Display, Windows, Memory and power) with a status tag and a link to the Windows page; "Your PC" pill strip on Home |
| **Experimental** (hub) | Opt-in tools for people who like to tinker | Warning `InfoBar` ("May not help"), three cards with a status tag and how long a change lasts |
| **Experimental › Display and presentation** | MPO and how frames reach the screen | Warning `InfoBar`, display cards, presentation check as four route steps and a result box with Learn more, MPO `RadioButtons` with restart choice |
| **Experimental › Interrupts** | Which cores handle each device, and optional pinning | Warning `InfoBar`, device list (`ListView` with columns), detail pane with a core picker (`ToggleButton` grid), priority `ComboBox`, MSI info, Apply and restart device, Undo |
| **Power plans** | zSets power plans, attached to games and apps or installed in Windows | `CommandBar` (New plan, Import .pow), plan list (`ListView`: name, "Used by" chips, Installed tag), plan editor (`SettingsCard` per known setting, Experimental `SettingsExpander` with Disable idle and warnings), Install in Windows / Remove from Windows, import result `ContentDialog` |
| **Experimental › Power extras** | Points to experimental settings of power plans | Warning `InfoBar`, list of plans with experimental settings on, link to the Power plans page |
| **Activity** | Trust and support | Sessions list (`ItemsView`), changes table (`TableView`), "Safe by design" card, Export diagnostics |
| **Settings** | The app and the service | `SettingsCard`s: service state and repair (shield buttons), start with Windows, notifications, taskbar badge, theme, processor details, about |
| **Taskbar and tray** | Control without the window | First-run `ContentDialog`, app notification, `JumpList` (recent games, Pause optimization, Open activity), badge notification while a game is optimized, tray flyout (H.NotifyIcon) with status, mini core map, profile picker, Pause, "Apps on efficiency cores" list with a switch per rule |

Window chrome: the `TitleBar` control with a search box (games and settings), back button, Mica backdrop and a
`NavigationView` (Home, Games, Apps, Power plans, Activity; Settings in the footer).

zSets has two modes ([ADR-0019](adr/0019-process-sets-mode.md)): **Game Sessions** (Games page: a profile per game,
while it runs) and **Process Sets** (Apps page: a rule per app, always). The app never says "Game Mode" for its own
features; that name is the Windows setting on the PC check page.

### Plain words

| In the engine and docs | In the app |
| --- | --- |
| Game policy | Game on performance cores (recommended) |
| Inverse policy | Quiet background apps |
| Inverse + Game | Both |
| `smt: AllThreads` / `OnePerCore` | Use both threads of each performance core (Hyper-Threading) |
| `efficiencyClusters` | Add efficiency core groups (4 cores each) |
| Game chain | Include the launcher and helpers |
| zSets power plan `boost` (`HETEROPOLICY` 4, ADR-0020) | Boost while playing (games, a switch; Advanced picks another plan), Power while it runs: Boost (apps) |
| Power plan installed in Windows | Installed in Windows (shows in Control Panel) |
| Never-touch list | Apps to leave alone (Steam, audio and Windows processes always protected) |
| Journal entry restored | Undone |
| Game Sessions | Games (the page) and "Optimizing <game>" (the status) |
| Process Sets rule, `cores: efficiency` | Run <app> on efficiency cores |
| `children: true` | Include apps it starts |

The game settings screen maps one to one to the profile format, so the app needs no schema change: the core choice is
"all performance cores, Hyper-Threading on or off, plus 0 to 3 efficiency core groups".

### Game art

Game cards are vertical covers and Home shows the running game's art behind the "Now playing" card, like a modern
launcher. The art is read from what the store already keeps on the PC, so it works offline:

| Source | Where | Files used |
| --- | --- | --- |
| Steam (checked on the lab PC) | `<Steam>\appcache\librarycache\<appid>\` (Steam path from `HKCU\Software\Valve\Steam\SteamPath`; app ids from `steamapps\appmanifest_<appid>.acf` in each library of `libraryfolders.vdf`) | `library_600x900.jpg` (cover), `library_hero.jpg` and `library_hero_blur.jpg` (background), `logo.png`, `header.jpg`. Newer Steam builds put some files in a hash-named subfolder, so the app searches one level down and `assetcache.vdf` lists them |
| Steam CDN (opt-in) | The store's public image URLs by app id, only when the local file is missing | Same names. Off by default, because the app otherwise sends nothing over the network |
| Other stores or a plain exe | The exe | Its icon on a tile tinted from the icon's main colour |
| The user | Pick an image | Stored next to the user's settings |

The app only reads these files and copies nothing into the repo or the profile. Missing art never blocks anything.

### Apps (Process Sets)

The lighter mode: no profile, no power plan, no game needed. The page is a list of rules; each row shows the app's icon
and name, a cores tag (Efficiency cores, Performance cores, Custom), how many of its processes are covered now, and a
switch. **Add app** opens a dialog with the apps running in the user's session (icon, name, path, search box) and a
Browse button for an exe that is not running. The user picks the app and one of three core choices; "Include apps it
starts" is on by default, and "Power while it runs" is None. Custom opens the same core picker as Game settings (Hyper-Threading, efficiency core groups).

What the page explains in plain words:

- Apps on the never-touch list (audio, Windows) and games already in Games are greyed out in the dialog, with the
  reason.
- A rule always wins over a game session (ADR-0019): OBS on performance cores stays there even while the game's
  profile sends the background to the efficiency cores. A rule that puts an app on cores the game also uses shows a
  warning tag: "Shares cores with your game".
- Each rule has "Power while it runs" (`ComboBox`: None, Boost), the same zSets power plans as games
  ([ADR-0020](adr/0020-zsets-power-plans-for-games-and-apps.md)): None, Boost or any plan from the Power plans page. None is the default.
- Removing a rule or turning its switch off undoes it at once. Activity lists Process Sets changes next to game
  sessions, so nothing looks like it happens by itself.

The tray flyout lists the rules with a switch each, so "OBS on efficiency cores" can be turned off without opening the
window.

### PC check

A read-only list of the Windows and hardware settings that matter for games, with a "Your PC" strip of the main ones
at the bottom of Home. zSets never changes these (MPO is the one exception, in Experimental, see
[ADR-0018](adr/0018-mpo-check-and-toggle.md)); each row opens the right Windows settings page. Status is one of
*Good*, *Worth a look* or *Info*; only clear, common mistakes are *Worth a look*.

| Check | How the app reads it (no elevation) | Worth a look when |
| --- | --- | --- |
| Windows Game Mode | `HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled` (missing = on) | Off |
| Hardware-accelerated GPU scheduling | `D3DKMTEnumAdapters2` + `D3DKMTQueryAdapterInfo` `KMTQAITYPE_WDDM_2_7_CAPS` (supported / enabled bits) | Supported but off |
| Resizable BAR | D3D12 `OPTIONS16.GPUUploadHeapSupported` of the default adapter, which needs ReBAR | Never: "Off or not supported" is Info, because an older driver or Windows also says no |
| Multiplane overlays | `D3DKMTGetMultiPlaneOverlayCaps` per display (ADR-0018) | Never: information only |
| Refresh rate | `EnumDisplaySettingsW` current mode vs the highest mode at the current resolution (1 Hz tolerance: 59 vs 60) | Below the maximum |
| Variable refresh rate | `HKCU\Software\Microsoft\DirectX\UserGpuPreferences\DirectXUserGlobalSettings` `VRROptimizeEnable` | Never: Windows shows the switch only for VRR displays, so Off is Info |
| Graphics driver | `DriverDesc`, `DriverVersion`, `DriverDate` of the display class key `{4d36e968-...}\000N` | Information only |
| Background recording | `HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR` `AppCaptureEnabled` and `HistoricalCaptureEnabled` | "Record what happened" on |
| Memory integrity | `HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity\Enabled` | Information only, never a recommendation to turn security off |
| Windows version | `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion` `CurrentBuildNumber`, `UBR`, `DisplayVersion` | Information only |
| Memory speed | SMBIOS type 17 from `GetSystemFirmwareTable('RSMB')` (the source of `Win32_PhysicalMemory`): speed vs configured speed | Configured speed below the module's rating (XMP or EXPO off) |
| Power plan | `PowerGetActiveScheme` and its name | Information only |

As built (part 4 of #17, [ADR-0021](adr/0021-pc-check-reads-without-wmi-or-elevation.md)): every check is a class in `ZSets.Core.SystemChecks` behind `ISystemCheck`, with the readers
(`IRegistryReader`, `IGraphicsReader`, `IFirmwareReader`, `IPowerReader`) in `ZSets.Win32`; a check whose reader fails
shows Info "Could not read". WMI is not used: SMBIOS and the registry give the same values without a COM dependency in
the trimmed CLI. `zsets check` prints the same rows, so the sources can be checked on a PC without the app.

Each source is to be confirmed on the lab PC in the first spike; a check whose source a normal user cannot read moves
to the service (`getSystemChecks` in protocol v2) rather than elevating the app. Values refresh when the page opens and
after *Check again*, not in a loop.

### Experimental hub

**Experimental** in the navigation footer opens a hub, not a single page. It starts with a warning `InfoBar`
("May not help: tools for people who like to tinker. Each one shows what it changes and how long the change lasts,
and each can be undone from here or from Activity") and three cards:

| Card | Status tag | How long a change lasts |
| --- | --- | --- |
| Display and presentation | last presentation check | Windows setting, until changed back |
| Interrupts | number of devices, "Windows defaults" or "N pinned by you" | Device setting, survives restarts until undone |
| Power extras | "N plans with experimental settings" | While a game or app with that plan runs |

Under the bar, a **"Recommended: create a restore point first"** card with a *Create restore point* button and the
date of the newest restore point. zSets undoes its own changes, but a Windows restore point also brings back drivers
and system settings if a device or the display does not come back. The same button sits next to *Apply and restart
device* (Interrupts) and *Restart graphics now* (MPO mode). How it works:

- The app asks the service (`createRestorePoint`); the service calls `SRSetRestorePointW` with the description
  "zSets: before Experimental change", so the app stays unprivileged.
- When System Protection is off for the system drive, the card says so and opens *System Protection*
  (`SystemPropertiesProtection.exe`) instead; zSets does not turn it on by itself.
- Windows may skip a new point when one was made recently (by default once per 24 hours); the card then shows the
  existing one and says it will be used.
- `getRestorePoints` (newest date and description) feeds the card; nothing else of System Restore is in the app.

Every Experimental page repeats the "May not help" bar with its own scope, uses a `BreadcrumbBar`
(Experimental › page), and journals every change so Activity can show and undo it. Nothing here is applied by default
or by a shipped profile.

### Experimental: display and presentation

A page under **Experimental**, designed with the MPO work
([ADR-0018](adr/0018-mpo-check-and-toggle.md), issue #35). It is the only place the app offers to change a Windows
setting that outlives a game, and it says so at the top (`InfoBar`, warning).

1. **Your displays.** One card per active display: resolution, refresh rate, overlay planes (MaxPlanes, RGB, YUV),
   scaling range and caps from `D3DKMTGetMultiPlaneOverlayCaps`; "MPO supported" when MaxPlanes is above 1. The card
   also shows the MPO registry values and "restart pending" when they differ from what the driver reports.
2. **How your game reaches the screen.** While the game runs, *Check now* asks the service to run the bundled
   PresentMon for 5 seconds on the game's process. The result shows:
   - **Route steps**: four tiles in a row, *Game* (swap chain), *Window* (window mode), *Overlay plane* (MPO) and
     *Windows* (steps aside or composes), each with a ✓, ! or – dot, the answer and one short line;
   - a result box in plain words ("Straight to the screen, on its own plane", "Windows redraws each frame before it
     shows"), green or amber, with the PresentMon mode and its share of frames in small print, the most likely cause
     when composed, *Check again* and a **Learn more** button that opens `docs/presentation-path.md` on GitHub.

   The full route map with every path stays on `docs/presentation-path.md`; the app shows only the four steps (the
   user found the six-column map confusing, ADR-0018 "Route steps").
3. **MPO mode.** `RadioButtons` with three states: *Default*, *Keep overlays at low frame rates*
   (`OverlayMinFPS = 0`), *MPO off* (`DisableOverlays = 1` and `OverlayTestMode = 5`). The service writes them through
   the journal. A change shows *Restart graphics now* (screen black for a few seconds, Steam, Discord or a game may
   close) or *At next restart*, then the display cards read the planes again.

Pipe protocol v2 gains, for this page only: `getDisplays`, `checkPresentation {pid}` (progress events, then the share
per mode) and `setMpoMode {mode}`.

### Experimental: interrupts

Built on the interrupt study ([research note](research/2026-12-12-interrupt-affinity.md)). The page is read-only
until the user pins a device; it is the in-app version of interrupt-checker, with GoInterruptPolicy-style editing on
top.

1. **Device list.** Devices that own interrupts (found the way GoInterruptPolicy does: `SetupDiGetClassDevs`, then
   `CM_Get_First_Log_Conf` / `CM_Get_Next_Res_Des` with `ResType_IRQ`), graphics, USB, audio, storage and network
   first. Columns:
   - **Signals**: line-based, MSI or MSI-X and the message count (`DEVPKEY_PciDevice_InterruptSupport`,
     `...InterruptMessageMaximum`, and `MessageSignaledInterruptProperties\MessageNumberLimit` when set);
   - **Cores it uses**: the explicit `Affinity Policy` (`DevicePolicy`, `AssignmentSetOverride`) when present,
     otherwise Windows' own `Affinity Policy - Temporal` `TargetSet`, shown as "Windows default";
   - **Interrupts/s**: per-CPU interrupt and DPC rates from PDH (`Processor Information`), tied to the device only
     where the service can tell (ETW ISR/DPC sampling in a later step; until then the column shows the CPU totals for
     the cores in the mask);
   - **Setting**: "Windows default" or "Pinned by you".
2. **Detail pane.** The selected device's mask as a core picker (P-cores, then E-cores, same layout as the core map),
   `DevicePriority` (Windows default, Low, Normal, High) and the MSI state. Pinning writes `DevicePolicy = 4`
   (specified processors) and `AssignmentSetOverride`; *Undo* deletes the values zSets wrote and puts back any value
   that was there before.
3. **Apply.** The service journals the old values, writes the new ones, then restarts the device
   (`DICS_PROPCHANGE`). Before applying it says when the device cannot restart cleanly (the graphics card, the boot
   disk, a device in use) and offers *At next restart* instead. A pinned device keeps its setting after reboots, so
   Home and the Experimental hub show "1 device pinned by you" until it is undone.

What the page does not do: suggest masks, pin anything for a profile, or change MSI mode by default (switching a
device to line-based or to MSI can stop it from starting). The lab found Windows' default steering hard to beat: the
interrupt-steering modes tried were no better or worse (mode 4 −8% in CS2), so the page says "Windows already spreads
device interrupts well on most PCs".

Protocol: `getInterruptDevices` (list with masks, MSI and policy), `setInterruptPolicy {instanceId, mask, priority}`
(journaled, returns whether a restart or a reboot is needed), `restartDevice {instanceId}` and
`undoInterruptPolicy {instanceId}`.

### Power plans

zSets power plans ([ADR-0020](adr/0020-zsets-power-plans-for-games-and-apps.md)) get a page of their own, in the
navigation under Apps. Each plan is a short list of settings in plain words on top of the plan Windows is on:

- **List:** shipped `Boost` and the user's own plans, each with "Used by" chips (Counter-Strike 2, HandBrake) and an
  *Installed in Windows* tag when it is.
- **Editor:** one `SettingsCard` per known setting with a plain description ("Keep efficiency cores awake for
  interrupts" for `HETEROPOLICY` 4, "Never suspend USB devices"), and a closed **Experimental** expander with *Disable
  idle* and its warnings. Shipped plans are read-only; *Duplicate* makes an editable copy.
- **Install in Windows / Remove from Windows:** the one persistent action, behind a confirmation that says the plan
  will stay in Windows until removed.
- **Import .pow:** the app reads the file and the service imports it under a temporary GUID, reads the settings zSets
  knows and deletes it. The result dialog lists the known settings, experimental ones under the warning, and "N other
  settings zSets does not manage", with two buttons: *Save as zSets plan* and *Install whole file in Windows*.

### Experimental: power extras

Experimental power settings live inside power plans (ADR-0020), so this page no longer has switches of its own. It
explains them and lists the plans that have one turned on, with a link to each plan's Experimental section.

- **Disable idle** (`IDLEDISABLE = 1`; [power plan tweaks](research/2026-12-12-power-plan-tweaks.md), PR #34). Off in
  every plan unless turned on there. What was measured and what was not: mouse input delay, slowest 1% of samples
  0.46 → 0.42 ms; frame rate not measured. Warnings: the CPU runs hotter and uses more power, cores that never rest can
  boost a little less, and the service skips it while the PC runs on battery.

New experimental settings land in the plan editor only after the lab shows a measured effect.

### Core map

One tile per core, grouped as the CPU is built (performance cores, then efficiency cores), filled by load and coloured
by who owns it: the accent colour for the game, a second colour for apps under a Process Sets rule, grey for
everything else. It is the one technical picture on Home and
works the same for a dual-CCD AMD CPU later (two groups by cache instead of by core kind).

### Preview controls

`Chart` and `TableView` are in the WinUI Gallery but ship in the Windows App SDK experimental channel (the Gallery
builds on 2.6.6-experimental; the latest stable is 2.7.2). The app targets the stable channel. Until those controls
reach it, the CPU usage line is drawn with a `Polyline` in a small control of our own and the changes table is a
`ListView` with a header row; swapping them later changes only the view.

## Architecture

```mermaid
flowchart LR
    subgraph User["User session (unprivileged)"]
        subgraph App["ZSets.App (WinUI 3)"]
            V[Views XAML] --> VM[ViewModels<br/>CommunityToolkit.Mvvm]
            VM --> St[AppState store]
            Tray[Tray icon] --> VM
            Toast[AppNotifications] --> VM
        end
        St --> Cl["ZSets.Client<br/>pipe client · JSON-RPC · reconnect"]
        St --> Pdh["Load sampler<br/>PDH per-processor counters"]
    end
    subgraph System["LocalSystem"]
        Svc["ZSets.Service<br/>pipe server v2"]
    end
    Cl -- "\\.\pipe\zSets<br/>requests + pushed events" --> Svc
    Core["ZSets.Core<br/>topology · profiles · validator · contracts"]
    Cl --> Core
    VM --> Core
    Svc --> Core
```

| Project | Responsibility | Tested on Linux? |
| --- | --- | --- |
| `ZSets.Core` | Unchanged role. Gains the pipe contracts (request, status, event records) so client and service share one definition | Yes |
| `ZSets.Client` (new) | `IZSetsClient`: connect, typed calls, event stream, reconnect with backoff, version check. No WinUI dependency | Yes, against an in-memory pipe and the real `ServiceRpc` |
| `ZSets.App` (new) | WinUI 3 views, view models, tray, notifications, PDH sampler | View models yes (no WinUI types in them); views on Windows only |

### MVVM and state

- **One store, many views.** `AppState` holds the latest `ServiceStatus`, topology, profiles, activity and load
  samples. View models subscribe to it; nothing else talks to the pipe. That keeps the tray, the window and toasts in
  agreement.
- **View models are plain .NET** (`ObservableObject`, `RelayCommand`) with no WinUI types, so their logic is unit-tested
  on Linux like the rest of Core.
- **Navigation** with `NavigationView`; Mica backdrop; follows the Windows light/dark theme and accent; UI strings in
  `.resw` files (English first, pt-BR possible later).

### Update loop

```mermaid
sequenceDiagram
    autonumber
    participant UI as Window / tray
    participant S as AppState
    participant C as ZSets.Client
    participant Svc as Service
    participant P as PDH sampler

    C->>Svc: hello {client, protocol 2}
    Svc-->>C: status + topology
    C->>Svc: subscribe
    loop while connected
        Svc-->>C: event (applied, processJoined, restored, paused, error)
        C->>S: apply event
        S->>UI: property changes on the UI thread
    end
    loop every 1 s while the window is visible
        P->>S: load, interrupt and DPC % per logical processor
    end
    Note over C,Svc: pipe closed → "service not reachable" banner, retry 1 s, 2 s, 5 s, then every 10 s
```

- Events, not polling, for state. `getStatus` is only called after a reconnect.
- The PDH sampler runs only while the window is visible (tray mini map: every 2 s while its flyout is open), so the
  app costs nothing during a match when it is closed.
- **Per-core load comes from the app itself**: the `Processor Information` counters (`% Processor Time`,
  `% Interrupt Time`, `% DPC Time`, `Interrupts/sec`) are readable by a normal user, so the service does not need a
  metrics API for the MVP.

### Pipe protocol v2

Same transport and ACL as today (JSON-RPC 2.0, one message per line, SYSTEM / Administrators / INTERACTIVE). New
methods are added; v1 methods keep working for `zsets service status/use/pause/resume`.

| Method | Params | Result | MVP |
| --- | --- | --- | --- |
| `hello` | `{client, protocol}` | `{serviceVersion, protocol, capabilities}` | Yes |
| `getStatus`, `setProfiles`, `pause`, `resume` | as v1 | status | Yes |
| `subscribe` | none | then notifications `event` `{kind, at, profile, processes, journalEntries, message}` | Yes |
| `getTopology` | none | `TopologySnapshot` (as `zsets topology --json`) | Yes |
| `listProfiles` | none | name, source (shipped / saved), description, fits this CPU | Yes |
| `getProfile` | `{name}` | profile JSON | Yes |
| `planProfile` | `{profile}` (JSON) | dry-run `PlanReport` against the running processes | Yes |
| `saveProfile` | `{profile}` (JSON) | validated and written to `%ProgramData%\zSets\profiles\<name>.json` | Yes |
| `deleteProfile` | `{name}` | saved profiles only | Yes |
| `restoreNow` | none | restores the session now (like pause, without the sticky flag) | Yes |
| `listProcessSets`, `setProcessSet`, `removeProcessSet`, `enableProcessSet`, `planProcessSet`, `listRunningApps` | see [process-sets.md](process-sets.md) | rules, applied processes, dry run, running apps with what covers them | With ADR-0019 |
| `listPowerPlans`, `getPowerPlan`, `savePowerPlan`, `deletePowerPlan`, `importPowerPlan` (file bytes), `installPowerPlan`, `uninstallPowerPlan` | see ADR-0020 | zSets plans with where they are used; import report (known settings, experimental, count of others); saves validated against the power-setting allowlist | With ADR-0020 |
| `getActivity` | `{since}` | session events from the service log and journal | Yes |
| `exportDiagnostics` | none | path of a zip the user can open | Yes |
| `getSystemChecks` | none | only the checks a normal user cannot read | If needed |
| `getDisplays`, `checkPresentation`, `setMpoMode` | see Experimental | display caps, present mode shares, journaled MPO mode | With ADR-0018 |
| `getRestorePoints`, `createRestorePoint` | none | newest point; creates one through `SRSetRestorePointW` | With the first Experimental page |
| `getInterruptDevices`, `setInterruptPolicy`, `restartDevice`, `undoInterruptPolicy` | see Experimental › Interrupts | device masks, MSI, journaled pin, restart or reboot needed | Later |

Security of `saveProfile`, since a normal user now writes profiles that a LocalSystem service applies:

- The service parses and validates with `ProfileValidator`; names follow the existing rule (no paths).
- Power settings are limited to an allowlist of aliases and GUID pairs the project ships (today's `HETEROPOLICY`,
  `PERFEPP`, `CPMINCORES*`, `SUB_INTSTEER` modes...). Unknown GUIDs are refused, so the pipe cannot become a general
  `powercfg` for any signed-in user.
- The built-in never-touch list still wins over any profile, and shipped profiles cannot be overwritten.
- Each save is written to the service log and the Windows event log with the user's SID.

### Tray, notifications and start-up

- **Tray icon:** [H.NotifyIcon.WinUI](https://www.nuget.org/packages/H.NotifyIcon.WinUI) (a maintained WinUI
  `TaskbarIcon` with a flyout). Fallback if it fights the Windows App SDK version: a small `Shell_NotifyIcon` wrapper
  through CsWin32, the same interop the project already uses. To verify in the first spike.
- **Notifications:** Windows App SDK `AppNotificationManager`, three kinds only (applied, restored, problem), each with
  one action; a setting turns the applied and restored ones off.
- **Taskbar:** a badge notification (dot) while a game is optimized, and a `JumpList` with recent games and the
  tasks Pause optimization and Open activity.
- **Start-up:** the app starts minimised to the tray at sign-in (per-user Run key or startup task, opt-in on first
  run). Closing the window keeps the tray; Exit in the tray menu ends the app. The service keeps working with the app
  closed.
- **Onboarding:** if the pipe is missing, the app shows one screen: what the service does, what it never does, and an
  Install button that runs `zsets service install cs2-game-power` with `runas` (one UAC prompt).

### Packaging

Unpackaged, self-contained, next to `zsets.exe` in `C:\Program Files\zSets` for now; MSIX and signing are decided in
milestone 8. `AppNotificationManager` works unpackaged after registration, which the spike must confirm.

## MVP and later

| Feature | MVP (milestone 7) | Later |
| --- | --- | --- |
| Home: status `InfoBar`, Now playing, Pause / Restore now | ✔ | |
| Core map with load per core | ✔ | Which cores the game's threads ran on (service-side sampling) |
| CPU usage chart | ✔ (own polyline) | `Chart` control when it is stable |
| Games: list, Auto switch, order, add by exe | ✔ | Scan Steam, EA app and Epic libraries |
| Game art from the local Steam cache, icon tiles for the rest | ✔ | Opt-in download from the Steam CDN, art for EA app and Epic |
| Game settings with the plain-word options above | ✔ | Import and export of profiles |
| Activity: sessions and changes with their undo, Safe by design, diagnostics | ✔ | `TableView` when it is stable |
| Settings page | ✔ | |
| PC check page and the "Your PC" strip on Home | ✔ | |
| Experimental hub with the "May not help" bar and the restore point button | | ✔ with the first Experimental page |
| Experimental: display cards, presentation check (route steps, result, Learn more), MPO mode | | ✔ right after the MVP, together with ADR-0018 |
| Power plans page: list, editor, attach, install in Windows, import .pow | | ✔ right after the MVP, with ADR-0020 (Boost while playing stays in the MVP as today's profile setting) |
| Experimental: power extras (Disable idle inside a plan) | | ✔ with the Power plans page |
| Experimental: interrupts view (read-only) | | ✔ after the MVP |
| Experimental: interrupt pinning with device restart and undo | | ✔ last, behind its own ADR |
| First-run dialog with one-click service install | ✔ | |
| Apps page (Process Sets): rules, Add app dialog, tray list | | ✔ right after the MVP, with ADR-0019 |
| Tray flyout, notifications, taskbar badge, jump list | ✔ | Global hotkey to pause |
| A/B benchmarking | | Stays a lab script (`tools/lab`), not an app feature |

The issue's "done when" stays: a profile created in the UI is applied by the service.

## Not doing

- An in-game overlay or anything that runs inside the game process.
- Automatic per-device interrupt affinity or MSI edits (persistent, need a device restart, see the interrupt study);
  manual pinning lives only in Experimental › Interrupts.
- Reserved CPU Sets or other reboot-level changes by default.
- An elevated UI.

## Open questions

1. **Library scan.** Reading store manifests is local and read-only, but it lists the user's games; it stays opt-in.
2. **Light theme.** The mock-ups are dark; the app follows the Windows theme, so both need a pass before release.
