# 0012. Protect a built-in never-touch list and keep Inverse to the game's session

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

The Inverse policy changes processes zSets did not start. Some of them must never be slowed or moved: the audio engine
(`audiodg`) crackles, the compositor (`dwm`) stutters, peripheral software adds input lag, and anti-cheat processes may
react to any handle. Windows services (session 0) host audio, input and driver work too, often inside `svchost`.
ADR-0004 asked for a never-touch list; the question is how strong it is.

## Decision

- `NeverTouchList.BuiltIn` in `ZSets.Core` lists protected processes by category: Windows core (`csrss`, `lsass`,
  `svchost`, ...), audio/compositor/input (`audiodg`, `dwm`, `ctfmon`, `TextInputHost`, GameInput, NVIDIA overlay), driver hosts and peripheral
  software (`WUDFHost`, NVIDIA/AMD display containers, Realtek audio, Logitech, Razer, Corsair, SteelSeries, FanControl), anti-cheat
  (EasyAntiCheat, BattlEye, EA Javelin, Vanguard, FACEIT), measurement (`PresentMon`) and zSets itself.
- **Profiles can add names but never remove one.** The list wins over every other rule, including a background list
  that names a protected process. A game executable on the list is a profile error.
- Process IDs 0 and 4 are always skipped.
- By default the Inverse policy only steers processes **in the game's Windows session** (the user's apps). Services
  are steered only when a profile sets `includeServices`.
- Names match case-insensitively, with or without `.exe`, and `*` wildcards.

## Consequences

- The default Inverse policy steers user apps (browsers, chat, launchers), which is what the lab targets, and leaves
  services alone.
- The list will need entries as users report peripheral software; each one is a one-line change with a test.
- A protected process that really hurts a game cannot be steered by zSets. That is accepted.

## Alternatives considered

- **Only a user-editable list.** One wrong edit could steer `audiodg`.
- **Steer services by default.** Larger effect on paper, but services host audio, input and drivers, and most deny a
  limited handle anyway.
