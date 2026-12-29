# M18 Race Flags

Windows tray application for the VSDinside M18's 24 RGB accent LEDs. Reads iRacing flags locally, uses the proven direct HID SETLB report and leaves VSD Craft's button profiles alone.

## Requirements
- Windows 10/11 x64, VSD M18, VSD Craft (for configured buttons).
- .NET 10 SDK for development; NuGet access for restoring packages.
- iRacing memory telemetry enabled (app.ini, irsdkEnableMem=1). The app does not change that file.
- No administrator rights or custom USB driver required for normal use, assuming the device's HID interface is accessible.

## Build and test
From this directory in a normal terminal:

    dotnet restore RaceFlags.slnx
    dotnet build RaceFlags.slnx
    dotnet test RaceFlags.slnx
    dotnet run --project src/RaceFlags.App

Preview the UI without physical USB writes (isolated DryRun data folder; no startup registration):

    dotnet run --project src/RaceFlags.App -- --dry-run

Use --data-dir "C:\path\test-settings" for an explicit separate settings/log directory. Startup registration is unavailable with custom data directories.

Optional recorded telemetry playback (with dry-run to avoid changing the real device):

    dotnet run --project src/RaceFlags.App -- --dry-run --ibt "C:\path\session.ibt"

Build a self-contained Windows executable:

    dotnet publish src/RaceFlags.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish

Launch publish/M18RaceFlags.exe, then turn on "Launch at Windows login" in Settings if desired. To prevent a stale startup target, move the executable into its final location before enabling startup. For a hidden startup launch use --tray.

## Settings and behaviour
Each flag can be enabled or disabled; configure RGB via the native colour picker, frequency (full cycles per second, 0 = solid, max 2), flash duration, and hold/off when flashing ends. Default is 2 Hz/5 seconds, then hold except checkered finishes off. The priority is red > yellow > checkered > blue > white > green. Yellow includes local and full-course/waving flags. Green includes start-go; no recognised/active flag uses idle policy rather than inventing a green signal. A new effective flag cancels the previous animation; repeated telemetry frames do not retrigger it.

The tray icon lets you reopen settings, pause (no further writes; releases control without turning LEDs off), view logs or exit. The settings window includes per-flag Test buttons when iRacing is disconnected. Preview uses draft colour, timing and brightness, then returns to the idle policy; a connection cancels preview. Unplug/reconnect detection polls once per second. When a selected flag/colour changes, only one writer sends the LED report. No display or profile commands are sent.

Saved settings: %LOCALAPPDATA%\M18RaceFlags\settings.json
Logs: %LOCALAPPDATA%\M18RaceFlags\app.log (rotates to app.log.old)
Startup registration: HKCU Software\Microsoft\Windows\CurrentVersion\Run, value M18RaceFlags; only written when the setting is explicitly saved. Uncheck and save to disable it.

## Validation checklist
1. Run --dry-run and use the settings preview. Inspect logs; no hardware writes should occur.
2. Run the actual app; keep VSD Craft open. Test each LED colour and verify that buttons still work.
3. Launch iRacing and check status and flag mapping. Interrupt one flag with a higher-priority flag; verify no stale flash. Verify idle on disconnect.
4. Unplug/reconnect M18, change settings, restart and verify persistence. Test pause and resume. Opt in to startup only after confirming everything.
5. Disable startup again if the executable is moved or no longer needed.

## Sources
- [SVappsLAB iRacingTelemetrySDK](https://github.com/SVappsLAB/iRacingTelemetrySDK)
- [SDK usage](https://github.com/SVappsLAB/iRacingTelemetrySDK/blob/main/docs/ai/SDK_USAGE.md)
- [iRacing SessionFlags](https://sajax.github.io/irsdkdocs/telemetry/sessionflags.html)
- [OpenDeck M18 mappings](https://github.com/ibanks42/opendeck-m18/blob/main/src/mappings.rs)
- [mirajazz M18 protocol](https://docs.rs/crate/mirajazz/0.16.2/source/src/device.rs)
- tools/Set-M18LedColour.ps1 is the physically verified proof of concept.
- docs/IMPLEMENTATION-PLAN.md describes the work and acceptance criteria.


