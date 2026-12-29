using RaceFlags.Core;
using System.ComponentModel;

namespace RaceFlags.App;

internal interface ILedOutput
{
    string Probe();
    void SetColour(string devicePath, Rgb colour);
}

internal sealed class HidLedOutput : ILedOutput
{
    public string Probe()
    {
        var all = Hid.List();
        var matching = all.Where(d => d.IsM18LedInterface).ToArray();
        if (matching.Length > 1) throw new InvalidOperationException("Multiple compatible M18 devices; disconnect extras before use.");
        if (matching.Length == 0)
        {
            var errors = string.Join("; ", all.Where(d => d.Error != null).Select(d => d.Error).Distinct());
            throw new InvalidOperationException(errors.Length == 0 ? "M18 not connected." : $"M18 interface unavailable: {errors}");
        }
        return matching[0].Path;
    }
    public void SetColour(string path, Rgb colour) => Hid.Send(path, M18Report.Create(colour));
}

internal sealed class DryRunLedOutput(Action<string> log) : ILedOutput
{
    public string Probe() => "dry-run";
    public void SetColour(string path, Rgb colour) => log($"DRY RUN: LED {colour.Hex}");
}

