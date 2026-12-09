# Plan: milestone 1 · Foundation

**Goal:** a repository where every later milestone can start coding at once: solution, CI, docs and GitHub
organization, plus the first real feature, `zsets topology`, checked against Coreinfo on the i7-14700K.

**Done when:** `zsets topology` on the lab machine matches Coreinfo and the `build` check is green.

## Steps

1. **Solution layout** — `zSets.slnx`, `Directory.Build.props` (nullable, warnings as errors, analyzers, MinVer),
   central package versions, `global.json` (SDK 10, Microsoft.Testing.Platform).
2. **ZSets.Core.Topology** (TDD with the fixture)
   - `TopologySnapshot` (raw, JSON) → `TopologyBuilder` → `CpuTopology` (cores, SMT siblings, kind, L2 clusters,
     LLC domains) → `TopologyReport` (text and Coreinfo-style map).
   - Fixture `i7-14700K.json` synthesized from Coreinfo, plus Coreinfo's own map as expected output.
   - Synthetic fixtures: uniform 8-core, dual-CCD 16-core, three-tier hybrid, invalid inputs.
3. **ZSets.Win32.TopologyReader** — CsWin32 for `GetSystemCpuSetInformation` and `GetLogicalProcessorInformationEx`
   (`RelationCache`). Read-only, no process handles.
4. **ZSets.Cli** — `zsets topology [--json] [--out]`, `--version`, `--help`; `asInvoker` manifest.
5. **Hardware tests** — skipped unless `ZSETS_HARDWARE_TESTS=1`; compare the live machine with a named fixture.
6. **CI** — `ci.yml` job `build` on `windows-latest`: build, test, publish single-file exe, smoke run, upload artifact.
   Dependabot for NuGet and Actions.
7. **Docs** — README, CONTRIBUTING, SECURITY, architecture with Mermaid, roadmap, glossary, ADRs 0001–0010, lab
   machine inventory, hypotheses, runbooks.
8. **GitHub organization** — issue templates (task, experiment, bug), PR template with safety checklist, CODEOWNERS,
   labels, milestones 1–8, one issue per milestone plus the first lab experiments.

## Out of scope

- Any command that changes the system.
- `ZSets.Service` and `ZSets.App` projects (created in their milestones, so the build stays green on every OS).
- Release workflow and code signing (milestone 8).

## Follow-ups

- ~~Replace the synthesized fixture with real `zsets topology --out` output from the lab machine.~~ Done (#2).
- Enable the `main` ruleset once the `build` check has run once.
