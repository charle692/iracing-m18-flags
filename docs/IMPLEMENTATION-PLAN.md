# M18 Race Flags — implementation plan

## Goal
A per-user Windows tray app (C#/.NET 10, WinForms) that reads local iRacing telemetry using SVappsLAB.iRacingTelemetrySDK 2.7.0 and changes only the M18's 24 accent LEDs through the validated SETLB USB HID report. VSD Craft remains responsible for buttons and displays.

## Work packages
1. Create the Git repository, solution and core/app/test projects. Keep the existing PowerShell PoC as a reference.
2. Build the core: RGB/report encoding, flag masks, configurable rules, deterministic priority resolution, a monotonic animation timeline and per-flag flash rate/duration/end behaviour.
3. Build a native HID output that identifies the known VID/PID, usage page 0xFFA0, usage 1 and 1025-byte output report. Use only SETLB. Do not reinitialize the dock or claim exclusive USB access. Re-probe when disconnected or periodically to recover from reconnects.
4. Subscribe to typed SessionFlags and SDK connection events. Coalesce updates to the latest state. Do not send sim commands. Handle missing or stale telemetry safely. Optional real-time .ibt playback for offline testing.
5. Integrate the tray icon, non-blocking background worker, settings dialog, per-flag enable/colour/frequency/duration/finish/test, brightness, idle behaviour, start at logon, pause/resume and log access. Apply changes immediately on Save; preview only when no live session is connected.
6. Persist versioned JSON under LocalAppData; opt-in per-user Startup entry; one instance at a time; bounded logs; error/recovery status.
7. Automated xUnit tests for priority, duplicate frames, timing, interruption, off/hold behaviour, brightness, stale/disconnect/preview and exact packet bytes. Build, publish and manually test the physical device with VSD Craft running.

## Defaults and decisions
- Red > yellow (local/waving/full course) > checkered > blue > white > green. Disabled rules are skipped. Green includes the start-go flag. Unknown flags do not invent a green state.
- All six enabled; two full flashes/second (250 ms on, 250 ms off), five seconds, then solid except checkered ends off. Frequency zero gives solid; range 0–2 Hz. White is the iRacing white flag, not a prediction of laps remaining.
- RGB default red FF0000, yellow FFFF00, checkered FFFFFF, blue 0000FF, white FFFFFF, green 00FF00.
- Idle/disconnected off by default; optionally preserve the last colour or choose a custom idle colour. Brightness 100%. Startup opt-in and pause stops further writes. If telemetry is stale for 2 seconds treat it as disconnected.
- Same effective flag does not restart its animation; a different effective flag interrupts immediately. Falling back to another flag starts that flag's configured animation.
- The SDK is used only for telemetry. No key bindings or simulator settings are edited; no elevation or driver install needed.
- Hardware test is manual and must be confirmed by the user. Build and test depend on .NET 10 SDK and NuGet reachability.

## Acceptance
Build and xUnit pass; tray launches with no sim or dock; rules persist on restart; live connection and flags read without blocking; preview and live transitions produce expected physical output; unplug/reconnect works; VSD Craft buttons remain functional; startup runs only after opt-in.

