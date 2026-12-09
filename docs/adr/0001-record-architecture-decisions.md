# 0001. Record architecture decisions

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

zSets is built over several milestones and many work sessions. Decisions about scheduling, privileges and anti-cheat
safety are easy to forget and easy to undo by accident.

## Decision

Keep architecture decision records in `docs/adr/`, in the format of Michael Nygard's ADRs, one decision per file. A pull
request that makes a decision includes its ADR.

## Consequences

Anyone can see why the code is the way it is. Reversing a decision needs a new ADR, which makes the reversal explicit.
