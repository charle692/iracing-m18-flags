using RaceFlags.Core;
using Xunit;

namespace RaceFlags.Tests;

public class LogicTests
{
    private static readonly AppSettings Defaults = new();
    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void PacketMatchesProvenM18Protocol()
    {
        byte[] header = [0, 0x43, 0x52, 0x54, 0, 0, 0x53, 0x45, 0x54, 0x4C, 0x42];
        var packet = M18Report.Create(new Rgb(0x12, 0x34, 0x56));
        Assert.Equal(1025, packet.Length);
        Assert.Equal(header, packet[..11]);
        for (int i = 0; i < 24; ++i) Assert.Equal(new byte[] {0x12,0x34,0x56}, packet[(11+i*3)..(14+i*3)]);
        Assert.All(packet[83..], b => Assert.Equal((byte)0, b));
        Assert.All(M18Report.Create(Rgb.Off)[11..], b => Assert.Equal((byte)0, b));
    }

    [Theory]
    [InlineData(SessionFlags.Yellow, RaceFlag.Yellow)]
    [InlineData(SessionFlags.YellowWaving, RaceFlag.Yellow)]
    [InlineData(SessionFlags.Caution, RaceFlag.Yellow)]
    [InlineData(SessionFlags.CautionWaving, RaceFlag.Yellow)]
    [InlineData(SessionFlags.StartGo, RaceFlag.Green)]
    [InlineData(SessionFlags.White | SessionFlags.Green, RaceFlag.White)]
    [InlineData(SessionFlags.Blue | SessionFlags.Green | SessionFlags.White, RaceFlag.Blue)]
    [InlineData(SessionFlags.Checkered | SessionFlags.Blue | SessionFlags.Green, RaceFlag.Checkered)]
    [InlineData(SessionFlags.Caution | SessionFlags.Checkered | SessionFlags.Green, RaceFlag.Yellow)]
    [InlineData(SessionFlags.Red | SessionFlags.Caution | SessionFlags.Blue, RaceFlag.Red)]
    public void PriorityAndAliases(SessionFlags mask, RaceFlag expected) => Assert.Equal(expected, FlagSelector.Select(mask, Defaults));

    [Fact]
    public void DisabledFlagFallsThrough()
    {
        var rules = AppSettings.Defaults();
        rules[RaceFlag.Yellow] = rules[RaceFlag.Yellow] with { Enabled = false };
        var settings = new AppSettings { Flags = rules };
        Assert.Equal(RaceFlag.Green, FlagSelector.Select(SessionFlags.Yellow | SessionFlags.Green, settings));
        Assert.Null(FlagSelector.Select(SessionFlags.Yellow, settings));
        Assert.Null(FlagSelector.Select((SessionFlags)0x00010000, settings)); // unsupported penalty flag
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(0.249, true)]
    [InlineData(0.25, false)]
    [InlineData(0.5, true)]
    [InlineData(4.75, false)]
    [InlineData(5, true)]
    [InlineData(12, true)]
    public void TwoHertzAndFiveSecondHold(double seconds, bool on)
    {
        var rule = Defaults.Flags[RaceFlag.Green];
        Assert.Equal(on ? rule.Rgb : Rgb.Off, FlashPattern.ColourAt(rule, 100, At(seconds)));
    }

    [Fact]
    public void CheckeredFinishesOffAndSolidModeDoesNotFlash()
    {
        var rule = Defaults.Flags[RaceFlag.Checkered];
        Assert.Equal(Rgb.Off, FlashPattern.ColourAt(rule, 100, At(5)));
        Assert.Equal(rule.Rgb, FlashPattern.ColourAt(rule with { FlashHz = 0 }, 100, At(20)));
    }

