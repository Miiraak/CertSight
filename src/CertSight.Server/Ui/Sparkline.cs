using System.Drawing.Drawing2D;

namespace CertSight.Server.Ui;

/// <summary>Live area chart of a metric history, newest sample on the right.</summary>
internal sealed class Sparkline : Control
{
    private readonly MetricHistory _history;
    private readonly Func<double, string> _format;
    private readonly double _minimumScale;
    private readonly Tone _tone;

    public Sparkline(string title, MetricHistory history, Func<double, string> format, double minimumScale, Tone tone)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Text = title;
        (_history, _format, _minimumScale, _tone) = (history, format, minimumScale, tone);
        Height = 128;
        Dock = DockStyle.Fill;
        Margin = new Padding(0, 0, 12, 12);
    }

    public void Redraw()
    {
        AccessibleName = $"{Text} : {Current}";
        Invalidate();
    }

    private string Current => _history.Latest is { } value ? _format(value) : "—";

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        Theme.PaintSurface(this, graphics, LogicalToDeviceUnits(10));
        var pad = LogicalToDeviceUnits(14);
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        var current = Current;
        var currentSize = TextRenderer.MeasureText(current, Theme.Heading, Size.Empty, flags);
        TextRenderer.DrawText(graphics, current, Theme.Heading, new Point(Width - pad - currentSize.Width, pad - 2), Theme.Ink, flags);
        TextRenderer.DrawText(graphics, Text, Theme.Small,
            new Rectangle(pad, pad, Width - 3 * pad - currentSize.Width, currentSize.Height), Theme.Muted, flags);

        var values = _history.Values.ToArray();
        var max = Math.Max(_minimumScale, values.Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(0).Max() * 1.2);
        var plot = new RectangleF(pad, pad + currentSize.Height + LogicalToDeviceUnits(10), Width - 2 * pad,
            Height - 2 * pad - currentSize.Height - LogicalToDeviceUnits(10));
        if (plot.Width <= 0 || plot.Height <= 0)
        {
            return;
        }

        using (var grid = new Pen(Theme.Border) { DashStyle = DashStyle.Dash })
        {
            graphics.DrawLine(grid, plot.Left, plot.Top, plot.Right, plot.Top);
            graphics.DrawLine(grid, plot.Left, plot.Top + plot.Height / 2, plot.Right, plot.Top + plot.Height / 2);
        }

        using (var axis = new Pen(Theme.BorderStrong))
        {
            graphics.DrawLine(axis, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
        }

        TextRenderer.DrawText(graphics, _format(max), Theme.Caption, new Point((int)plot.Left + 2, (int)plot.Top + 2), Theme.Muted, flags);

        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var step = plot.Width / Math.Max(1, _history.Capacity - 1);
        var offset = _history.Capacity - values.Length;
        var color = Theme.Of(_tone);
        using var line = new Pen(color, LogicalToDeviceUnits(2)) { LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(Color.FromArgb(40, color));
        using var dot = new SolidBrush(color);
        var segment = new List<PointF>();
        for (var i = 0; i <= values.Length; i++)
        {
            if (i < values.Length && values[i] is { } value)
            {
                var y = plot.Bottom - (float)(Math.Clamp(value / max, 0, 1) * plot.Height);
                segment.Add(new PointF(plot.Left + (offset + i) * step, y));
                continue;
            }

            DrawSegment(segment);
            segment.Clear();
        }

        void DrawSegment(List<PointF> points)
        {
            if (points.Count == 0)
            {
                return;
            }

            if (points.Count == 1)
            {
                graphics.FillEllipse(dot, points[0].X - 2, points[0].Y - 2, 4, 4);
                return;
            }

            var area = new List<PointF>(points) { new(points[^1].X, plot.Bottom), new(points[0].X, plot.Bottom) };
            graphics.FillPolygon(fill, area.ToArray());
            graphics.DrawLines(line, points.ToArray());
        }
    }
}
