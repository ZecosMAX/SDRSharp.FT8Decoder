// OpenAI Codex generated the initial timeline and range selection controls.
using SDRSharp.FT8Decoder.Log;
using System.Globalization;

namespace SDRSharp.FT8Decoder.Statistics;

internal sealed record Palette(bool Dark, Color Canvas, Color Text, Color Field)
{
    public Color Muted => Dark ? Color.FromArgb(172, 188, 201) : Color.FromArgb(71, 89, 107);
    public Color Line => Dark ? Color.FromArgb(65, 74, 83) : Color.FromArgb(210, 218, 227);
    public Color Accent => Dark ? Color.FromArgb(111, 191, 251) : Color.FromArgb(13, 98, 167);
    public Color Green => Dark ? Color.FromArgb(86, 207, 176) : Color.FromArgb(0, 125, 97);
    public Color Active => Dark ? Color.FromArgb(39, 65, 85) : Color.FromArgb(213, 234, 252);
    public Color Error => Dark ? Color.Salmon : Color.Firebrick;
}

internal abstract class Plot : Control
{
    protected readonly Palette Colors;
    protected int U(int n) => (int)Math.Round(n * Font.Height / 15.0);
    protected Plot(Palette colors)
    {
        Colors = colors;
        BackColor = colors.Canvas;
        ForeColor = colors.Text;
        DoubleBuffered = ResizeRedraw = true;
        TabStop = false;
    }

    protected void Label(Graphics g, string text, Rectangle box, Color color,
        TextFormatFlags align = TextFormatFlags.Left, Font? font = null) =>
        TextRenderer.DrawText(g, text, font ?? Font, box, color, TextFormatFlags.VerticalCenter |
        TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
        TextFormatFlags.EndEllipsis | align);

    protected void Tip(Graphics g, int x, int y, string text)
    {
        int width = TextRenderer.MeasureText(text, Font).Width + U(14);
        var box = new Rectangle(Math.Clamp(x - width / 2, 0, Math.Max(0, Width - width)),
            Math.Max(0, y - U(29)), width, U(24));
        using var fill = new SolidBrush(Colors.Text);
        g.FillRectangle(fill, box);
        Label(g, text, box, Colors.Canvas, TextFormatFlags.HorizontalCenter);
    }
}

internal sealed class Timeline : Plot
{
    private Archive _archive = new();
    private TimeRange _selection;
    private int _anchor = -1, _hover = -1;
    private int _step = 1;
    private int[] _bars = [];
    private int _slots;
    private Rectangle Graph => new(U(10), U(9), Math.Max(1, Width - U(20)), Math.Max(1, Height - U(33)));
    private DateTime At(int i) => _archive.Bounds.Start.AddSeconds(i * 15L);
    private int Slot(DateTime t) => (int)((t - _archive.Bounds.Start).Ticks / TimeRange.Slot.Ticks);
    private int X(int i) => Graph.Left + (int)Math.Round(i * (double)Graph.Width / _slots);
    private int Index(int x) => Math.Clamp((int)((x - Graph.Left) * (double)_slots / Graph.Width), 0, _slots - 1);
    public event Action<TimeRange, bool>? Changed;

    public Timeline(Palette colors) : base(colors)
    {
        AccessibleName = "Reception activity in UTC. Drag a range or adjust the start and end below.";
        Cursor = Cursors.Cross;
    }

    public void SetArchive(Archive archive)
    {
        _archive = archive;
        _selection = archive.Bounds;
        _slots = archive.Rows.Count == 0 ? 0 : Slot(_selection.End) + 1;
        _hover = _anchor = -1;
        Rebin();
    }

    public void SelectRange(TimeRange range)
    {
        _selection = range;
        Invalidate();
    }

