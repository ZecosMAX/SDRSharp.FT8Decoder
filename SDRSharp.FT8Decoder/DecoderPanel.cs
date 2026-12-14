using SDRSharp.Common;
using SDRSharp.FT8Decoder.Log;
using SDRSharp.FT8Decoder.Statistics;
using SDRSharp.Radio;

namespace SDRSharp.FT8Decoder;

internal sealed class DecoderPanel : UserControl
{
    private readonly TextBox _call = new() { MaxLength = 11, CharacterCasing = CharacterCasing.Upper };
    private readonly TextBox _qth = new() { MaxLength = 8, CharacterCasing = CharacterCasing.Upper };
    private readonly Label _feedback = new() { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _status = new() { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _summary = new() { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly CheckBox _enable = new() { Text = "Decode FT8", Checked = true };
    private readonly Label _callLabel = new() { Text = "Call", TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _gridLabel = new() { Text = "QTH", TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button _show, _save, _statistics, _settings;
    private readonly ReceptionList _recent;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    private readonly ToolTip _tip = new();
    private readonly IfProcessor _processor;
    private readonly ISharpControl _control;
    private readonly Storage _storage;
    private readonly Action _updateReceiver;
    private LogWindow? _table;
    private StatisticsWindow? _analysis;
    private int _count;
    private Batch? _lastBatch;
    private volatile bool _listening = true;
    internal bool Listening => _listening;

    internal DecoderPanel(ISharpControl control, IfProcessor processor, Storage storage, Action updateReceiver)
    {
        _control = control;
        _processor = processor;
        _storage = storage;
        _updateReceiver = updateReceiver;
        SuspendLayout();
        Dock = DockStyle.Fill;
        Size = new Size(480, 430);
        MinimumSize = new Size(205, 132);
        ForeColor = control.ThemeForeColor;
        BackColor = control.ThemePanelColor;
        Color muted = control.ThemeIsDark ? Color.FromArgb(180, 193, 205) : Color.FromArgb(70, 86, 102);
        _summary.ForeColor = muted;
        _recent = new ReceptionList(control.ThemeIsDark, control.ThemeEditorColor, ForeColor, Font)
        {
            Dock = DockStyle.None
        };
        _enable.CheckedChanged += (_, _) => { _listening = _enable.Checked; UpdateView(); };
        _show = Button("Log table", (_, _) => ShowTable());
        _statistics = Button("Statistics", (_, _) => ShowStatistics());
        _settings = Button("Settings", (_, _) => ShowSettings());
        _save = Button("Save", (_, _) => Save());
        Controls.AddRange([_enable, _status, _show, _statistics, _settings, _callLabel, _call, _gridLabel, _qth, _save, _feedback, _summary, _recent]);
        _tip.SetToolTip(_statistics, "Analyze saved FT8 logs");
        _tip.SetToolTip(_settings, "Choose how many threads can decode a slot");
        foreach (var t in new[] { _call, _qth })
        {
            t.BackColor = control.ThemeEditorColor;
            t.ForeColor = ForeColor;
            t.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Save(); }
            };
            t.TextChanged += (_, _) => _save.Text = "Save";
        }
        _call.AccessibleName = "My callsign";
        _qth.AccessibleName = "My Maidenhead grid";
        _tip.SetToolTip(_qth, "Maidenhead grid with 4, 6 or 8 characters. Save to calculate distances.");
        _tip.SetToolTip(_call, "Highlight messages involving this callsign.");
        _tip.SetToolTip(_save, "Save station and update all visible distances");
        _summary.Text = "Waiting for a complete slot";
        Feedback(null);
        _tip.SetToolTip(_summary, "Daily CSV logs in " + Storage.DefaultFolder);
        _tip.SetToolTip(_recent, "Δt is relative to the normal +0.50 s start. * marks a cached grid. Enter opens details.");
        _call.Text = _processor.Station.Callsign;
        _qth.Text = _processor.Station.Qth;
        _timer.Tick += (_, _) => UpdateView();
        _timer.Start();
        ResumeLayout(true);
        Arrange();
        Resize += (_, _) => Arrange();
        FontChanged += (_, _) => Arrange();
    }

    private void Arrange()
    {
        int Unit(int n) => (int)Math.Round(n * Font.Height / 15.0);
        int margin = Unit(5), gap = Unit(6), w = ClientSize.Width - margin * 2;
        int line = Math.Max(_call.PreferredHeight + 4, Font.Height + Unit(10));
        bool wide = w >= Unit(610);
        bool narrow = w < Unit(486);
        int top = margin;
        bool compact = w < Unit(343);
        bool settingsBelow = w < Unit(270);
        _show.Text = compact ? "Log" : "Log table";
        _statistics.Text = compact ? "Stats" : "Statistics";
        int stats = Unit(compact ? 47 : 74);
        int log = Unit(compact ? 38 : 71);
        int settings = Unit(69);
        int show = log + gap + stats + (settingsBelow ? 0 : gap + settings);
        _enable.SetBounds(margin, top, Math.Max(1, Math.Min(w - show, Unit(102))), line);
        _show.SetBounds(margin + w - show, top, log, line);
        _statistics.SetBounds(_show.Right + gap, top, stats, line);
        if (!settingsBelow) _settings.SetBounds(margin + w - settings, top, settings, line);
        int x = wide ? margin + Unit(108) : margin;
        if (!wide) top += line + 3;
        int available = margin + w - x - (wide ? show + gap : 0);
        int save = Unit(54);
        bool showLabels = available >= Unit(255);
        int label = showLabels ? Unit(31) : 0;
        _callLabel.Visible = _gridLabel.Visible = showLabels;
        _call.PlaceholderText = showLabels ? "K1ABC" : "Call";
        _qth.PlaceholderText = showLabels ? "FN31PR" : "QTH";
        int input = Math.Max(30, (available - label * 2 - save - 3 * gap) / 2);
        _callLabel.SetBounds(x, top, label, line);
        x += label;
        _call.SetBounds(x, top + 2, input, _call.PreferredHeight);
        x += input + gap;
        _gridLabel.SetBounds(x, top, label, line);
        x += label;
        _qth.SetBounds(x, top + 2, input, _qth.PreferredHeight);
        _save.SetBounds(x + input + gap, top, save, line);
        top += line + 2;
        int h = Font.Height + 4;
        if (settingsBelow)
        {
            _status.SetBounds(margin, top, w - settings - gap, line);
            _settings.SetBounds(margin + w - settings, top, settings, line);
            top += line + 2;
        }
        else if (!wide && !narrow)
            _status.SetBounds(margin + Unit(106), margin, w - Unit(110) - show, line);
        else
        {
            _status.SetBounds(margin, top, narrow ? w : Unit(198), h);
            if (narrow) top += h;
        }
        int inset = wide ? Unit(200) : 0;
        _summary.SetBounds(margin + inset, top, w - inset, h);
        UpdateSummary();
        _feedback.Bounds = _summary.Bounds;
        top += h + 3;
        _recent.SetBounds(margin, top, w, Math.Max(1, ClientSize.Height - top - margin));
        _recent.Invalidate();
    }

    private Button Button(string label, EventHandler click)
    {
        var b = CreateButton(_control, label);
        b.Click += click;
        return b;
    }

    internal static Button CreateButton(ISharpControl control, string label)
    {
        var b = new Button
        {
            Text = label, FlatStyle = FlatStyle.Flat, BackColor = control.ThemeEditorColor, ForeColor = control.ThemeForeColor
        };
        b.FlatAppearance.BorderColor = control.ThemeIsDark ? Color.FromArgb(89, 99, 109) : Color.Silver;
        return b;
    }

    private void Feedback(string? error)
    {
        _summary.Visible = error == null;
        _feedback.Text = error ?? "";
        _feedback.Visible = error != null;
        _tip.SetToolTip(_feedback, error ?? "");
        _feedback.ForeColor = _control.ThemeIsDark ? Color.Salmon : Color.Firebrick;
    }

    private void Save()
    {
        if (!Station.TryCreate(_call.Text, _qth.Text, out var value, out string error))
        {
            Feedback(error);
            return;
        }
        value = value with { DecoderThreads = _processor.Station.DecoderThreads };
        if (!SaveSettings(value)) return;
        _call.Text = value.Callsign;
        _qth.Text = value.Qth;
        _recent.ApplyStation(value);
        _table?.Reload(_recent.Entries);
        _save.Text = "Saved";
    }

    private void ShowSettings()
    {
        var station = _processor.Station;
        using var dialog = new SettingsDialog(_control, station.DecoderThreads);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            SaveSettings(station with { DecoderThreads = dialog.DecoderThreads });
    }

    private bool SaveSettings(Station value)
    {
        try
        {
            _storage.Save(value);
            _processor.Station = value;
            Feedback(null);
            return true;
        }
        catch (Exception ex)
        {
            Feedback("Settings save failed. " + ex.Message);
            return false;
        }
    }

    private void UpdateSummary()
    {
        if (_lastBatch is not { } batch) return;
        _summary.Text = _summary.Width < Font.Height * 15
            ? $"{batch.Utc:HH:mm:ss}Z   ·   {batch.Rows.Length} new   ·   {_count} total"
            : $"{batch.Utc:HH:mm:ss} UTC   ·   {batch.Rows.Length} messages   ·   {_count} total";
    }

    private void UpdateView()
    {
        _updateReceiver();
        bool recent = DateTime.UtcNow.Ticks - _processor.LastSeen < 2 * TimeSpan.TicksPerSecond;
        _status.Text = !Listening ? "Decoder paused" : !_control.IsPlaying ? "Waiting for SDR#" :
            _control.DetectorType != DetectorType.USB ? "Waiting for USB mode" :
            !recent ? "Waiting for IF samples" : $"USB   ·   {_processor.Rate / 1000:0.##} kHz IF";
        while (_processor.Batches.TryDequeue(out var batch))
        {
            for (int i = 0; i < batch.Rows.Length; i++)
                batch.Rows[i] = batch.Rows[i].ForStation(_processor.Station);
            _recent.Append(batch.Rows);
            _count += batch.Rows.Length;
            _lastBatch = batch;
            UpdateSummary();
            if (batch.Error != null) Feedback(batch.Error);
            _table?.Append(batch.Rows);
        }
    }

    private void ShowStatistics()
    {
        if (_analysis == null)
        {
            _analysis = new StatisticsWindow(_control, _storage.Folder);
            _analysis.FormClosed += (_, _) => _analysis = null;
            _analysis.Show(FindForm());
        }
        else
        {
            if (_analysis.WindowState == FormWindowState.Minimized) _analysis.WindowState = FormWindowState.Normal;
            _analysis.Activate();
        }
    }

    private void ShowTable()
    {
        if (_table == null)
        {
            _table = new LogWindow(_control, _recent.Entries);
            _table.FormClosed += (_, _) => _table = null;
            _table.Show(FindForm());
        }
        else _table.Activate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _tip.Dispose();
            _table?.Dispose();
            _analysis?.Dispose();
        }
        base.Dispose(disposing);
    }
}
