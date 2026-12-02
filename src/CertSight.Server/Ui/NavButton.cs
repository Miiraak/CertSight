using System.ComponentModel;

namespace CertSight.Server.Ui;

/// <summary>Sidebar navigation entry, as the web .nav-link of the dark sidebar.</summary>
internal sealed class NavButton : Control
{
    private readonly string _glyph;
    private bool _selected;
    private bool _hover;

    public NavButton(string text, string glyph)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Text = text;
        AccessibleName = text;
        AccessibleRole = AccessibleRole.PageTab;
        _glyph = glyph;
        Height = 40;
        Dock = DockStyle.Fill;
        Margin = new Padding(8, 1, 8, 1);
        Cursor = Cursors.Hand;
        Font = Theme.Body;
        TabStop = true;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            Font = value ? Theme.Strong : Theme.Body;
            Invalidate();
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var back = new SolidBrush(Theme.Sidebar))
        {
            graphics.FillRectangle(back, ClientRectangle);
        }

        if (_selected || _hover)
        {
            using var path = Theme.RoundedRectangle(new RectangleF(0, 0, Width - 1, Height - 1), LogicalToDeviceUnits(6));
            using var brush = new SolidBrush(_selected ? Theme.SidebarActive : Theme.SidebarHover);
            graphics.FillPath(brush, path);
        }

        if (_selected)
        {
            var bar = LogicalToDeviceUnits(3);
            using var path = Theme.RoundedRectangle(new RectangleF(0, LogicalToDeviceUnits(9), bar, Height - LogicalToDeviceUnits(18)), bar / 2f);
            using var brush = new SolidBrush(Theme.Teal);
            graphics.FillPath(brush, path);
        }

        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
            | TextFormatFlags.EndEllipsis;
        var left = LogicalToDeviceUnits(14);
        if (Theme.Symbols is { } symbols)
        {
            TextRenderer.DrawText(graphics, _glyph, symbols, new Rectangle(left, 0, LogicalToDeviceUnits(24), Height),
                _selected ? Theme.Teal : Theme.SidebarMuted, flags);
            left += LogicalToDeviceUnits(32);
        }

        TextRenderer.DrawText(graphics, Text, Font, new Rectangle(left, 0, Width - left, Height),
            _selected ? Color.White : Theme.SidebarText, flags);
        if (Focused && ShowFocusCues)
        {
            ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(ClientRectangle, -2, -2), Theme.SidebarText, Theme.Sidebar);
        }
    }
}