    private void Rebin()
    {
        // Each bar represents a whole number of 15 s slots.
        int max = Math.Max(1, Graph.Width / U(4));
        _step = Math.Max(1, (int)Math.Ceiling(_slots / (double)max));
        _bars = new int[(int)Math.Ceiling(_slots / (double)_step)];
        foreach (var (utc, count) in _archive.Activity) _bars[Slot(utc) / _step] += count;
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_slots > 0) Rebin();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (_slots == 0)
        {
            Label(g, "No logged receptions", ClientRectangle, Colors.Muted, TextFormatFlags.HorizontalCenter);
            return;
        }
        var plot = Graph;
        int left = X(Slot(_selection.Start)), right = X(Slot(_selection.End) + 1);
        using var shade = new SolidBrush(Color.FromArgb(26, Colors.Accent));
        using var dim = new SolidBrush(Colors.Line);
        using var bright = new SolidBrush(Colors.Accent);
        g.FillRectangle(shade, left, plot.Top, Math.Max(1, right - left), plot.Height);
        int peak = Math.Max(1, _bars.Max());
        for (int i = 0; i < _bars.Length; i++)
        {
            if (_bars[i] == 0) continue;
            int x = X(i * _step), end = X(Math.Min(_slots, (i + 1) * _step));
            int h = Math.Max(1, (int)(_bars[i] / (double)peak * (plot.Height - U(6))));
            int w = Math.Max(1, end - x - 1);
            g.FillRectangle(dim, x, plot.Bottom - h, w, h);
            int start = Math.Max(left, x), stop = Math.Min(x + w, right);
            if (start < stop) g.FillRectangle(bright, start, plot.Bottom - h, stop - start, h);
        }
        using var edge = new Pen(Colors.Accent, U(2));
        foreach (int x in new[] { left, right })
        {
            g.DrawLine(edge, x, plot.Top, x, plot.Bottom);
            g.FillRectangle(bright, x - U(3), plot.Top - U(3), U(7), U(7));
        }

        string fmt = _slots > 5760 * 10 ? "dd MMM yyyy" :
            _archive.Bounds.Start.Date != _archive.Bounds.End.Date ? "dd MMM HH:mm:ss" : "HH:mm:ss";
        int ticks = Math.Min(_slots - 1, Math.Clamp(plot.Width / U(131), 1, 10));
        for (int i = 0; i <= ticks; i++)
        {
            int index = (int)Math.Round(i * (_slots - 1.0) / Math.Max(1, ticks));
            int x = i == 0 ? plot.Left : i == ticks ? plot.Right - U(110) : plot.Left + plot.Width * i / ticks - U(55);
            Label(g, At(index).ToString(fmt, CultureInfo.InvariantCulture), new(x, plot.Bottom, U(110), U(23)),
                Colors.Muted, i == 0 ? TextFormatFlags.Left : i == ticks ? TextFormatFlags.Right : TextFormatFlags.HorizontalCenter);
        }
        if (_hover >= 0 && _anchor < 0)
        {
            int slot = Index(_hover);
            int bar = slot / _step;
            string span = At(bar * _step).ToString("dd MMM HH:mm:ss", CultureInfo.InvariantCulture);
            if (_step > 1) span += " – " + At(Math.Min(_slots, (bar + 1) * _step) - 1).ToString("dd MMM HH:mm:ss", CultureInfo.InvariantCulture);
            Tip(g, _hover, U(29), $"{span} UTC   ·   {_bars[bar]:N0} decodes");
        }
    }

    private bool Near(int x, DateTime t, bool end) => Math.Abs(x - X(Slot(t) + (end ? 1 : 0))) <= U(6);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_slots == 0 || e.Button != MouseButtons.Left) return;
        if (e.Clicks > 1)
        {
            Changed?.Invoke(_archive.Bounds, true);
            return;
        }
        _anchor = Near(e.X, _selection.Start, false) ? Slot(_selection.End) :
            Near(e.X, _selection.End, true) ? Slot(_selection.Start) : Index(e.X);
        Capture = true;
        Change(e.X, false);
    }

    private void Change(int x, bool final)
    {
        int index = Index(x);
        _selection = new(At(Math.Min(index, _anchor)), At(Math.Max(index, _anchor)));
        if (final) { _anchor = -1; Capture = false; }
        Changed?.Invoke(_selection, final);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_slots == 0) return;
        _hover = e.X;
        if (_anchor >= 0) Change(e.X, false);
        else Cursor = Near(e.X, _selection.Start, false) || Near(e.X, _selection.End, true)
            ? Cursors.SizeWE : Cursors.Cross;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_anchor >= 0 && e.Button == MouseButtons.Left) Change(e.X, true);
        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _anchor >= 0)
        {
            _anchor = -1;
            Changed?.Invoke(_selection, true);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = -1;
        base.OnMouseLeave(e);
        Invalidate();
    }
}
