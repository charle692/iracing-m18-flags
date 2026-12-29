using RaceFlags.Core;
using System.Drawing;

namespace RaceFlags.App;

internal sealed class SettingsForm : Form
{
    private readonly BackgroundEngine engine;
    private readonly Func<AppSettings, bool> save;
    private readonly bool startupAvailable;
    private readonly bool dryRun;
    private readonly Label status = new() { AutoSize = true };
    private readonly CheckBox startup = new() { Text = "Launch at Windows login", AutoSize = true };
    private readonly NumericUpDown brightness = new() { Minimum = 0, Maximum = 100, Increment = 5, Width = 70 };
    private readonly ComboBox idle = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 135 };
    private readonly Button idleColour = new() { Width = 90, Height = 28, FlatStyle = FlatStyle.Flat };
    private readonly Dictionary<RaceFlag, RuleRow> rows = new();
    private sealed record RuleRow(CheckBox Enabled, Button Colour, NumericUpDown Frequency, NumericUpDown Duration, ComboBox Finish, Button Test);

    public SettingsForm(BackgroundEngine engine, Func<AppSettings, bool> save, bool startupAvailable, Icon icon, bool dryRun)
    {
        this.engine = engine; this.save = save; this.startupAvailable = startupAvailable; this.dryRun = dryRun;
        Text = dryRun ? "M18 Race Flags — Settings (dry run)" : "M18 Race Flags — Settings";
        Icon = icon; StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(950, 568); MinimumSize = new Size(865, 615);
        BackColor = SystemColors.Window;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(18) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 65));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));

        var header = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        header.Controls.Add(new Label { Text = dryRun ? "M18 Race Flags — dry run" : "M18 Race Flags", AutoSize = true, Font = new Font("Segoe UI Semibold", 20) });
        header.Controls.Add(status);
        root.Controls.Add(header, 0, 0);

        var general = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, AutoScroll = true, Padding = new Padding(0, 8, 0, 8) };
        startup.Margin = new Padding(0, 8, 20, 0); startup.Enabled = startupAvailable;
        general.Controls.Add(startup);
        general.Controls.Add(Caption("Brightness %", 8)); general.Controls.Add(brightness);
        general.Controls.Add(Caption("Idle / disconnected", 8)); general.Controls.Add(idle);
        general.Controls.Add(idleColour);
        idle.Items.AddRange(new object[] { IdleMode.Off, IdleMode.KeepLast, IdleMode.Custom });
        idle.SelectedIndexChanged += (_, _) => idleColour.Enabled = idle.SelectedItem is IdleMode.Custom;
        idleColour.Click += (_, _) => ChooseColour(idleColour);
        root.Controls.Add(general, 0, 1);

        var info = new Label { Text = "Flag priority order • 2 Hz = 250 ms on / 250 ms off • 0 Hz = solid", Dock = DockStyle.Fill,
            ForeColor = SystemColors.GrayText, TextAlign = ContentAlignment.MiddleLeft };
        root.Controls.Add(info, 0, 2);

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 7, RowCount = 7, CellBorderStyle = TableLayoutPanelCellBorderStyle.Single, AutoScroll = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 113));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 109));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 111));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        for (int n = 0; n < 6; n++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 6));
        var headings = new[] { "Enabled", "Flag", "Colour", "Flash Hz", "Seconds", "After flash", "Preview" };
        for (int c = 0; c < headings.Length; c++)
        {
            var heading = new Label { Text = headings[c], Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI Semibold", 9), BackColor = SystemColors.Control };
            grid.Controls.Add(heading, c, 0);
        }
        int r = 1;
        foreach (var flag in Enum.GetValues<RaceFlag>())
        {
            var enabled = new CheckBox { Anchor = AnchorStyles.None, AutoSize = true };
            var name = new Label { Text = flag.ToString(), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0) };
            var colour = new Button { Anchor = AnchorStyles.None, Width = 96, Height = 30, FlatStyle = FlatStyle.Flat };
            var hz = new NumericUpDown { Minimum = 0, Maximum = 2, Increment = 0.25m, DecimalPlaces = 2, Width = 80, Anchor = AnchorStyles.None };
            var seconds = new NumericUpDown { Minimum = 0, Maximum = 60, Increment = 1, DecimalPlaces = 0, Width = 80, Anchor = AnchorStyles.None };
            var finish = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 88, Anchor = AnchorStyles.None };
            finish.Items.AddRange(new object[] { FinishMode.Hold, FinishMode.Off });
            var test = new Button { Text = "Test", AutoSize = true, Anchor = AnchorStyles.None };
            var row = new RuleRow(enabled, colour, hz, seconds, finish, test);
            rows.Add(flag, row);
            grid.Controls.Add(enabled, 0, r); grid.Controls.Add(name, 1, r); grid.Controls.Add(colour, 2, r);
            grid.Controls.Add(hz, 3, r); grid.Controls.Add(seconds, 4, r); grid.Controls.Add(finish, 5, r); grid.Controls.Add(test, 6, r);
            colour.Click += (_, _) => ChooseColour(colour);
            enabled.CheckedChanged += (_, _) => UpdateRow(row);
            hz.ValueChanged += (_, _) => UpdateRow(row);
            test.Click += (_, _) =>
            {
                if (!engine.RequestPreview(flag, ReadRule(row), (int)brightness.Value))
                    MessageBox.Show(this, "Preview is available only when iRacing is disconnected and monitoring is not paused.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                RefreshStatus();
            };
            r++;
        }
        root.Controls.Add(grid, 0, 3);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 9, 0, 0) };
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        var apply = new Button { Text = "Save settings", AutoSize = true, BackColor = Color.FromArgb(28, 105, 190), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        var reset = new Button { Text = "Restore defaults", AutoSize = true };
        close.Click += (_, _) => Close();
        apply.Click += (_, _) => { if (save(ReadSettings())) RefreshStatus(); };
        reset.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Restore the default flag and general settings? Save settings to apply.", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
                Populate(new AppSettings { StartAtLogin = startup.Checked });
        };
        footer.Controls.Add(close); footer.Controls.Add(apply); footer.Controls.Add(reset);
        root.Controls.Add(footer, 0, 4);
        Controls.Add(root);
        AcceptButton = apply; CancelButton = close;
        Populate(engine.Settings);
        RefreshStatus();
    }

    private static Label Caption(string text, int top) => new() { Text = text, AutoSize = true, Margin = new Padding(8, top, 4, 0) };
    private static void SetSwatch(Button control, string value)
    {
        if (!Rgb.TryParse(value, out var rgb)) rgb = Rgb.Off;
        control.Tag = rgb.Hex; control.Text = rgb.Hex; control.BackColor = Color.FromArgb(rgb.R, rgb.G, rgb.B);
        control.ForeColor = (0.2126 * rgb.R + 0.7152 * rgb.G + 0.0722 * rgb.B) > 145 ? Color.Black : Color.White;
        control.UseVisualStyleBackColor = false;
    }
    private void ChooseColour(Button button)
    {
        using var dialog = new ColorDialog { FullOpen = true, Color = button.BackColor };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            SetSwatch(button, new Rgb(dialog.Color.R, dialog.Color.G, dialog.Color.B).Hex);
    }
    private static void UpdateRow(RuleRow row)
    {
        row.Colour.Enabled = true; row.Frequency.Enabled = true;
        row.Duration.Enabled = row.Finish.Enabled = row.Frequency.Value > 0;
        // Test can preview a disabled rule before enabling it; no persistent changes.
    }
    private FlagRule ReadRule(RuleRow row) => new(row.Enabled.Checked, (string)row.Colour.Tag!, (double)row.Frequency.Value,
        (double)row.Duration.Value, (FinishMode)row.Finish.SelectedItem!);
    private AppSettings ReadSettings() => new AppSettings
    {
        StartAtLogin = startupAvailable ? startup.Checked : engine.Settings.StartAtLogin,
        Brightness = (int)brightness.Value, Idle = (IdleMode)idle.SelectedItem!, IdleColour = (string)idleColour.Tag!,
        Flags = rows.ToDictionary(item => item.Key, item => ReadRule(item.Value))
    }.Validate();
    private void Populate(AppSettings config)
    {
        config = config.Validate();
        startup.Checked = config.StartAtLogin; brightness.Value = config.Brightness; idle.SelectedItem = config.Idle;
        SetSwatch(idleColour, config.IdleColour); idleColour.Enabled = config.Idle == IdleMode.Custom;
        foreach (var (flag, row) in rows)
        {
            var rule = config.Flags[flag];
            row.Enabled.Checked = rule.Enabled; SetSwatch(row.Colour, rule.Colour);
            row.Frequency.Value = (decimal)rule.FlashHz; row.Duration.Value = (decimal)Math.Round(rule.FlashSeconds);
            row.Finish.SelectedItem = rule.Finish; UpdateRow(row);
        }
    }
    public void RefreshStatus()
    {
        var state = engine.Status;
        string simulator = state.SimulatorConnected ? (state.FreshTelemetry ? "iRacing connected" : "Waiting for fresh telemetry") : "Waiting for iRacing";
        status.Text = $"{simulator}  •  {(state.DeviceConnected ? (dryRun ? "Mock LED output available" : "M18 output available") : state.DeviceError ?? "Waiting for M18")}";
        if (state.Paused) status.Text += "  •  Paused";
        if (state.Flag is { } flag) status.Text += $"  •  {(state.Preview ? "Preview" : "Flag")}: {flag}";
        status.ForeColor = state.DeviceConnected ? Color.FromArgb(28, 107, 54) : SystemColors.GrayText;
        foreach (var row in rows.Values) row.Test.Enabled = !state.SimulatorConnected && !state.Paused && state.DeviceConnected;
    }
}


