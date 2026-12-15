// OpenAI Codex generated the initial implementation of the Statistics window.
using SDRSharp.Common;
using SDRSharp.FT8Decoder.Log;
using System.Globalization;

namespace SDRSharp.FT8Decoder.Statistics;

internal sealed class StatisticsWindow : Form
{
    private enum View { Distance, Snr, Logs, Query }
    private const int PageSize = 250;
    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";
    private readonly Palette _colors;
    private readonly string _folder;
    private readonly Timeline _timeline;
    private readonly Histogram _chart;
    private readonly Label _activity, _summary, _utc, _through, _hint, _status, _paging;
    private readonly Button[] _presets, _tabs, _examples;
    private readonly Button _refresh, _apply, _search, _clear, _prev, _next;
    private readonly Button _bins, _fields;
    private readonly ContextMenuStrip _widths = new();
    private readonly int[] _binSizes = [0, 0];
    private readonly TextBox _start, _end, _input;
    private readonly DataGridView _grid = new();
    private readonly ToolTip _tips = new();
    private readonly int[] _minutes = [5, 15, 60, 360, 1440, 0];
    private readonly Font _heading;
    private Archive _archive = new();
    private TimeRange _range;
    private View _view;
    private int _preset = 5;
    private int _page;
    private LogEntry[] _shown = [];
    private List<int>? _matches;
    private string _expression = "";
    private CancellationTokenSource? _loading, _rendering;
    private bool _ready;
    private int U(int n) => (int)Math.Round(n * Font.Height / 15.0);

