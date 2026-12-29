using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RaceFlags.Core;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static readonly Rgb Off = new(0, 0, 0);
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";
    public static bool TryParse(string? value, out Rgb rgb)
    {
        rgb = Off;
        if (value is null) return false;
        value = value.Trim().TrimStart('#');
        if (value.Length != 6 || !uint.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint n)) return false;
        rgb = new((byte)(n >> 16), (byte)(n >> 8), (byte)n);
        return true;
    }
    public Rgb Scale(int brightness)
    {
        var factor = Math.Clamp(brightness, 0, 100) / 100d;
        return new((byte)Math.Round(R * factor), (byte)Math.Round(G * factor), (byte)Math.Round(B * factor));
    }
}

public enum RaceFlag { Red, Yellow, Checkered, Blue, White, Green }
public enum FinishMode { Hold, Off }
public enum IdleMode { Off, KeepLast, Custom }

// iRacing SDK bitfield: https://sajax.github.io/irsdkdocs/telemetry/sessionflags.html
[Flags]
public enum SessionFlags : uint
{
    None = 0,
    Checkered = 0x00000001, White = 0x00000002, Green = 0x00000004,
    Yellow = 0x00000008, Red = 0x00000010, Blue = 0x00000020,
    YellowWaving = 0x00000100, Caution = 0x00004000, CautionWaving = 0x00008000,
    StartGo = 0x80000000
}

public sealed record FlagRule(bool Enabled, string Colour, double FlashHz, double FlashSeconds, FinishMode Finish)
{
    [JsonIgnore]
    public Rgb Rgb => RaceFlags.Core.Rgb.TryParse(Colour, out var colour) ? colour : RaceFlags.Core.Rgb.Off;
    public FlagRule Validate(FlagRule fallback) => this with
    {
        Colour = RaceFlags.Core.Rgb.TryParse(Colour, out var rgb) ? rgb.Hex : fallback.Colour,
        FlashHz = double.IsFinite(FlashHz) ? Math.Clamp(FlashHz, 0, 2) : fallback.FlashHz,
        FlashSeconds = double.IsFinite(FlashSeconds) ? Math.Clamp(FlashSeconds, 0, 60) : fallback.FlashSeconds,
        Finish = Enum.IsDefined(Finish) ? Finish : fallback.Finish
    };
}

public sealed record AppSettings
{
    public int SchemaVersion { get; init; } = 1;
    public bool StartAtLogin { get; init; }
    public int Brightness { get; init; } = 100;
    public IdleMode Idle { get; init; } = IdleMode.Off;
    public string IdleColour { get; init; } = "#000000";
    public Dictionary<RaceFlag, FlagRule> Flags { get; init; } = Defaults();
    public static Dictionary<RaceFlag, FlagRule> Defaults() => new()
    {
        [RaceFlag.Red] = new(true, "#FF0000", 2, 5, FinishMode.Hold),
        [RaceFlag.Yellow] = new(true, "#FFFF00", 2, 5, FinishMode.Hold),
        [RaceFlag.Checkered] = new(true, "#FFFFFF", 2, 5, FinishMode.Off),
        [RaceFlag.Blue] = new(true, "#0000FF", 2, 5, FinishMode.Hold),
        [RaceFlag.White] = new(true, "#FFFFFF", 2, 5, FinishMode.Hold),
        [RaceFlag.Green] = new(true, "#00FF00", 2, 5, FinishMode.Hold)
    };
    public AppSettings Validate()
    {
        var result = Defaults();
        foreach (var key in result.Keys.ToArray())
            if (Flags is not null && Flags.TryGetValue(key, out var rule) && rule is not null)
                result[key] = rule.Validate(result[key]);
        return this with
        {
            SchemaVersion = 1, Brightness = Math.Clamp(Brightness, 0, 100),
            Idle = Enum.IsDefined(Idle) ? Idle : IdleMode.Off,
            IdleColour = Rgb.TryParse(IdleColour, out var rgb) ? rgb.Hex : "#000000", Flags = result
        };
    }
    public Rgb? IdleRgb() => Idle switch
    {
        IdleMode.KeepLast => null,
        IdleMode.Custom => (Rgb.TryParse(IdleColour, out var rgb) ? rgb : Rgb.Off).Scale(Brightness),
        _ => Rgb.Off
    };
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };
    public static AppSettings Load(string path, Action<string> warn)
    {
        if (!File.Exists(path)) return new();
        try
        {
            var config = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new();
            if (config.SchemaVersion > 1) throw new InvalidDataException("Settings are from a newer app version.");
            return config.Validate();
        }
        catch (Exception ex) { warn($"Could not load settings: {ex.Message}. Using defaults."); return new(); }
    }
    public static void Save(string path, AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings.Validate(), Options));
        File.Move(temp, path, overwrite: true);
    }
}


