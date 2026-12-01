namespace CertSight.Server.Ui;

/// <summary>Key figure with an accent stripe, as the web .stat-card.</summary>
internal sealed class StatTile : Control
{
    private string _value = "—";
    private string _hint = "";
    private Tone _tone;

    public StatTile(string caption)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Text = caption;
        Height = 100;
        Dock = DockStyle.Fill;
        Margin = new Padding(0, 0, 12, 12);
    }

    public void Set(string value, string hint, Tone tone)
    {
        if (_value == value && _hint == hint && _tone == tone)
        {
            return;
        }

        (_value, _hint, _tone) = (value, hint, tone);
        AccessibleName = $"{Text} : {value}. {hint}";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        Theme.PaintSurface(this, graphics, LogicalToDeviceUnits(10));
        var stripe = LogicalToDeviceUnits(4);
        using (var path = Theme.RoundedRectangle(new RectangleF(1, LogicalToDeviceUnits(12), stripe, Height - LogicalToDeviceUnits(24)), stripe / 2f))
        using (var brush = new SolidBrush(_tone == Tone.Neutral ? Theme.Accent : Theme.Of(_tone)))
        {
            graphics.FillPath(brush, path);
        }

        var left = LogicalToDeviceUnits(18);
        var width = Width - left - LogicalToDeviceUnits(12);
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        var top = LogicalToDeviceUnits(12);
        var caption = TextRenderer.MeasureText(Text, Theme.Small, Size.Empty, flags).Height;
        TextRenderer.DrawText(graphics, Text, Theme.Small, new Rectangle(left, top, width, caption), Theme.Muted, flags);
        top += caption + LogicalToDeviceUnits(4);
        var value = TextRenderer.MeasureText(_value, Theme.Value, Size.Empty, flags).Height;
        TextRenderer.DrawText(graphics, _value, Theme.Value, new Rectangle(left, top, width, value),
            _tone is Tone.Danger or Tone.Warning ? ControlPaint.Dark(Theme.Of(_tone), 0.1f) : Theme.Ink, flags);
        top += value + LogicalToDeviceUnits(2);
        TextRenderer.DrawText(graphics, _hint, Theme.Small, new Rectangle(left, top, width, Height - top), Theme.Muted, flags);
    }
}
