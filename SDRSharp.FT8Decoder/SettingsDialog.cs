using SDRSharp.Common;

namespace SDRSharp.FT8Decoder;

internal sealed class SettingsDialog : Form
{
    private readonly NumericUpDown _threads;
    internal int DecoderThreads => (int)_threads.Value;

    internal SettingsDialog(ISharpControl control, int threads)
    {
        Text = "FT8 Decoder   ·   Settings";
        ForeColor = control.ThemeForeColor;
        BackColor = control.ThemePanelColor;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Font;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var layout = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3, RowCount = 3, Dock = DockStyle.Fill, Padding = new Padding(12)
        };
        Controls.Add(layout);
        layout.Controls.Add(new Label
        {
            Text = "&Decoder threads", AutoSize = true, Anchor = AnchorStyles.Left
        }, 0, 0);
        int processors = Environment.ProcessorCount;
        _threads = new NumericUpDown
        {
            AccessibleName = "Decoder threads", Minimum = 1, Maximum = processors,
            Value = Math.Clamp(threads, 1, processors), TextAlign = HorizontalAlignment.Right,
            BackColor = control.ThemeEditorColor, ForeColor = ForeColor,
            Width = Font.Height * 5, Anchor = AnchorStyles.Left, Margin = new Padding(10, 3, 10, 3)
        };
        layout.Controls.Add(_threads, 1, 0);
        var reset = DecoderPanel.CreateButton(control, $"Use default ({processors})");
        reset.AutoSize = true;
        reset.Anchor = AnchorStyles.Right;
        reset.Click += (_, _) => _threads.Value = processors;
        layout.Controls.Add(reset, 2, 0);
        var hint = new Label
        {
            Text = "Use fewer threads to reduce peak CPU use.\nChanges apply to the next slot.",
            ForeColor = control.ThemeIsDark ? Color.FromArgb(180, 193, 205) : Color.FromArgb(70, 86, 102),
            AutoSize = true, Margin = new Padding(3, 8, 3, 12)
        };
        layout.Controls.Add(hint, 0, 1);
        layout.SetColumnSpan(hint, 3);

        var actions = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        var save = DecoderPanel.CreateButton(control, "Save");
        var cancel = DecoderPanel.CreateButton(control, "Cancel");
        save.AutoSize = cancel.AutoSize = true;
        save.DialogResult = DialogResult.OK;
        cancel.DialogResult = DialogResult.Cancel;
        actions.Controls.AddRange([save, cancel]);
        layout.Controls.Add(actions, 0, 2);
        layout.SetColumnSpan(actions, 3);
        AcceptButton = save;
        CancelButton = cancel;
    }
}
