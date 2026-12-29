namespace RaceFlags.Core;

public static class FlagSelector
{
    // Higher priority wins; local, waving and full-course yellow are equivalent.
    private static readonly (RaceFlag Flag, SessionFlags Mask)[] Priorities =
    [
        (RaceFlag.Red, SessionFlags.Red),
        (RaceFlag.Yellow, SessionFlags.Yellow | SessionFlags.YellowWaving | SessionFlags.Caution | SessionFlags.CautionWaving),
        (RaceFlag.Checkered, SessionFlags.Checkered),
        (RaceFlag.Blue, SessionFlags.Blue),
        (RaceFlag.White, SessionFlags.White),
        (RaceFlag.Green, SessionFlags.Green | SessionFlags.StartGo)
    ];
    public static RaceFlag? Select(SessionFlags flags, AppSettings settings)
    {
        foreach (var (flag, mask) in Priorities)
            if ((flags & mask) != 0 && settings.Flags.TryGetValue(flag, out var rule) && rule.Enabled) return flag;
        return null;
    }
}

public static class FlashPattern
{
    public static Rgb ColourAt(FlagRule rule, int brightness, TimeSpan elapsed)
    {
        var colour = rule.Rgb.Scale(brightness);
        var seconds = Math.Max(0, elapsed.TotalSeconds);
        // A disabled animation means solid; the finish policy applies only to completed flashing.
        if (rule.FlashHz <= 0 || rule.FlashSeconds <= 0) return colour;
        if (seconds >= rule.FlashSeconds) return rule.Finish == FinishMode.Off ? Rgb.Off : colour;
        var phase = (long)Math.Floor(seconds * rule.FlashHz * 2);
        return phase % 2 == 0 ? colour : Rgb.Off;
    }
}

public readonly record struct DisplayState(RaceFlag? Flag, Rgb? Colour, bool Preview, bool Connected, bool Paused);

// A pure, deterministic timeline; call from one serialized worker.
public sealed class FlagTimeline
{
    private RaceFlag? active;
    private FlagRule? activeRule;
    private TimeSpan started;
    private FlagRule? preview;
    private RaceFlag? previewFlag;
    private TimeSpan previewStarted;
    private TimeSpan previewUntil;
    private int? previewBrightness;
    public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(2);

    public bool StartPreview(RaceFlag flag, FlagRule rule, TimeSpan now, bool connected, int? brightness = null)
    {
        if (connected) return false;
        preview = rule;
        previewBrightness = brightness;
        previewFlag = flag;
        previewStarted = now;
        previewUntil = now + TimeSpan.FromSeconds(Math.Clamp(rule.FlashSeconds, 0, 60) + 1);
        return true;
    }

    public DisplayState Update(AppSettings settings, SessionFlags flags, bool connected, bool paused, TimeSpan now, TimeSpan? lastSample)
    {
        bool fresh = connected && lastSample is { } sample && now - sample <= StaleAfter;
        if (paused || connected || now >= previewUntil) { preview = null; previewFlag = null; }
        if (paused) { active = null; activeRule = null; return new(null, null, false, fresh, true); }
        if (preview is { } testRule)
        {
            active = null; activeRule = null;
            return new(previewFlag, FlashPattern.ColourAt(testRule, previewBrightness ?? settings.Brightness, now - previewStarted), true, false, false);
        }
        var selected = fresh ? FlagSelector.Select(flags, settings) : null;
        var rule = selected is { } flag ? settings.Flags[flag] : null;
        if (selected != active || rule != activeRule) { active = selected; activeRule = rule; started = now; }
        return new(selected, rule is null ? settings.IdleRgb() : FlashPattern.ColourAt(rule, settings.Brightness, now - started), false, fresh, false);
    }
}

public static class M18Report
{
    public const int ReportLength = 1025;
    public const int LedCount = 24;
    private static readonly byte[] Header = [0, 0x43, 0x52, 0x54, 0, 0, 0x53, 0x45, 0x54, 0x4C, 0x42];

    public static byte[] Create(Rgb rgb)
    {
        var report = new byte[ReportLength];
        Header.CopyTo(report, 0);
        for (int i = 0; i < LedCount; i++)
        {
            int offset = Header.Length + i * 3;
            report[offset] = rgb.R; report[offset + 1] = rgb.G; report[offset + 2] = rgb.B;
        }
        return report;
    }
}


