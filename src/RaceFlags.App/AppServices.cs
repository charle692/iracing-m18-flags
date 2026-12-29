using Microsoft.Win32;
using System.Diagnostics;
using RaceFlags.Core;

namespace RaceFlags.App;

internal sealed class AppLog
{
    public static string DirectoryPath { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "M18RaceFlags");
    public static string PathName => Path.Combine(DirectoryPath, "app.log");
    public static string SettingsPath => Path.Combine(DirectoryPath, "settings.json");
    public static void UseDataDirectory(string path) => DirectoryPath = Path.GetFullPath(path);
    private readonly object gate = new();

    public void Write(string message)
    {
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                if (File.Exists(PathName) && new FileInfo(PathName).Length > 1024 * 1024)
                    File.Move(PathName, PathName + ".old", true);
                File.AppendAllText(PathName, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] {message}{Environment.NewLine}");
            }
            catch { Debug.WriteLine(message); }
        }
    }
}

internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "M18RaceFlags";
    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string;
    }
    public static void SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            using var existing = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            existing?.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot identify the application executable.");
        if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Run the built M18RaceFlags.exe to enable startup.");
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        key.SetValue(ValueName, $"\"{exe}\" --tray", RegistryValueKind.String);
    }
}


