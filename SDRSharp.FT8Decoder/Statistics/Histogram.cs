// OpenAI Codex generated the initial distance and SNR histogram control.
using SDRSharp.FT8Decoder.Log;
using System.Drawing.Drawing2D;

namespace SDRSharp.FT8Decoder.Statistics;

internal sealed class Histogram : Plot
{
    private readonly Font _value;
    private readonly Font _title;
    private Distribution? _data;
    private bool _distance;
    private int _hover = -1;
    private Rectangle Graph => new(U(62), U(100), Math.Max(1, Width - U(99)), Math.Max(1, Height - U(158)));
    public event Action<string>? Inspect;

    public Histogram(Palette colors) : base(colors)
    {
        _value = new Font(Font.FontFamily, Font.Size * 1.48f, FontStyle.Bold);
        _title = new Font(Font, FontStyle.Bold);
    }

    public void ShowData(Distribution? data, bool distance)
    {
        _data = data;
        _distance = distance;
        _hover = -1;
        AccessibleName = distance ? "Distance distribution" : "Received SNR distribution";
        Invalidate();
    }

    private int Hit(Point pt)
    {
        if (_data == null || !Graph.Contains(pt) || _data.Bars.Length == 0) return -1;
        return (pt.X - Graph.Left) * _data.Bars.Length / Graph.Width;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = Hit(e.Location);
        if (_hover == i) return;
        _hover = i;
        Cursor = i >= 0 && _data!.Bars[i] > 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        int i = Hit(e.Location);
        if (e.Button == MouseButtons.Left && i >= 0 && _data!.Bars[i] > 0)
            Inspect?.Invoke(_data.QueryFor(i, _distance));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (_data is not { Count: > 0 } d)
        {
            string message = _data == null ? "Reading logs…" : _data.Total == 0 ?
                "No receptions in this interval" : "No recorded distances in this interval";
            Label(g, message, ClientRectangle, Colors.Muted, TextFormatFlags.HorizontalCenter);
            return;
        }
        var color = _distance ? Colors.Green : Colors.Accent;
        string unit = _distance ? "km" : "dB";
        string Value(double n) => n.ToString(_distance ? "#,0.#" : "0.0#") + " " + unit;
        int cell = Width / 4;
        void Metric(int i, string caption, string value)
        {
            int x = cell * i + U(10);
            Label(g, caption, new(x, U(10), cell - U(15), U(20)), Colors.Muted);
            Label(g, value, new(x, U(30), cell - U(15), U(29)), i == 2 ? color : Colors.Text, font: _value);
        }
        Metric(0, _distance ? "Decodes with distance" : "Decodes with SNR", d.Count.ToString("N0"));
        Metric(1, _distance ? "Nearest" : "Weakest", Value(d.Min));
        Metric(2, "Median", Value(d.Median));
        Metric(3, _distance ? "Farthest" : "Strongest", Value(d.Max));
        var plot = Graph;
        int peak = d.Bars.Max();
        int tick = 1;
        while (tick * 5L < peak / 4.0) tick *= 10;
        if (tick < peak / 4.0) tick *= tick * 2 >= peak / 4.0 ? 2 : 5;
        int steps = (int)Math.Ceiling(peak / (double)tick);
        int limit = tick * steps;

        Label(g, "Decodes", new(U(10), U(68), U(125), U(21)), Colors.Text, font: _title);
        string info = _distance ? $"{d.Total - d.Count:N0} without distance   ·   {d.Step:N0} km per bar" :
            $"Received SNR   ·   {d.Step} dB per bar";
        Label(g, info, new(U(140), U(68), Width - U(153), U(21)), Colors.Muted, TextFormatFlags.Right);
        using var line = new Pen(Colors.Line);
        for (int j = 0; j <= steps; j++)
        {
            int y = plot.Bottom - j * plot.Height / steps;
            g.DrawLine(line, plot.Left, y, plot.Right, y);
            Label(g, (tick * j).ToString("N0"), new(0, y - U(10), plot.Left - U(8), U(20)),
                Colors.Muted, TextFormatFlags.Right);
        }

        int X(int index) => plot.Left + index * plot.Width / d.Bars.Length;
        int Y(int count) => plot.Bottom - (int)Math.Round(count / (double)limit * plot.Height);
        int gap = Math.Clamp(plot.Width / d.Bars.Length / 6, 2, U(7));
        using var fill = new LinearGradientBrush(plot, color, Color.FromArgb(150, color), 90f);
        using var light = new SolidBrush(Colors.Text);
        int stride = Math.Max(1, (int)Math.Ceiling(U(59) * (double)d.Bars.Length / plot.Width));
        for (int i = 0; i <= d.Bars.Length; i++)
        {
            int x = X(i);
            if (i == d.Bars.Length || i % stride == 0 && d.Bars.Length - i >= stride)
            {
                string number = (d.Left + i * d.Step).ToString("N0");
                Label(g, number, new(x - U(37), plot.Bottom + U(3), U(74), U(20)),
                    Colors.Muted, TextFormatFlags.HorizontalCenter);
            }
            if (i == d.Bars.Length || d.Bars[i] == 0) continue;
            int y = Math.Min(plot.Bottom - 2, Y(d.Bars[i]));
            int w = Math.Max(1, X(i + 1) - x - gap);
            g.FillRectangle(i == _hover ? light : fill, x + gap / 2, y, w, plot.Bottom - y);
            if (w >= U(38))
            {
                bool inside = y - plot.Top < U(18);
                Label(g, d.Bars[i].ToString("N0"), new(x + gap / 2, inside ? y + U(2) : y - U(19), w, U(18)),
                    inside ? Colors.Canvas : Colors.Text, TextFormatFlags.HorizontalCenter);
            }
        }
        Label(g, _distance ? "Distance to sender (km)" : "Received SNR (dB)",
            new(U(10), Height - U(27), Width / 2, U(24)), Colors.Text, font: _title);
        Label(g, "Select a bar to see its messages", new(Width / 2, Height - U(27), Width / 2 - U(10), U(24)),
            Colors.Muted, TextFormatFlags.Right);

        if (_hover >= 0)
        {
            int i = _hover;
            int lo = d.Left + i * d.Step;
            Tip(g, (X(i) + X(i + 1)) / 2, Math.Max(plot.Top + U(24), Y(d.Bars[i]) - U(1)),
                $"{lo:N0} to <{lo + d.Step:N0} {unit}   ·   {d.Bars[i]:N0} decodes   ·   {d.Bars[i] * 100.0 / d.Count:F1}%");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _title.Dispose(); _value.Dispose(); }
        base.Dispose(disposing);
    }
}
