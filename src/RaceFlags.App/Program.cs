using System.Diagnostics;
using System.Reflection;
using RaceFlags.Core;

namespace RaceFlags.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool dryRun = args.Contains("--dry-run", StringComparer.OrdinalIgnoreCase);
        bool tray = args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        int dataIndex = Array.FindIndex(args, a => a.Equals("--data-dir", StringComparison.OrdinalIgnoreCase));
        if (dataIndex >= 0 && (dataIndex + 1 == args.Length || string.IsNullOrWhiteSpace(args[dataIndex + 1])))
        {
            MessageBox.Show("Specify a directory after --data-dir.", "M18 Race Flags");
            return;
        }
        if (dataIndex >= 0) AppLog.UseDataDirectory(args[dataIndex + 1]);
        else if (dryRun) AppLog.UseDataDirectory(Path.Combine(AppLog.DirectoryPath, "DryRun"));
        int ibtIndex = Array.FindIndex(args, a => a.Equals("--ibt", StringComparison.OrdinalIgnoreCase));
        string? ibt = ibtIndex >= 0 && ibtIndex + 1 < args.Length ? args[ibtIndex + 1] : null;
        if (ibtIndex >= 0 && (ibt is null || !File.Exists(ibt)))
        {
            MessageBox.Show("Specify an existing .ibt file after --ibt.", "M18 Race Flags", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        // Multiple processes must never compete for the single physical LED output.
        using var mutex = new Mutex(true, @"Local\M18RaceFlags", out var firstInstance);
        if (!firstInstance)
        {
            if (!tray) MessageBox.Show("M18 Race Flags is already running. Open it from the system tray.", "M18 Race Flags");
            return;
        }

        using var context = new TrayContext(dryRun, ibt, dataIndex >= 0);
        if (!tray) context.ShowSettings();
        try { Application.Run(context); }
        finally { mutex.ReleaseMutex(); }
    }
}

internal sealed class TrayContext : ApplicationContext
{
    private readonly AppLog log = new();
    private readonly CancellationTokenSource cancellation = new();
    private readonly BackgroundEngine engine;
    private readonly Task outputTask;
    private readonly Task telemetryTask;
    private readonly NotifyIcon tray;
    private readonly Icon appIcon;
    private readonly ToolStripMenuItem pause;
    private readonly ToolStripMenuItem connection;
    private readonly System.Windows.Forms.Timer timer;
    private readonly bool startupAvailable;
    private readonly bool dryRun;
    private SettingsForm? window;
    private bool stopping;

    public TrayContext(bool dryRun, string? ibt, bool customDataDirectory)
    {
        this.dryRun = dryRun;
        startupAvailable = !dryRun && ibt is null && !customDataDirectory;
        var settings = SettingsStore.Load(AppLog.SettingsPath, log.Write);
        if (startupAvailable)
        {
            try { settings = settings with { StartAtLogin = StartupRegistration.IsEnabled() }; }
            catch (Exception ex) { log.Write("Startup status: " + ex.Message); }
        }
        ILedOutput output = dryRun ? new DryRunLedOutput(log.Write) : new HidLedOutput();
        engine = new BackgroundEngine(output, log.Write, settings);
        var monitor = new TelemetryMonitor(engine, log.Write, ibt);
        outputTask = Task.Run(() => engine.RunAsync(cancellation.Token));
        telemetryTask = Task.Run(() => monitor.RunAsync(cancellation.Token));
        log.Write($"Application started ({(dryRun ? "dry-run" : "hardware")}{(ibt is null ? "" : ", IBT playback")}).");

        using var iconStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("M18RaceFlags.AppIcon");
        if (iconStream is null) appIcon = (Icon)SystemIcons.Application.Clone();
        else { using var loaded = new Icon(iconStream); appIcon = (Icon)loaded.Clone(); }
        var menu = new ContextMenuStrip();
        connection = new ToolStripMenuItem("Starting…") { Enabled = false };
        pause = new ToolStripMenuItem("Pause monitoring");
        pause.Click += (_, _) => engine.SetPaused(!engine.Status.Paused);
        menu.Items.Add(connection); menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings…", null, (_, _) => ShowSettings());
        menu.Items.Add(pause);
        menu.Items.Add("View logs", null, (_, _) => OpenLogs());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, async (_, _) => await StopAsync());
        tray = new NotifyIcon { Icon = appIcon, Text = "M18 Race Flags", Visible = true, ContextMenuStrip = menu };
        tray.DoubleClick += (_, _) => ShowSettings();
        timer = new System.Windows.Forms.Timer { Interval = 300 };
        timer.Tick += (_, _) => RefreshStatus();
        timer.Start();
    }

    public void ShowSettings()
    {
        if (stopping) return;
        if (window is null || window.IsDisposed)
        {
            window = new SettingsForm(engine, SaveSettings, startupAvailable, appIcon, dryRun);
            window.FormClosed += (_, _) => window = null;
            window.Show();
        }
        else { if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal; window.Activate(); }
    }

    private bool SaveSettings(AppSettings settings)
    {
        bool oldStartup = engine.Settings.StartAtLogin;
        bool changedStartup = startupAvailable && settings.StartAtLogin != oldStartup;
        try
        {
            if (changedStartup) StartupRegistration.SetEnabled(settings.StartAtLogin);
            SettingsStore.Save(AppLog.SettingsPath, settings);
            engine.SetSettings(settings); log.Write("Settings saved.");
            MessageBox.Show(window, "Settings saved and applied.", "M18 Race Flags");
            return true;
        }
        catch (Exception ex)
        {
            if (changedStartup)
            {
                try { StartupRegistration.SetEnabled(oldStartup); } catch (Exception rollback) { log.Write("Startup rollback: " + rollback.Message); }
            }
            log.Write("Settings save failed: " + ex.Message);
            MessageBox.Show(window, ex.Message, "Could not save settings", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }
    private void RefreshStatus()
    {
        var s = engine.Status;
        connection.Text = s.Paused ? "Paused" : !s.SimulatorConnected ? "Waiting for iRacing" : !s.FreshTelemetry ? "Waiting for telemetry" : s.Flag?.ToString() ?? "Connected — no active flag";
        if (!s.DeviceConnected) connection.Text += " | No M18";
        if (dryRun) connection.Text = "Dry run | " + connection.Text;
        tray.Text = ("M18 Race Flags — " + connection.Text)[..Math.Min(63, ("M18 Race Flags — " + connection.Text).Length)];
        pause.Text = s.Paused ? "Resume monitoring" : "Pause monitoring";
        window?.RefreshStatus();
    }
    private void OpenLogs()
    {
        try
        {
            Directory.CreateDirectory(AppLog.DirectoryPath);
            Process.Start(new ProcessStartInfo(File.Exists(AppLog.PathName) ? AppLog.PathName : AppLog.DirectoryPath) { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(window, ex.Message, "Could not open logs"); }
    }
    private async Task StopAsync()
    {
        if (stopping) return;
        stopping = true;
        timer.Stop(); tray.Visible = false; window?.Close();
        cancellation.Cancel();
        try { await Task.WhenAll(outputTask, telemetryTask).WaitAsync(TimeSpan.FromSeconds(4)); }
        catch (Exception ex) { log.Write("Shutdown: " + ex.Message); }
        log.Write("Application exited.");
        ExitThread();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            cancellation.Cancel();
            timer.Dispose();
            tray.Visible = false; tray.ContextMenuStrip?.Dispose(); tray.Dispose(); appIcon.Dispose();
            window?.Dispose(); cancellation.Dispose();
        }
        base.Dispose(disposing);
    }
}


