using System.Drawing;
using PCWatt.Core.Models;
using Forms = System.Windows.Forms;

namespace PCWatt.App.Services;

/// <summary>A small, non-activating tray readout. Created only while the pointer is over the icon.</summary>
internal sealed class TrayHoverCard : Forms.Form
{
    private static readonly PowerComponentKind[] RowKinds =
        [PowerComponentKind.WholePc, PowerComponentKind.Cpu, PowerComponentKind.Gpu, PowerComponentKind.Memory];
    private readonly Forms.Label[] _rows;
    private readonly Forms.FlowLayoutPanel _layout;
    private readonly Font _readingFont = new("Microsoft YaHei UI", 10, FontStyle.Regular);

    public TrayHoverCard(string text)
    {
        ShowInTaskbar = false;
        FormBorderStyle = Forms.FormBorderStyle.None;
        StartPosition = Forms.FormStartPosition.Manual;
        TopMost = true;
        AutoScaleMode = Forms.AutoScaleMode.Dpi;
        BackColor = Forms.SystemInformation.HighContrast ? SystemColors.Info : Color.FromArgb(250, 251, 253);
        Padding = new Forms.Padding(1);
        AutoSize = true;
        AutoSizeMode = Forms.AutoSizeMode.GrowAndShrink;
        AccessibleRole = Forms.AccessibleRole.ToolTip;
        _layout = new Forms.FlowLayoutPanel
        {
            FlowDirection = Forms.FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            AutoSizeMode = Forms.AutoSizeMode.GrowAndShrink, Dock = Forms.DockStyle.Fill,
            Padding = new Forms.Padding(12, 9, 12, 9), BackColor = BackColor
        };
        _rows = RowKinds.Select(kind => new Forms.Label
        {
            AutoSize = true, Font = _readingFont, Margin = new Forms.Padding(0, 2, 0, 2),
            ForeColor = Forms.SystemInformation.HighContrast ? SystemColors.InfoText : ColorTranslator.FromHtml(HardwarePalette.Get(kind).InkHex),
            AccessibleRole = Forms.AccessibleRole.StaticText
        }).ToArray();
        _layout.Controls.AddRange(_rows);
        Controls.Add(_layout);
        UpdateReadings(text);
    }

    protected override bool ShowWithoutActivation => true;
    protected override Forms.CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            return parameters;
        }
    }

    public void UpdateReadings(string text)
    {
        var lines = text.Split('\n');
        for (var index = 0; index < _rows.Length; index++)
        {
            var value = index < lines.Length ? lines[index] : "";
            _rows[index].Text = value;
            _rows[index].AccessibleName = value;
            _rows[index].Visible = value.Length > 0;
        }
        AccessibleName = text;
        PerformLayout();
    }

    internal static Point Placement(Rectangle area, Size card, Point anchor, int gap)
    {
        var x = Math.Clamp(anchor.X + gap, area.Left, Math.Max(area.Left, area.Right - card.Width));
        var preferredY = anchor.Y - card.Height - gap;
        if (preferredY < area.Top) preferredY = anchor.Y + gap;
        var y = Math.Clamp(preferredY, area.Top, Math.Max(area.Top, area.Bottom - card.Height));
        return new(x, y);
    }

    public void PositionNear(Point anchor)
    {
        var area = Forms.Screen.FromPoint(anchor).WorkingArea;
        Location = Placement(area, Size, anchor, Math.Max(6, 8 * DeviceDpi / 96));
    }

    protected override void OnPaint(Forms.PaintEventArgs e)
    {
        base.OnPaint(e);
        using var border = new Pen(Forms.SystemInformation.HighContrast ? SystemColors.InfoText : Color.FromArgb(118, 118, 118));
        e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _readingFont.Dispose();
    }
}
