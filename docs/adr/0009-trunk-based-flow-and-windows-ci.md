# 0009. Trunk-based flow, Windows CI, everything in English

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

Development happens in a Linux container (agent) and testing on the maintainer's Windows machine. GitHub-hosted
Windows runners are free for public repositories but run on VMs without hybrid CPUs.

## Decision

- **Trunk-based**: `main` is always buildable; short-lived branches; draft PRs; squash merge by the maintainer only.
- `main` is protected by a ruleset that requires a pull request and the `build` check.
- **CI** (`.github/workflows/ci.yml`, job `build`) runs on `windows-latest`: restore, build with warnings as errors,
  tests, publish of a self-contained `zsets.exe`, a smoke run of `zsets topology`, and upload of the exe as an artifact.
- Hardware-dependent tests are skipped in CI and run on the maintainer's machine.
- Versions come from git tags through MinVer (`v0.x.y`, SemVer 0.x while things change).
- Conventional Commits; Dependabot for NuGet and Actions.
- Everything in the repository is in English: code, UI strings, docs, issues, PRs, commits.

## Consequences

- No automatic deployment to the test machine: the "CD" is the artifact and, later, tag-based releases.
- CI proves compilation and logic; real behavior is proven by running the artifact on hardware.
