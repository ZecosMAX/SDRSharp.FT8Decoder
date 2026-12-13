using SDRSharp.Common;
using SDRSharp.FT8Decoder.Log;

namespace SDRSharp.FT8Decoder;

internal sealed class LogWindow : Form
{
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, RowHeadersVisible = false,
        AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText,
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
        BorderStyle = BorderStyle.None, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
    };

    internal LogWindow(ISharpControl control, IEnumerable<LogEntry> recent)
    {
        Text = "FT8 Decoder   ·   Reception log";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1190, 560);
        MinimumSize = new Size(550, 240);
        ForeColor = control.ThemeForeColor;
        BackColor = control.ThemePanelColor;
        _grid.BackgroundColor = control.ThemeEditorColor;
        _grid.DefaultCellStyle.BackColor = control.ThemeEditorColor;
        _grid.DefaultCellStyle.ForeColor = ForeColor;
        _grid.GridColor = control.ThemePanelColor;
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersDefaultCellStyle.BackColor = control.ThemePanelColor;
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = ForeColor;
        _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = control.ThemePanelColor;
        _grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = ForeColor;
        _grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(3, 5, 3, 5);
        _grid.DefaultCellStyle.Padding = new Padding(3, 0, 3, 0);
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        _grid.RowTemplate.Height = Font.Height + 11;
        void Column(string name, int minWidth)
        {
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = name, MinimumWidth = minWidth, FillWeight = minWidth,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
        }
        Column("Time (UTC)", 136);
        Column("Δt (s)", 62);
        Column("Type", 55);
        Column("Message", 210);
        Column("Frequency (kHz)", 96);
        Column("Local Frequency (kHz)", 110);
        Column("QTH", 58);
        Column("Distance (km)", 76);
        Column("SNR (dB)", 68);
        Column("IF (dBFS)", 74);
        foreach (int i in new[] { 1, 4, 5, 7, 8, 9 })
        {
            _grid.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            _grid.Columns[i].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
        }
        Controls.Add(_grid);
        Controls.Add(new TextBox
        {
            ReadOnly = true, BorderStyle = BorderStyle.None, Dock = DockStyle.Bottom, AutoSize = false, Height = Font.Height + 7,
            BackColor = BackColor, ForeColor = ForeColor, Text = "  CSV logs    " + Storage.DefaultFolder
        });
        Controls.Add(new Label
        {
            Dock = DockStyle.Top, Height = Font.Height + 16, TextAlign = ContentAlignment.MiddleLeft,
            Text = "  Latest 1,000 messages      •      Gold rows include your callsign      •      * Last heard grid      •      Double-click for details"
        });
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || _grid.Rows[e.RowIndex].Tag is not LogEntry row) return;
            using var dialog = new ReceptionDialog(row, _grid.BackgroundColor, ForeColor);
            dialog.ShowDialog(this);
        };
        Append(recent);
        Shown += (_, _) => _grid.ClearSelection();
    }

    internal void Reload(IEnumerable<LogEntry> rows)
    {
        _grid.Rows.Clear();
        Append(rows);
    }

    internal void Append(IEnumerable<LogEntry> rows)
    {
        foreach (var r in rows.Reverse())
        {
            _grid.Rows.Insert(0, r.Utc.ToString("yyyy-MM-dd HH:mm:ss"), r.TimeShift, r.Parsed.Label,
                r.Text, r.FrequencyKhz.ToString("F3"), r.LocalKhz.ToString("F3"), r.GridLabel, r.DistanceKm?.ToString() ?? "—",
                r.SnrDb.ToString("F1"), r.LevelDbfs.ToString("F1"));
            _grid.Rows[0].Tag = r;
            if (r.Mine)
            {
                var style = _grid.Rows[0].DefaultCellStyle;
                style.BackColor = Color.FromArgb(255, 222, 130);
                style.ForeColor = Color.FromArgb(46, 34, 3);
                style.SelectionBackColor = Color.Gold;
                style.SelectionForeColor = Color.Black;
            }
            if (_grid.Rows.Count > 1000) _grid.Rows.RemoveAt(1000);
        }
        _grid.ClearSelection();
    }
}