    [Fact]
    public void DuplicateFramesDoNotRestartAndNewFlagInterrupts()
    {
        var t = new FlagTimeline();
        Assert.Equal(Defaults.Flags[RaceFlag.Green].Rgb, t.Update(Defaults, SessionFlags.Green, true, false, At(0), At(0)).Colour);
        Assert.Equal(Rgb.Off, t.Update(Defaults, SessionFlags.Green, true, false, At(0.3), At(0.3)).Colour);
        var yellow = t.Update(Defaults, SessionFlags.Green | SessionFlags.Yellow, true, false, At(0.35), At(0.35));
        Assert.Equal(RaceFlag.Yellow, yellow.Flag);
        Assert.Equal(Defaults.Flags[RaceFlag.Yellow].Rgb, yellow.Colour);
        var green = t.Update(Defaults, SessionFlags.Green, true, false, At(0.6), At(0.6));
        Assert.Equal(Defaults.Flags[RaceFlag.Green].Rgb, green.Colour);
    }

    [Fact]
    public void DisconnectStaleAndPauseDoNotDisplayOldFlag()
    {
        var t = new FlagTimeline();
        t.Update(Defaults, SessionFlags.Blue, true, false, At(0), At(0));
        Assert.Equal(Rgb.Off, t.Update(Defaults, SessionFlags.Blue, false, false, At(0.1), At(0)).Colour);
        Assert.Equal(Rgb.Off, t.Update(Defaults, SessionFlags.Blue, true, false, At(2.1), At(0)).Colour);
        Assert.Null(t.Update(Defaults, SessionFlags.Blue, true, true, At(3), At(3)).Colour);
        Assert.Null(t.Update(Defaults with { Idle = IdleMode.KeepLast }, SessionFlags.None, false, false, At(4), null).Colour);
    }

    [Fact]
    public void PreviewUsesDraftBrightnessAndIsCancelledByConnection()
    {
        var t = new FlagTimeline();
        Assert.False(t.StartPreview(RaceFlag.Blue, Defaults.Flags[RaceFlag.Blue], At(0), true));
        Assert.True(t.StartPreview(RaceFlag.Blue, Defaults.Flags[RaceFlag.Blue], At(0), false, 50));
        var preview = t.Update(Defaults, SessionFlags.None, false, false, At(0), null);
        Assert.True(preview.Preview);
        Assert.Equal(new Rgb(0, 0, 128), preview.Colour);
        var live = t.Update(Defaults, SessionFlags.Red, true, false, At(1), At(1));
        Assert.False(live.Preview);
        Assert.Equal(RaceFlag.Red, live.Flag);
    }

    [Fact]
    public void PreviewExpiresAndReturnsToIdle()
    {
        var t = new FlagTimeline();
        t.StartPreview(RaceFlag.Blue, Defaults.Flags[RaceFlag.Blue], At(0), false);
        Assert.True(t.Update(Defaults, SessionFlags.None, false, false, At(5.9), null).Preview);
        Assert.False(t.Update(Defaults, SessionFlags.None, false, false, At(6), null).Preview);
    }

    [Fact]
    public void ConfigRoundTripAndClampsInvalidValues()
    {
        string folder = Path.Combine(Path.GetTempPath(), "M18RaceFlagsTest-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "settings.json");
        var rules = AppSettings.Defaults();
        rules[RaceFlag.Blue] = new(false, "#FFAB01", 9, -5, FinishMode.Off);
        try
        {
            SettingsStore.Save(path, new AppSettings { Brightness = 200, Flags = rules, Idle = IdleMode.Custom, IdleColour = "#123456" });
            var loaded = SettingsStore.Load(path, _ => throw new Exception("Unexpected load warning"));
            Assert.Equal(100, loaded.Brightness);
            Assert.Equal("#FFAB01", loaded.Flags[RaceFlag.Blue].Colour);
            Assert.False(loaded.Flags[RaceFlag.Blue].Enabled);
            Assert.Equal(2d, loaded.Flags[RaceFlag.Blue].FlashHz);
            Assert.Equal(0d, loaded.Flags[RaceFlag.Blue].FlashSeconds);
            Assert.Equal(new Rgb(0x12, 0x34, 0x56), loaded.IdleRgb());
            Assert.Equal(6, loaded.Flags.Count);
        }
        finally { if (File.Exists(path)) File.Delete(path); if (Directory.Exists(folder)) Directory.Delete(folder); }
    }
}

