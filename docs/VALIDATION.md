# Validation — 2026-12-29

- Built the complete solution with .NET SDK 10.0.405 and the actual SVappsLAB.iRacingTelemetrySDK 2.7.0 NuGet package: zero warnings, zero errors.
- All 25 xUnit tests passed (packet layout, flag masks/priority, disabled flags, timing, interruption, stale/disconnected state, preview, settings).
- Pinned YamlDotNet 18.1.2 to resolve transitive-package vulnerability GHSA-r5w3-c3gf-w53h.
- Rendered and visually inspected the WinForms settings window at 100% scaling. All controls/rows visible.
- Framework-dependent and self-contained published binaries both stayed running in dry-run tray smoke tests, logged mock LED output, and were stopped after the test. No HID writes or startup registry changes made.
- Actual iRacing shared-memory access was denied inside the restricted task environment. Live telemetry, hardware flashes with this app, reconnect, tray interaction on the user's desktop, and startup registration need manual acceptance in a normal Windows session. The earlier PowerShell proof of concept was tested by the user on the real M18 while VSD Craft ran.
- Published x64 executable (self-contained single file): publish/M18RaceFlags.exe; SHA-256 E7F596D663DBCEC6AB6A3D1636AEFA4D70C7FB2CED8ECB8D0C821B40F1197C7A.
