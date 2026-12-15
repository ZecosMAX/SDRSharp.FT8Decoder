using SDRSharp.FT8Decoder.Log;
using System.Globalization;

namespace SDRSharp.FT8Decoder;

internal sealed class ReceptionList : DataGridView
{
    private readonly List<LogEntry> _entries = new();
    public IEnumerable<LogEntry> Entries => _entries;
    private readonly Color _base, _muted, _distance, _selected, _call, _reply, _end;
    private readonly Font _bold;
    private readonly CultureInfo _format = CultureInfo.InvariantCulture;
    private const TextFormatFlags TextFlags = TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis |
        TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;

    internal ReceptionList(bool dark, Color background, Color foreground, Font font)
    {
        DoubleBuffered = true;
        Font = font;
        _bold = new Font(font, FontStyle.Bold);
        _base = background;
        _muted = dark ? Color.FromArgb(188, 198, 208) : Color.FromArgb(69, 83, 98);
        _distance = dark ? Color.FromArgb(144, 217, 240) : Color.FromArgb(12, 81, 114);
        _selected = dark ? Color.FromArgb(47, 69, 89) : Color.FromArgb(217, 234, 250);
        _call = dark ? Color.FromArgb(125, 222, 174) : Color.FromArgb(7, 103, 63);
        _reply = dark ? Color.FromArgb(152, 200, 255) : Color.FromArgb(25, 82, 155);
        _end = dark ? Color.FromArgb(216, 184, 255) : Color.FromArgb(108, 61, 143);

        Dock = DockStyle.Fill;
        BorderStyle = BorderStyle.None;
        BackgroundColor = background;
        ForeColor = foreground;
        DefaultCellStyle.BackColor = background;
        DefaultCellStyle.ForeColor = foreground;
        DefaultCellStyle.SelectionBackColor = _selected;
        DefaultCellStyle.SelectionForeColor = foreground;
        ColumnHeadersVisible = RowHeadersVisible = false;
        CellBorderStyle = DataGridViewCellBorderStyle.None;
        AllowUserToAddRows = AllowUserToDeleteRows = AllowUserToResizeRows = AllowUserToResizeColumns = false;
        ReadOnly = true;
        MultiSelect = false;
        VirtualMode = true;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        ScrollBars = ScrollBars.Vertical;
        RowTemplate.Height = font.Height * 2 + Scale(7);
        Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Reception", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            SortMode = DataGridViewColumnSortMode.NotSortable, MinimumWidth = 40
        });
        Columns.Add(new DataGridViewButtonColumn
        {
            Name = "Details", Text = "•••", UseColumnTextForButtonValue = true, Width = Scale(37),
            FlatStyle = FlatStyle.Flat, ToolTipText = "Show full reception and raw message",
            DefaultCellStyle = new DataGridViewCellStyle { Padding = new Padding(3, 5, 3, 5), ForeColor = _muted }
        });
        CellValueNeeded += (_, e) =>
        {
            if (e.ColumnIndex == 0 && (uint)e.RowIndex < _entries.Count)
                e.Value = _entries[e.RowIndex].Text;
        };
        CellPainting += PaintEntry;
        CellContentClick += (_, e) => { if (e.ColumnIndex == 1) Details(e.RowIndex); };
        CellDoubleClick += (_, e) => { if (e.ColumnIndex == 0) Details(e.RowIndex); };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Details(CurrentCell?.RowIndex ?? -1); }
        };
        SizeChanged += (_, _) => Invalidate();
        AccessibleName = "FT8 receptions";
    }

    private int Scale(int pixels) => (int)Math.Round(pixels * Font.Height / 15.0);

    private void Details(int index)
    {
        if ((uint)index >= _entries.Count) return;
        using var dialog = new ReceptionDialog(_entries[index], _base, ForeColor);
        dialog.ShowDialog(FindForm());
    }

    public void Append(LogEntry[] rows)
    {
        if (rows.Length == 0) return;
        int previous = FirstDisplayedScrollingRowIndex;
        _entries.InsertRange(0, rows);
        if (_entries.Count > 1000) _entries.RemoveRange(1000, _entries.Count - 1000);
        RowCount = _entries.Count;
        ClearSelection();
        if (previous > 0) FirstDisplayedScrollingRowIndex = Math.Min(RowCount - 1, previous + rows.Length);
        Invalidate();
    }

    public void ApplyStation(Station station)
    {
        for (int i = 0; i < _entries.Count; i++) _entries[i] = _entries[i].ForStation(station);
        Invalidate();
    }

    private void PaintEntry(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.ColumnIndex != 0 || (uint)e.RowIndex >= _entries.Count || e.Graphics == null) return;
        e.Handled = true;
        var g = e.Graphics;
        var r = _entries[e.RowIndex];
        var bounds = e.CellBounds;
        var bg = r.Mine ? Color.FromArgb(255, 222, 130) :
            e.State.HasFlag(DataGridViewElementStates.Selected) ? _selected : _base;
        var fg = r.Mine ? Color.FromArgb(42, 30, 2) : ForeColor;
        var muted = r.Mine ? Color.FromArgb(84, 55, 10) : _muted;
        using var brush = new SolidBrush(bg);
        g.FillRectangle(brush, bounds);
        using var separator = new Pen(Color.FromArgb(48, fg));
        g.DrawLine(separator, bounds.Left, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1);

        int gap = Scale(bounds.Width < Scale(280) ? 3 : 7);
        int left = bounds.Left + gap, width = bounds.Width - 2 * gap;
        int h = (bounds.Height - 3) / 2;
        int Measure(string s, Font font) => TextRenderer.MeasureText(g, s, font, Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        void Draw(int x, int line, int w, string text, Font font, Color ink)
        {
            if (w > 0) TextRenderer.DrawText(g, text, font, new Rectangle(x, bounds.Y + 1 + line * h, w, h), ink, TextFlags);
        }

        string utc = r.Utc.ToString("HH:mm:ss", _format);
        string dt = r.TimeShift + "s";
        string rf = r.FrequencyKhz.ToString("F3", _format);
        string offset = r.LocalKhz.ToString("F3", _format);
        string snr = r.SnrDb.ToString("F1", _format);
        string level = r.LevelDbfs.ToString("F1", _format);
        string date = r.Utc.ToString("yyyy-MM-dd", _format);
        string[] variants =
        [
            $"{date}  {utc} UTC    Δt {dt}    SNR {snr} dB    IF {level} dBFS    {rf} kHz    +{offset} kHz",
            $"{date}  {utc}Z   Δt {dt}   SNR {snr}   IF {level}   {rf} kHz   +{offset}",
            $"{utc}Z   Δt {dt}   SNR {snr}   IF {level}   {rf} kHz",
            $"{utc}   {dt}   {snr} dB   {level} dBFS   {rf}",
            $"{utc}  {dt}  {snr} dB  IF {level}  {rf}",
            $"{utc}  {dt}  {snr} dB  {rf}",
            $"{utc}  {dt}  {snr} dB"
        ];
        Draw(left, 0, width, variants.FirstOrDefault(v => Measure(v, Font) <= width) ?? variants[^1], Font, muted);

        Color accent = r.Mine ? fg : r.Parsed.Kind switch
        {
            MessageKind.CALL => _call,
            MessageKind.RESP or MessageKind.RESP_SNR or MessageKind.RESP_LOC or
                MessageKind.RESP_CONTEST or MessageKind.DXPEDITION => _reply,
            MessageKind.RESP_END => _end,
            _ => muted
        };
        int badge = Measure("UNKW", _bold) + gap;
        Draw(left, 1, badge, r.Parsed.Label, _bold, accent);
        string distance = (r.Cached && r.DistanceKm != null ? "*" : "") + r.DistanceLabel;
        int km = Measure(distance, _bold);
        Draw(left + width - km, 1, km, distance, _bold, r.Mine || r.DistanceKm == null ? muted : _distance);
        int room = width - badge - km - gap;
        string info = r.Parsed.Summary(r.Text);
        if (r.Cached && r.Parsed.Kind != MessageKind.UNKW) info += "   ·   " + r.GridLabel;
        if (Measure(info, _bold) > room) info = r.Parsed.Summary(r.Text, compact: true);
        if (Measure(info, Font) > room && r.Parsed.Sender is string senderCall &&
            room < Measure(senderCall + "→…", Font)) info = senderCall;
        Draw(left + badge, 1, room, info, Measure(info, _bold) > room ? Font : _bold, fg);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _bold.Dispose();
        base.Dispose(disposing);
    }
}
