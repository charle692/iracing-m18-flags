using System.Diagnostics;
using RaceFlags.Core;

namespace RaceFlags.App;

internal sealed record EngineStatus(bool SimulatorConnected, bool FreshTelemetry, bool DeviceConnected, bool Paused, RaceFlag? Flag,
    bool Preview, Rgb? LastColour, string? DeviceError);

internal sealed class BackgroundEngine(ILedOutput output, Action<string> log, AppSettings initialSettings)
{
    private readonly object sync = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly FlagTimeline timeline = new();
    private AppSettings settings = initialSettings.Validate();
    private SessionFlags flags;
    private bool connected, paused;
    private TimeSpan? lastSample;
    private (RaceFlag Flag, FlagRule Rule, int Brightness)? pendingPreview;
    private EngineStatus status = new(false, false, false, false, null, false, null, null);
    public EngineStatus Status { get { lock (sync) return status; } }
    public AppSettings Settings { get { lock (sync) return settings; } }

    public void SetSettings(AppSettings value) { lock (sync) settings = value.Validate(); }
    public void SetPaused(bool value)
    {
        lock (sync) { paused = value; if (value) pendingPreview = null; }
    }
    public bool RequestPreview(RaceFlag flag, FlagRule rule, int brightness)
    {
        lock (sync)
        {
            if (connected || paused) return false;
            pendingPreview = (flag, rule.Validate(AppSettings.Defaults()[flag]), Math.Clamp(brightness, 0, 100));
            return true;
        }
    }
    public void SetConnection(bool value)
    {
        lock (sync)
        {
            if (connected == value) return;
            connected = value;
            lastSample = null; flags = SessionFlags.None;
            if (value) pendingPreview = null;
        }
        log(value ? "iRacing connected." : "iRacing disconnected.");
    }
    public void Sample(SessionFlags value)
    {
        lock (sync)
        {
            if (!connected) return;
            flags = value; lastSample = clock.Elapsed;
        }
    }
    // All HID calls, animation choices and timing are serialized on this worker.
    public async Task RunAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(25));
        string? path = null, error = null;
        Rgb? lastSent = null;
        RaceFlag? previousFlag = null;
        bool previousPreview = false, previousPaused = false;
        var nextProbe = TimeSpan.Zero;
        try
        {
            do
            {
                var now = clock.Elapsed;
                AppSettings config;
                SessionFlags mask;
                bool live, stopped;
                TimeSpan? sample;
                (RaceFlag Flag, FlagRule Rule, int Brightness)? test;
                lock (sync)
                {
                    config = settings; mask = flags; live = connected; stopped = paused; sample = lastSample;
                    test = pendingPreview; pendingPreview = null;
                }
                if (test is { } preview && !stopped)
                    timeline.StartPreview(preview.Flag, preview.Rule, now, live, preview.Brightness);

                if (previousPaused && !stopped) lastSent = null;
                previousPaused = stopped;
                var display = timeline.Update(config, mask, live, stopped, now, sample);
                if (previousFlag != display.Flag || previousPreview != display.Preview)
                {
                    log($"{(display.Preview ? "Preview" : "Flag")}: {display.Flag?.ToString() ?? "none"}");
                    previousFlag = display.Flag; previousPreview = display.Preview;
                }

                if (now >= nextProbe)
                {
                    nextProbe = now + TimeSpan.FromSeconds(1);
                    try
                    {
                        string newPath = output.Probe();
                        if (path != newPath) { lastSent = null; log("M18 output available."); }
                        path = newPath; error = null;
                    }
                    catch (Exception ex)
                    {
                        path = null; lastSent = null;
                        if (error != ex.Message) log("M18: " + ex.Message);
                        error = ex.Message;
                    }
                }
                if (!stopped && path is not null && display.Colour is { } desired && desired != lastSent)
                {
                    try
                    {
                        output.SetColour(path, desired);
                        lastSent = desired;
                    }
                    catch (Exception ex)
                    {
                        if (error != ex.Message) log("LED write failed: " + ex.Message);
                        error = ex.Message; path = null; lastSent = null;
                        nextProbe = clock.Elapsed + TimeSpan.FromSeconds(1);
                    }
                }
                lock (sync)
                    status = new(live, display.Connected, path is not null, stopped, display.Flag, display.Preview, lastSent, error);
            }
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
}


