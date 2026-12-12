# The zSets app (draft design)

**Status:** draft for review, milestone 7 ([#17](https://github.com/zambrin/zSets/issues/17)). No app code exists yet.
Screens: [design canvas](https://claude.ai/artifact/TVRHJTXRAJTRkGVWZCDEiC). Decision record:
[ADR-0017](adr/0017-app-talks-to-the-service-through-pipe-protocol-v2.md).

The app is a window and a tray icon for a user who games on a hybrid CPU. It answers three questions at a glance and
lets the user act on them without a terminal:

1. **What is zSets doing right now?** Which game, which profile, which processes, which power settings.
2. **Is it helping?** Lab numbers for the profile, and a one-click A/B run to check on this PC.
3. **Can I trust it?** Every change listed with its undo, what zSets never does, and a diagnostics export.

## Principles

| Principle | What it means for the app |
| --- | --- |
| Unprivileged | The app runs as the signed-in user (`asInvoker`). Only the service has administrator rights. The one exception is installing the service, which launches `zsets service install` elevated once |
| The service decides | The app never applies CPU Sets or power settings itself. It reads state and asks the service through the pipe |
| Evidence first | Settings carry the lab's verdict on this PC (measured gain, neutral, harmful). Defaults are the measured best |
| Nothing hidden | Each change is visible with the API and access right it used and the way it is undone |
| Quiet while playing | No overlay, no focus stealing, no work in the game process. The window can stay closed for weeks |

## Screens

| Screen | Purpose | Main parts |
| --- | --- | --- |
| **Live** (home) | What is applied now | Status header (game, profile, since when), Pause / Restore now / Edit profile, topology map, "In effect now", lab result of the profile |
| **Games** | Which games zSets watches and in what order | Game cards (exe, store, profile, auto-apply switch, measured result), priority order, library scan with suggested profiles |
| **Profile studio** | Create and edit profiles without JSON | Policy switch (Game / Inverse / Inverse + Game), core picker, session power settings with evidence badges, never-touch list, dry-run preview, JSON view, Save for the service |
| **Bench lab** | Measure a profile on this PC | A vs B picker, run order (warm-up, then ABABAB), PresentMon capture, mean and spread per metric, verdict against the noise, history |
| **Activity** | Trust and support | Session timeline (detect, apply, join, restore, check), what zSets never does, access rights it asks for, diagnostics export |
| **Tray** | Control without opening the window | Status, mini core map, profile picker for the running game, Pause, Open |
| **Notifications** | Tell the user once | Applied, restored, service missing or failed; each with one action |

### Topology map

The map is the app's signature. One tile per logical processor, grouped as the CPU is built: P-cores with their two
threads (favored cores starred), E-cores in their L2 clusters. Each tile shows:

- load (fill height), coloured by who owns the core: the game chain's CPU Set (orange) or everything else (blue);
- interrupt and DPC time per logical processor (yellow figure), which is what made `HETEROPOLICY` 4 visible: with
  policy 0 CPU 0 took about 5,100 interrupts/s and 15.7% of its time, with policy 4 about 1,000/s and none
  ([interrupt affinity](research/2026-12-12-interrupt-affinity.md)).

The same component draws a dual-CCD AMD CPU later (two LLC domains instead of core kinds).

### Evidence badges

Each setting in the profile studio shows what the lab measured on the reference PC, from a table shipped with the app
(later: from the user's own Bench lab history):

| Setting | Badge |
| --- | --- |
| `HETEROPOLICY` 4 in the session plan | Measured +6% (stock) to +9% (with Game policy) |
| Energy performance preference 0 | Neutral |
| `CPMINCORES1` (keep P-cores unparked) | No effect |
| Leave CPU 0 out of the game's CPU Set | Measured −1% |
| Interrupt steering mode 4 | Measured −8% |
| Steam on E-cores | Locked off: 20–47 ms hitches |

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
| `getActivity` | `{since}` | session events from the service log and journal | Yes |
| `exportDiagnostics` | none | path of a zip the user can open | Yes |
| `startBench`, `getBench` | run plan | progress events, results folder | Later |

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
| Live screen: status, Pause, Restore now, Edit profile | ✔ | |
| Topology map with load + interrupts/DPC per logical processor | ✔ | Game-thread placement lens (service-side ETW sampling) |
| Tray flyout with profile picker and Pause | ✔ | Global hotkey to pause |
| Notifications: applied / restored / problem | ✔ | Session report card when the game exits |
| Profile studio: form, core picker, evidence badges, dry run, save | ✔ | Import/export and sharing of profiles |
| Games screen: list, order, auto-apply switch | ✔ | Library scan (Steam, EA app, Epic manifests) with suggested profiles |
| Activity timeline, safety page, diagnostics export | ✔ | |
| Onboarding with one-click service install | ✔ | |
| Bench lab: A/B with PresentMon, noise band, history | | ✔ (biggest later item) |
| Hitch detective: frames over 20 ms vs processes started that second | | ✔ |
| Command palette (Ctrl+K) | | ✔ |
| AMD dual-CCD map | | ✔ with AMD support |

The issue's "done when" stays: a profile created in the UI is applied by the service.

## Not doing

- An in-game overlay or anything that runs inside the game process.
- Automatic per-device interrupt affinity or MSI edits (persistent, need a device restart, see the interrupt study).
- Reserved CPU Sets or other reboot-level changes by default.
- An elevated UI.

## Open questions

1. **Core picker vs profile format.** The picker allows any set of P-cores, but `gameCores` only has
   `performanceCores` (all or none) and `efficiencyClusters` (a count). Either the picker offers only what the format
   can say (all P-cores, SMT on/off, 0–3 E clusters), or the format gains an explicit core list (schema version 2).
   Proposal: MVP picker limited to the format; schema 2 later if someone needs it.
2. **Bench lab runner.** PresentMon needs ETW rights. Options: the service runs the bundled PresentMon (it already runs
   an ETW session), or the app starts it elevated for each run (one UAC prompt per A/B). Proposal: the service, from
   its own folder only, when the Bench lab is built.
3. **Library scan.** Reading store manifests is read-only and local, but it lists the user's games; it stays opt-in.
