# 0017. Let the app talk to the service through pipe protocol v2

- **Status:** Accepted
- **Date:** 2026-12-12 (accepted 2026-12-13)

## Context

Milestone 7 adds the WinUI 3 app ([ADR-0007](0007-winui3-for-the-tray-app.md)). The service already serves
`\\.\pipe\zSets` with four methods (`getStatus`, `setProfiles`, `pause`, `resume`,
[ADR-0016](0016-windows-service-with-etw-detection.md)). The app needs more: live updates without polling, the
topology, profile listing, dry runs, saving profiles, the activity of a session and a diagnostics export. The app must
stay unprivileged, and the service only loads profiles by name from its own folder so that no caller can point it at a
file. The draft design is in [ui-design.md](../ui-design.md).

## Decision

- The app runs as the signed-in user and never applies anything itself. Every change goes through the service.
- The pipe gains protocol version 2, additive over v1: `hello`, `subscribe` (pushed `event` notifications),
  `getTopology`, `listProfiles`, `getProfile`, `planProfile`, `saveProfile`, `deleteProfile`, `restoreNow`,
  `getActivity`, `exportDiagnostics`. v1 methods are unchanged.
- `saveProfile` is the only way a user-written profile reaches the service. The service validates it, accepts power
  settings only from a shipped allowlist, never overwrites shipped profiles, keeps the never-touch list on top, and logs
  every save with the caller's SID.
- Contracts move to `ZSets.Core` and a new `ZSets.Client` library holds the pipe client, so both sides share one
  definition and the client is tested on Linux.
- Later features add their own methods to the same protocol, each under its ADR: display and MPO
  ([ADR-0018](0018-mpo-check-and-toggle.md)), Process Sets ([ADR-0019](0019-process-sets-mode.md)), zSets power plans
  ([ADR-0020](0020-zsets-power-plans-for-games-and-apps.md)), and the Experimental restore point and interrupt methods
  listed in [ui-design.md](../ui-design.md). `hello` reports which ones the service has as capabilities.
- Per-core load, interrupt and DPC figures are read by the app from PDH counters, which a normal user can read; the
  service gets no metrics method for now.

## Consequences

- The app needs no elevation except one UAC prompt to install the service.
- Any interactive user can now save profiles the LocalSystem service applies. The allowlist and validation are what
  keep that safe; a test must cover each refused case.
- Pushed events make tray, window and notifications agree without polling, but the service must handle subscribers
  that disappear.
- The CLI keeps working against v1; it can move to `ZSets.Client` later.

## Alternatives considered

- **App writes profile files itself, elevated:** needs a UAC prompt for each save and spreads admin rights into the UI.
- **Polling `getStatus` every second:** simpler server, but laggy toasts and wasted wakeups during a match.
- **gRPC or REST on localhost:** more moving parts and a TCP port, where the named pipe already has the right ACL.
- **Service-side metrics method:** not needed while PDH is readable by the user; reconsider for game-thread placement,
  which needs ETW in the service.
