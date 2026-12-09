# 0002. Use C# on .NET 10 with CsWin32 for interop

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

zSets calls Win32 APIs (CPU Sets, process power throttling, power plans, ETW) and needs a Windows service and a modern
tray app. The maintainer is new to Windows desktop development, so the stack should be one language with good tooling.
Most of the logic (topology, policies) should be testable on Linux, where the development agent works.

## Decision

- C# on **.NET 10 (LTS)** for every component.
- **Microsoft.Windows.CsWin32** source generator for P/Invoke, listing APIs in `NativeMethods.txt`. No hand-written
  signatures.
- Pure logic in `ZSets.Core` (`net10.0`); everything that touches Windows in `ZSets.Win32` (`net10.0-windows`).
- Ship `zsets.exe` as a self-contained single file, so users do not need to install .NET.

## Consequences

- One toolchain for CLI, service and WinUI 3 app.
- CsWin32 generates correct struct layouts from Microsoft's metadata, which matters for variable-length records such as
  `SYSTEM_CPU_SET_INFORMATION` and `CACHE_RELATIONSHIP`.
- The self-contained exe is trimmed and compressed (about 11 MB instead of 44 MB untrimmed). Core and Win32 are marked
  AOT-compatible so the trim analyzers run on every build; JSON uses source generation.
- `ZSets.Core` and its tests build and run on Linux, so most bugs are caught without Windows.

## Alternatives considered

- **C++**: smallest binaries, but harder to keep safe and slower to iterate for a solo maintainer.
- **Rust with `windows-rs`**: good bindings, but no first-class path to WinUI 3 or a Windows service with the same
  ergonomics.
- **Hand-written P/Invoke**: error-prone for unions and variable-length structs.
