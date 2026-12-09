# 0004. Offer three policies: Game, Inverse, Inverse + Game

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

There are two ways to keep the game's critical threads free of interference: steer the game toward the best cores, or
steer everything else away from them. Steering the game means opening a handle to the game process, which is the one
action an anti-cheat may notice. Steering the background never touches the game.

## Decision

Three policies, chosen per profile:

| Policy | Game process | Background processes |
| --- | --- | --- |
| **Game** | Default CPU Set = chosen cores (for example all P-cores) | Untouched |
| **Inverse** | Untouched | Default CPU Set = chosen E-core cluster(s), EcoQoS, `BelowNormal` priority |
| **Inverse + Game** | As in Game | As in Inverse, with no overlap with the game's set |

Profile variations on the i7-14700K:

- **No-SMT**: one logical processor per P-core for the game; Inverse must also exclude the SMT siblings of those
  P-cores, or the core is not really alone.
- **P + 2 E clusters**: game on 16 P-core threads + 8 E-cores (24 logical, matching Battlefield 6's 24 job threads),
  background on the last E-core cluster, which has its own L2.

Inverse is the default and is tested first, because it is invisible to the game.

## Consequences

- Inverse works even when an anti-cheat denies a handle to the game.
- Every Game profile must state how many logical processors it gives the game, next to the game's own thread settings.
- A never-touch list protects `audiodg`, `dwm`, `csrss`, peripheral driver hosts and anti-cheat services from Inverse.
