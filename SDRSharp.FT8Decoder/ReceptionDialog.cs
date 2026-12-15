using SDRSharp.FT8Decoder.Log;

namespace SDRSharp.FT8Decoder;

internal sealed class ReceptionDialog : Form
{
    public ReceptionDialog(LogEntry row, Color background, Color foreground)
    {
        Text = "FT8 reception   ·   " + row.Utc.ToString("yyyy-MM-dd HH:mm:ss") + " UTC";
        BackColor = background;
        ForeColor = foreground;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.Font;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        var layout = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, Dock = DockStyle.Fill, Padding = new Padding(12)
        };
        Controls.Add(layout);
        void Field(string name, string value, bool raw = false)
        {
            int index = layout.RowCount++;
            layout.RowStyles.Add(new(SizeType.AutoSize));
            layout.Controls.Add(new Label { Text = name, AutoSize = true, Anchor = AnchorStyles.Left }, 0, index);
            layout.Controls.Add(new TextBox
            {
                Text = value, Width = 340, ReadOnly = true, BorderStyle = raw ? BorderStyle.FixedSingle : BorderStyle.None,
                BackColor = background, ForeColor = foreground, Margin = new Padding(10, 5, 3, 5), TabStop = raw
            }, 1, index);
        }
        Field("Raw message", row.Text, true);
        Field("Type", row.Parsed.Kind.ToString());
        Field("Exchange", row.Parsed.Summary(row.Text));
        Field("Sender", row.Parsed.Sender ?? "Unknown");
        if (row.Parsed.Kind == MessageKind.CALL)
            Field("CQ target", row.Parsed.Target ?? "General call");
        else if (row.Parsed.Acknowledged != null)
        {
            Field("RR73 to", row.Parsed.Acknowledged);
            Field("Report to", row.Parsed.Recipient!);
        }
        else Field("Recipient", row.Parsed.Recipient ?? "—");
        Field("Report in message", row.Parsed.Kind is MessageKind.RESP_SNR or MessageKind.DXPEDITION
            ? row.Parsed.Report + " dB" : "—");
        Field("Slot (UTC)", $"{row.Utc:yyyy-MM-dd HH:mm:ss}");
        Field("Time shift (Δt)", row.TimeShift + " s   ·   relative to normal start at +0.50 s");
        Field("From slot boundary", $"{row.SlotOffset:+0.000;-0.000;0.000} s");
        Field("RF frequency", $"{row.FrequencyKhz:F3} kHz");
        Field("SDR# dial", $"{row.FrequencyKhz - row.LocalKhz:F3} kHz USB");
        Field("Local frequency", $"+{row.LocalKhz:F3} kHz");
        Field("Received SNR", $"{row.SnrDb:F1} dB   ·   2,500 Hz reference");
        Field("IF level", $"{row.LevelDbfs:F1} dBFS");
        Field("Sender grid", row.Grid == null ? "Unknown" : row.Cached ?
            $"{row.Grid}   ·   cached {row.GridHeardUtc:yyyy-MM-dd HH:mm:ss} UTC" : row.Grid + "   ·   in this message");
        Field("My grid", row.HomeGrid.Length > 0 ? row.HomeGrid : "Not configured");
        Field("Distance", row.DistanceKm != null ? row.DistanceLabel : row.HomeGrid.Length == 0 ?
            "Save your Maidenhead grid to calculate distance." : "No known grid for the sender.");
        var close = new Button
        {
            Text = "Close", DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right,
            AutoSize = true, FlatStyle = FlatStyle.Flat, Margin = new Padding(3, 12, 3, 3)
        };
        layout.Controls.Add(close, 1, layout.RowCount++);
        CancelButton = AcceptButton = close;
    }
}
