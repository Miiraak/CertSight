using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace CertSight.Server.Ui;

internal enum Tone
{
    Neutral,
    Accent,
    Success,
    Warning,
    Danger,
    Info,
}

internal enum ButtonKind
{
    Primary,
    Secondary,
    Danger,
}

/// <summary>Palette and typography of the web interface (src/CertSight.Web/wwwroot/app.css), for the local console.</summary>
internal static class Theme
{
    public static readonly Color Sidebar = Color.FromArgb(0x14, 0x1c, 0x2e);
    public static readonly Color SidebarHover = Color.FromArgb(0x1c, 0x26, 0x3c);
    public static readonly Color SidebarActive = Color.FromArgb(0x23, 0x30, 0x4d);
    public static readonly Color SidebarText = Color.FromArgb(0xcb, 0xd5, 0xe1);
    public static readonly Color SidebarMuted = Color.FromArgb(0x7c, 0x8a, 0xa5);
    public static readonly Color Teal = Color.FromArgb(0x2d, 0xd4, 0xbf);
    public static readonly Color Background = Color.FromArgb(0xf3, 0xf5, 0xf9);
    public static readonly Color Surface = Color.White;
    public static readonly Color Border = Color.FromArgb(0xe2, 0xe8, 0xf0);
    public static readonly Color BorderStrong = Color.FromArgb(0xcb, 0xd5, 0xe1);
    public static readonly Color Ink = Color.FromArgb(0x0f, 0x17, 0x2a);
    public static readonly Color Text = Color.FromArgb(0x1e, 0x29, 0x3b);
    public static readonly Color Muted = Color.FromArgb(0x56, 0x61, 0x76);
    public static readonly Color Accent = Color.FromArgb(0x24, 0x57, 0xc5);
    public static readonly Color AccentHover = Color.FromArgb(0x1e, 0x4a, 0xa8);
    public static readonly Color AccentPressed = Color.FromArgb(0x1e, 0x3a, 0x8a);

    public static readonly Font Body = new("Segoe UI", 9.75f);
    public static readonly Font Small = new("Segoe UI", 8.75f);
    public static readonly Font Strong = new("Segoe UI Semibold", 9.75f);
    public static readonly Font Heading = new("Segoe UI Semibold", 11.25f);
    public static readonly Font Title = new("Segoe UI Semibold", 16f);
    public static readonly Font Value = new("Segoe UI Semibold", 17f);
    public static readonly Font Brand = new("Segoe UI Semibold", 13f);
    public static readonly Font Caption = new("Segoe UI Semibold", 7.75f);
    public static readonly Font Mono = new("Consolas", 9.75f);

    /// <summary>Windows 10+ symbol font; navigation icons are omitted when it is missing.</summary>
    public static readonly Font? Symbols = CreateSymbolFont();

    public static Color Of(Tone tone) => tone switch
    {
        Tone.Accent => Accent,
        Tone.Success => Color.FromArgb(0x15, 0x80, 0x3d),
        Tone.Warning => Color.FromArgb(0xd9, 0x77, 0x06),
        Tone.Danger => Color.FromArgb(0xb9, 0x1c, 0x1c),
        Tone.Info => Color.FromArgb(0x03, 0x69, 0xa1),
        _ => Color.FromArgb(0x94, 0xa3, 0xb8),
    };

    public static Color Subtle(Tone tone) => tone switch
    {
        Tone.Accent => Color.FromArgb(0xdb, 0xe7, 0xfd),
        Tone.Success => Color.FromArgb(0xdc, 0xfc, 0xe7),
        Tone.Warning => Color.FromArgb(0xfe, 0xf3, 0xc7),
        Tone.Danger => Color.FromArgb(0xfe, 0xe2, 0xe2),
        Tone.Info => Color.FromArgb(0xe0, 0xf2, 0xfe),
        _ => Color.FromArgb(0xf1, 0xf5, 0xf9),
    };

    public static Button Button(string text, ButtonKind kind = ButtonKind.Secondary)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlatStyle = FlatStyle.Flat,
            Font = Strong,
            Padding = new Padding(10, 5, 10, 5),
            Margin = new Padding(0, 0, 8, 8),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
        };
        var (back, fore, border, hover, pressed) = kind switch
        {
            ButtonKind.Primary => (Accent, Color.White, Accent, AccentHover, AccentPressed),
            ButtonKind.Danger => (Surface, Of(Tone.Danger), Color.FromArgb(0xfe, 0xca, 0xca), Subtle(Tone.Danger), Color.FromArgb(0xfe, 0xca, 0xca)),
            _ => (Surface, Text, BorderStrong, Subtle(Tone.Neutral), Border),
        };
        button.BackColor = back;
        button.ForeColor = fore;
        button.FlatAppearance.BorderColor = border;
        button.FlatAppearance.MouseOverBackColor = hover;
        button.FlatAppearance.MouseDownBackColor = pressed;
        return button;
    }

    /// <summary>Wrapping text; inside a percent-sized table column, it wraps to the column width.</summary>
    public static Label Note(string text, Color? color = null) => new()
    {
        Text = text,
        AutoSize = true,
        Dock = DockStyle.Fill,
        Font = Body,
        ForeColor = color ?? Muted,
        Margin = new Padding(0, 0, 0, 10),
    };

    public static FlowLayoutPanel ButtonRow(params Control[] buttons)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            WrapContents = true,
            Margin = new Padding(0, 4, 0, 0),
        };
        row.Controls.AddRange(buttons);
        return row;
    }

    public static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        var path = new GraphicsPath();
        if (diameter <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }

        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>White rounded surface with a light border, as the web .panel and .stat-card.</summary>
    public static void PaintSurface(Control control, Graphics graphics, float radius)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var back = new SolidBrush(control.Parent?.BackColor ?? Background))
        {
            graphics.FillRectangle(back, control.ClientRectangle);
        }

        var bounds = new RectangleF(0.5f, 0.5f, control.Width - 1.5f, control.Height - 1.5f);
        using var path = RoundedRectangle(bounds, radius);
        using (var surface = new SolidBrush(Surface))
        {
            graphics.FillPath(surface, path);
        }

        using var pen = new Pen(Border);
        graphics.DrawPath(pen, path);
    }

    /// <summary>Application icon (src/certsight.ico), also embedded in the executables.</summary>
    public static Icon? LoadIcon(Size? size = null)
    {
        using var stream = typeof(Theme).Assembly.GetManifestResourceStream("CertSight.Server.certsight.ico");
        return stream is null ? null : size is { } value ? new Icon(stream, value) : new Icon(stream);
    }

    private static Font? CreateSymbolFont()
    {
        using var fonts = new InstalledFontCollection();
        var family = fonts.Families.FirstOrDefault(f => f.Name is "Segoe Fluent Icons")
            ?? fonts.Families.FirstOrDefault(f => f.Name is "Segoe MDL2 Assets");
        return family is null ? null : new Font(family.Name, 11f);
    }
}
