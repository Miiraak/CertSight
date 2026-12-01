using System.Drawing.Drawing2D;

namespace CertSight.Server.Ui;

/// <summary>Status pill with a colored dot, as the web .badge and .status-dot.</summary>
internal sealed class Badge : Control
{
    private Tone _tone;

    public Badge(string text = "…", Tone tone = Tone.Neutral)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Selectable, false);
        Font = Theme.Strong;
        AutoSize = true;
        Margin = new Padding(0);
        Set(text, tone);
    }

    public void Set(string text, Tone tone)
    {
        if (Text == text && _tone == tone)
        {
            return;
        }

        Text = text;
        AccessibleName = text;
        _tone = tone;
        Size = GetPreferredSize(Size.Empty);
        Parent?.PerformLayout();
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding);
        return new Size(LogicalToDeviceUnits(30) + text.Width, text.Height + LogicalToDeviceUnits(10));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var back = new SolidBrush(Parent?.BackColor ?? Theme.Surface))
        {
            graphics.FillRectangle(back, ClientRectangle);
        }

        using (var path = Theme.RoundedRectangle(new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f))
        using (var pill = new SolidBrush(Theme.Subtle(_tone)))
        {
            graphics.FillPath(pill, path);
        }

        var dot = LogicalToDeviceUnits(8);
        using (var brush = new SolidBrush(Theme.Of(_tone)))
        {
            graphics.FillEllipse(brush, LogicalToDeviceUnits(10), (Height - dot) / 2f, dot, dot);
        }

        var color = _tone == Tone.Neutral ? Theme.Muted : ControlPaint.Dark(Theme.Of(_tone), 0.1f);
        var textBounds = new Rectangle(LogicalToDeviceUnits(22), 0, Width - LogicalToDeviceUnits(22), Height);
        TextRenderer.DrawText(graphics, Text, Font, textBounds, color,
            TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine);
    }
}
