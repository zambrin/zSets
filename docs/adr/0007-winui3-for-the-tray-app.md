# 0007. Build the tray app with WinUI 3

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

The app shows live status, edits profiles and visualizes the topology. Options were WinUI 3 (Windows App SDK) and WPF.

## Decision

Use **WinUI 3** with the Windows App SDK for `ZSets.App`. The app is unprivileged and talks to the service over a named
pipe; it never applies policies itself.

## Consequences

- Native Windows 11 look (Mica, Fluent controls) that fits a Windows 11-only tool.
- WinUI 3 has no built-in tray icon API; a small helper (Shell_NotifyIcon through CsWin32 or a community package) is
  needed. This is evaluated in milestone 7.
- Packaging (MSIX or unpackaged) is decided with distribution in milestone 8.

## Alternatives considered

- **WPF**: simpler and mature, tray support through common libraries, but looks dated on Windows 11.