    public StatisticsWindow(ISharpControl host, string folder)
    {
        _folder = folder;
        _colors = new(host.ThemeIsDark, host.ThemePanelColor, host.ThemeForeColor, host.ThemeEditorColor);
        Text = "FT8 Decoder   ·   Statistics";
        ForeColor = _colors.Text;
        BackColor = _colors.Canvas;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None;
        MinimumSize = new(U(747), U(553));
        ClientSize = new(U(1050), U(633));
        KeyPreview = true;
        _heading = new Font(Font, FontStyle.Bold);
        SuspendLayout();

        _activity = Caption("Reception activity", true);
        _timeline = new(_colors);
        _timeline.Changed += (range, done) =>
        {
            Preview(range);
            if (done) SelectRange(range, range == _archive.Bounds ? _minutes.Length - 1 : -1);
        };
        _presets = new[] { "5 min", "15 min", "1 h", "6 h", "24 h", "All" }
            .Select((s, i) => MakeButton(s, () => Preset(i))).ToArray();
        _refresh = MakeButton("Refresh", Reload);
        _tips.SetToolTip(_refresh, "Read new receptions from disk (F5). Presets end at the newest recorded slot.");
        _start = Input("First UTC slot");
        _end = Input("Last UTC slot");
        foreach (var box in new[] { _start, _end })
        {
            _tips.SetToolTip(box, "UTC, yyyy-MM-dd HH:mm:ss. Use ↑ or ↓ for one slot. Press Enter to apply.");
            box.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplyTimes(); }
                if (e.KeyCode is Keys.Up or Keys.Down && ParseTime(box.Text, out var t))
                {
                    var ticks = t.Ticks + (e.KeyCode == Keys.Up ? 1 : -1) * TimeRange.Slot.Ticks;
                    if (ticks >= 0 && ticks <= DateTime.MaxValue.Ticks)
                        box.Text = Stamp(new DateTime(ticks, DateTimeKind.Utc));
                    e.SuppressKeyPress = true;
                }
            };
        }
        _utc = Caption("UTC");
        _through = Caption("to");
        _summary = Caption("");
        _summary.TextAlign = ContentAlignment.MiddleRight;
        _apply = MakeButton("Apply", ApplyTimes);
        _tabs = new[] { "Distance", "SNR", "Log entries", "Query" }
            .Select((name, i) => MakeButton(name, () => Tab((View)i))).ToArray();
        _chart = new(_colors);
        _chart.Inspect += RunQuery;
        _bins = MakeButton("Bins · Auto", ChooseBinSize);

        _input = Input("Search saved receptions");
        _input.PlaceholderText = "Callsign, message or filters such as type:CALL km>=1500 snr<=-10";
        _input.MaxLength = 500;
        _input.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; RunQuery(_input.Text); }
        };
        _search = MakeButton("Run query", () => RunQuery(_input.Text));
        _clear = MakeButton("Clear", () => RunQuery(""));
        _fields = MakeButton("Query help", () => MessageBox.Show(this,
            "Search raw messages by callsign or text. Put phrases in double quotes. " +
            "Use spaces to combine conditions. All conditions must match.\n\n" +
            "Text fields    from, to, target, msg, type, grid, source, report\n" +
            "Use : for contains, = for exact match or != to exclude.\n" +
            "Types include CALL, RESP, RESP_LOC, RESP_SNR, RESP_CONTEST, END, FOX and UNKW.\n" +
            "Use target=DX for directed CQs. The to field matches either recipient of a FOX message.\n\n" +
            "Numbers    snr (dB), if (dBFS), km, dt (seconds), freq, local, dial (kHz)\n" +
            "Use =, !=, <, <=, > or >= with no spaces around the operator.\n\n" +
            "type:CALL km>=1500 snr<=-10\nfrom=DO9MKN grid:JO\n" +
            "dial=3573 source:cache\nmine:true\nkm:unknown",
            "Query saved FT8 messages", MessageBoxButtons.OK, MessageBoxIcon.Information));
        _examples = new[] { "type:CALL", "snr<=-15", "km>=3000", "mine:true", "km:unknown" }
            .Select(s => MakeButton(s, () => RunQuery(s))).ToArray();
        _hint = Caption("");
        _prev = MakeButton("Previous", () => { if (_page > 0) { _page--; Render(); } });
        _next = MakeButton("Next", () => { _page++; Render(); });
        _paging = Caption("");
        _paging.TextAlign = ContentAlignment.MiddleRight;
        _status = Caption("Reading saved logs…");
        _tips.SetToolTip(_status, folder);
        SetupGrid();
        Controls.AddRange([_timeline, _chart, _grid]);
        _ready = true;
        ResumeLayout(false);
        Resize += (_, _) => Arrange();
        Shown += (_, _) => Reload();
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F5) { e.SuppressKeyPress = true; Reload(); }
            if (e.Control && e.KeyCode == Keys.F) { e.SuppressKeyPress = true; Tab(View.Query); }
        };
        Arrange();
        UpdateTabs();
    }

    private Button MakeButton(string text, Action action)
    {
        var b = new Button
        {
            FlatStyle = FlatStyle.Flat, Text = text, BackColor = _colors.Field,
            ForeColor = _colors.Text, UseMnemonic = false, Margin = Padding.Empty
        };
        b.FlatAppearance.BorderColor = _colors.Line;
        b.FlatAppearance.MouseOverBackColor = _colors.Active;
        b.Click += (_, _) => action();
        Controls.Add(b);
        return b;
    }

    private Label Caption(string text, bool heading = false)
    {
        var l = new Label
        {
            Text = text, Font = heading ? _heading : Font, ForeColor = heading ? _colors.Text : _colors.Muted,
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false
        };
        Controls.Add(l);
        return l;
    }

    private TextBox Input(string name)
    {
        var box = new TextBox
        {
            AccessibleName = name, BackColor = _colors.Field, ForeColor = _colors.Text, BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(box);
        return box;
    }

    private void Arrange()
    {
        if (!_ready) return;
        int pad = U(15), w = ClientSize.Width - pad * 2, right = pad + w;
        int y = U(11), h = U(27), gap = U(6), x = right - U(80);
        _refresh.SetBounds(x, y, U(80), h);
        x -= U(6);
        for (int i = _presets.Length - 1; i >= 0; i--)
        {
            int width = U(i < 2 ? 56 : 46);
            x -= width + U(3);
            _presets[i].SetBounds(x, y, width, h);
        }
        _activity.SetBounds(pad, y, x - pad - gap, h);
        y += h + U(7);
        int height = Math.Clamp(ClientSize.Height / 6, U(73), U(124));
        _timeline.SetBounds(pad, y, w, height);
        y += height + U(6);
        int shift = (h - _start.PreferredHeight) / 2;
        _utc.SetBounds(pad, y, U(33), h);
        _start.SetBounds(pad + U(34), y + shift, U(148), _start.PreferredHeight);
        _through.SetBounds(pad + U(190), y, U(20), h);
        _end.SetBounds(pad + U(210), y + shift, U(148), _end.PreferredHeight);
        _apply.SetBounds(pad + U(366), y, U(58), h);
        _summary.SetBounds(pad + U(433), y, w - U(433), h);
        y += h + U(13);
        x = pad;
        foreach (var b in _tabs)
        {
            int width = U(b == _tabs[2] ? 104 : 88);
            b.SetBounds(x, y, width, U(30));
            x += width + U(4);
        }
        bool query = _view == View.Query, table = _view >= View.Logs;
        _bins.Visible = !table;
        _bins.SetBounds(right - U(120), y, U(120), U(30));
        _hint.SetBounds(x + gap, y, right - x - gap - (table ? 0 : U(130)), U(30));
        _hint.TextAlign = ContentAlignment.MiddleRight;
        y += U(35);

        _input.Visible = _search.Visible = _clear.Visible = _fields.Visible = query;
        foreach (var b in _examples) b.Visible = query;
        _grid.Visible = _prev.Visible = _next.Visible = _paging.Visible = table;
        _chart.Visible = !table;
        if (query)
        {
            _input.SetBounds(pad, y + shift, w - U(167), _input.PreferredHeight);
            _search.SetBounds(right - U(160), y, U(92), h);
            _clear.SetBounds(right - U(62), y, U(62), h);
            y += h + U(5);
            _fields.SetBounds(right - U(92), y, U(92), U(24));
            x = pad;
            foreach (var b in _examples)
            {
                b.SetBounds(x, y, U(102), U(24));
                x += U(107);
            }
            y += U(32);
        }

        int foot = ClientSize.Height - h - U(8);
        _prev.SetBounds(right - U(151), foot, U(81), h);
        _next.SetBounds(right - U(64), foot, U(64), h);
        _paging.SetBounds(right - U(349), foot, U(186), h);
        _status.SetBounds(pad, foot, w - (table ? U(350) : 0), h);
        _chart.SetBounds(pad, y, w, Math.Max(1, foot - y - U(5)));
        _grid.Bounds = _chart.Bounds;
    }

    private void SetupGrid()
    {
        _grid.BorderStyle = BorderStyle.None;
        _grid.BackgroundColor = BackColor;
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersDefaultCellStyle.BackColor = _colors.Field;
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = ForeColor;
        _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = _colors.Field;
        _grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = ForeColor;
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        _grid.ColumnHeadersHeight = U(27);
        _grid.DefaultCellStyle.BackColor = BackColor;
        _grid.DefaultCellStyle.ForeColor = ForeColor;
        _grid.DefaultCellStyle.SelectionBackColor = _colors.Active;
        _grid.DefaultCellStyle.SelectionForeColor = ForeColor;
        _grid.DefaultCellStyle.Padding = new Padding(U(3), 0, U(3), 0);
        _grid.RowTemplate.Height = U(23);
        _grid.GridColor = _colors.Line;
        _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.AllowUserToAddRows = _grid.AllowUserToDeleteRows = _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.VirtualMode = _grid.ReadOnly = true;
        _grid.ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText;
        foreach (var (header, width) in new (string, int)[] { ("Time (UTC)", 142), ("Type", 58), ("Message", 185),
            ("QTH", 63), ("km", 60), ("SNR dB", 64), ("IF dBFS", 67), ("Δt s", 56), ("RF kHz", 86), ("Local kHz", 78) })
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = header, Width = U(width), MinimumWidth = U(width),
                AutoSizeMode = header == "Message" ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.None,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
        for (int i = 4; i < _grid.Columns.Count; i++)
            _grid.Columns[i].DefaultCellStyle.Alignment = _grid.Columns[i].HeaderCell.Style.Alignment =
                DataGridViewContentAlignment.MiddleRight;
        _grid.CellValueNeeded += (_, e) =>
        {
            if ((uint)e.RowIndex >= _shown.Length) return;
            var row = _shown[e.RowIndex];
            e.Value = e.ColumnIndex switch
            {
                0 => Stamp(row.Utc), 1 => row.Parsed.Label, 2 => row.Text, 3 => row.GridLabel, 4 => row.DistanceKm?.ToString() ?? "—",
                5 => row.SnrDb.ToString("F1"), 6 => row.LevelDbfs.ToString("F1"),
                7 => row.TimeShift, 8 => row.FrequencyKhz.ToString("F3"), 9 => row.LocalKhz.ToString("F3"), _ => ""
            };
        };
        _grid.CellFormatting += (_, e) =>
        {
            if ((uint)e.RowIndex < _shown.Length && _shown[e.RowIndex].Mine && e.CellStyle != null)
            {
                e.CellStyle.BackColor = Color.FromArgb(255, 222, 130);
                e.CellStyle.ForeColor = Color.Black;
            }
        };
        _grid.CellDoubleClick += (_, e) => ShowDetails(e.RowIndex);
        _grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ShowDetails(_grid.CurrentCell?.RowIndex ?? -1); }
        };
    }

    private void ShowDetails(int i)
    {
        if ((uint)i >= _shown.Length) return;
        using var dialog = new ReceptionDialog(_shown[i], _colors.Field, ForeColor);
        dialog.ShowDialog(this);
    }

    private void ChooseBinSize()
    {
        while (_widths.Items.Count > 0) _widths.Items[0].Dispose();
        bool distance = _view == View.Distance;
        foreach (int width in distance ? new[] { 0, 100, 250, 500, 1000, 2000 } : new[] { 0, 1, 2, 5, 10 })
        {
            string label = width == 0 ? "Automatic" : $"{width} " + (distance ? "km" : "dB");
            var item = new ToolStripMenuItem(label) { Checked = _binSizes[(int)_view] == width };
            item.Click += (_, _) =>
            {
                _binSizes[(int)_view] = width;
                UpdateTabs();
                Render();
            };
            _widths.Items.Add(item);
        }
        _widths.Show(_bins, new Point(0, _bins.Height));
    }

    private void UpdateTabs()
    {
        void Style(Button b, bool chosen)
        {
            b.BackColor = chosen ? _colors.Active : _colors.Field;
            b.ForeColor = chosen ? _colors.Accent : ForeColor;
            b.FlatAppearance.BorderColor = chosen ? _colors.Accent : _colors.Line;
        }
        for (int i = 0; i < _tabs.Length; i++) Style(_tabs[i], i == (int)_view);
        for (int i = 0; i < _presets.Length; i++) Style(_presets[i], i == _preset);
        if (_view is View.Distance or View.Snr)
        {
            int width = _binSizes[(int)_view];
            _bins.Text = width == 0 ? "Bins · Auto  ▾" :
                $"Bins · {width} {(_view == View.Distance ? "km" : "dB")}  ▾";
        }
        _hint.Text = _view switch
        {
            View.Query => "Combine filters with spaces   ·   Enter to run",
            View.Logs => "Newest first   ·   Double-click for details",
            _ => "Drag to select a range"
        };
    }

    private static string Stamp(DateTime t) => t.ToString(TimeFormat, CultureInfo.InvariantCulture);
    private static bool ParseTime(string s, out DateTime result) =>
        DateTime.TryParseExact(s.Trim(), TimeFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out result);

    private void ApplyTimes()
    {
        if (_archive.Rows.Count == 0) return;
        if (!ParseTime(_start.Text, out var a) || !ParseTime(_end.Text, out var b) || a > b)
        {
            Status("Check the UTC range. Use yyyy-MM-dd HH:mm:ss with the start first.", true);
            return;
        }
        var bounds = _archive.Bounds;
        // Round inward so a partially included slot is never counted twice.
        long slot = TimeRange.Slot.Ticks;
        a = a < bounds.Start ? bounds.Start : a;
        b = b > bounds.End ? bounds.End : b;
        if (a > b || (a.Ticks + slot - 1) / slot > b.Ticks / slot)
        {
            Status("The range is outside the log or contains no slot start.", true);
            return;
        }
        SelectRange(new(new((a.Ticks + slot - 1) / slot * slot, DateTimeKind.Utc),
            new(b.Ticks / slot * slot, DateTimeKind.Utc)), -1);
    }

    private void Preview(TimeRange range)
    {
        _start.Text = range == default ? "" : Stamp(range.Start);
        _end.Text = range == default ? "" : Stamp(range.End);
        _summary.Text = $"{_archive.Slice(range).Count:N0} of {_archive.Rows.Count:N0} decodes selected";
    }

    private void Preset(int i) => SelectRange(_archive.Bounds.Last(TimeSpan.FromMinutes(_minutes[i])), i);

    private void SelectRange(TimeRange range, int preset)
    {
        _range = range;
        _preset = preset;
        _matches = null;
        _page = 0;
        Preview(range);
        _timeline.SelectRange(range);
        UpdateTabs();
        Render();
    }

    private void Tab(View view)
    {
        _view = view;
        _page = 0;
        UpdateTabs();
        Arrange();
        if (view == View.Query) _input.Focus();
        Render();
    }

    private void RunQuery(string expression)
    {
        _expression = _input.Text = expression.Trim();
        _matches = null;
        Tab(View.Query);
        _input.SelectionStart = _input.TextLength;
    }

    private void Status(string text, bool error = false)
    {
        _status.ForeColor = error ? _colors.Error : _colors.Muted;
        _status.Text = text;
        _tips.SetToolTip(_status, text + Environment.NewLine + _folder);
    }

    private async void Reload()
    {
        if (_loading != null) return;
        _rendering?.Cancel();
        using var work = new CancellationTokenSource();
        _loading = work;
        _refresh.Enabled = false;
        Status("Reading saved logs…");
        try
        {
            var archive = await Task.Run(() => Archive.Load(_folder, work.Token));
            if (work.IsCancellationRequested) return;
            _archive = archive;
            _timeline.SetArchive(_archive);
            _activity.Text = $"Reception activity    ·    {_archive.Rows.Count:N0} decodes";
            _loading = null;
            var bounds = archive.Bounds;
            if (_preset >= 0) Preset(_preset);
            else if (_range.Start > bounds.End || _range.End < bounds.Start) Preset(_minutes.Length - 1);
            else SelectRange(new(_range.Start < bounds.Start ? bounds.Start : _range.Start,
                _range.End > bounds.End ? bounds.End : _range.End), -1);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!work.IsCancellationRequested) Status(ex.Message, true); }
        finally
        {
            _loading = null;
            if (!work.IsCancellationRequested) _refresh.Enabled = true;
        }
    }

    private async void Render()
    {
        if (_loading != null) return;
        _rendering?.Cancel();
        using var work = new CancellationTokenSource();
        _rendering = work;
        var token = work.Token;
        var view = _view;
        var range = _range;
        var archive = _archive;
        var skip = _page * PageSize;
        _prev.Enabled = _next.Enabled = false;
        _paging.Text = "";
        _grid.RowCount = 0;
        _shown = [];
        Status("Reading selection…");
        try
        {
            string note;
            if (view is View.Distance or View.Snr)
            {
                bool distance = view == View.Distance;
                _chart.ShowData(null, distance);
                int size = _binSizes[(int)view];
                var data = await Task.Run(() => Distribution.Create(archive, range, distance, token, size), token);
                if (token.IsCancellationRequested) return;
                _chart.ShowData(data, distance);
                note = distance ? "Distances use the sender’s grid at reception. Each decode counts once."
                    : "SNR measured by your receiver in a 2,500 Hz bandwidth. Each decode counts once.";
            }
            else
            {
                List<int>? matches = null;
                if (view == View.Query && _expression.Length > 0)
                {
                    var filter = LogQuery.Compile(_expression);
                    matches = _matches ?? await Task.Run(() => archive.Query(range, filter, token), token);
                    if (token.IsCancellationRequested) return;
                    _matches = matches;
                }
                var rows = await Task.Run(() => archive.Page(range, matches, skip, PageSize, token), token);
                if (token.IsCancellationRequested) return;
                _shown = rows;
                _grid.RowCount = rows.Length;
                _grid.ClearSelection();
                int count = matches?.Count ?? archive.Slice(range).Count;
                _paging.Text = count == 0 ? "0 results" : $"{skip + 1:N0}–{skip + rows.Length:N0} of {count:N0}";
                _prev.Enabled = skip > 0;
                _next.Enabled = skip + rows.Length < count;
                note = view == View.Logs ? "* Last heard grid   ·   Gold rows include your callsign" :
                    count == 0 ? "No matching messages in this interval." : $"{count:N0} matches   ·   Double-click a row for details";
            }
            if (archive.Rows.Count == 0) note = "No saved receptions yet. Use Refresh after a complete slot.";
            bool skipped = archive.SkippedFiles + archive.SkippedRows > 0;
            Status(skipped ? $"Skipped {archive.SkippedFiles} files and {archive.SkippedRows} invalid rows.   {note}" : note, skipped);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) Status(ex.Message, true); }
        finally { if (_rendering == work) _rendering = null; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _loading?.Cancel();
            _rendering?.Cancel();
            _tips.Dispose();
            _widths.Dispose();
            _heading.Dispose();
        }
        base.Dispose(disposing);
    }
}
