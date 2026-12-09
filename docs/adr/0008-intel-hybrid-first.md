# 0008. Support Intel hybrid CPUs first, AMD multi-CCD later

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

The maintainer's test machine is an Intel Core i7-14700K (8 P-cores with HT, 12 E-cores in three clusters). Without real
hardware, AMD multi-CCD policies cannot be validated.

## Decision

Build and validate every milestone on Intel hybrid first. Keep the topology model general (last-level cache domains,
`Uniform` and `Intermediate` core kinds) so AMD support needs policies, not a new model. Start AMD after milestone 5,
with fixtures contributed from real Ryzen machines.

## Consequences

- The i7-14700K fixture is the reference for tests.
- Dual-CCD tests use synthetic fixtures until a real dump is available.
