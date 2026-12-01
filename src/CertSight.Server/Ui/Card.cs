namespace CertSight.Server.Ui;

/// <summary>Titled white panel stacking its content vertically, as the web .panel.</summary>
internal sealed class Card : TableLayoutPanel
{
    public Card(string title, string? description = null, Control? accessory = null)
    {
        ColumnCount = 1;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Fill;
        BackColor = Theme.Surface;
        Padding = new Padding(20, 16, 20, 12);
        Margin = new Padding(0, 0, 0, 16);
        DoubleBuffered = true;
        ResizeRedraw = true;

        var header = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 8),
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Font = Theme.Heading,
            ForeColor = Theme.Ink,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0),
        });
        if (accessory is not null)
        {
            accessory.Anchor = AnchorStyles.Right;
            header.Controls.Add(accessory);
        }

        Controls.Add(header);
        if (description is not null)
        {
            Add(Theme.Note(description));
        }
    }

    public T Add<T>(T control)
        where T : Control
    {
        Controls.Add(control);
        return control;
    }

    protected override void OnPaintBackground(PaintEventArgs e) => Theme.PaintSurface(this, e.Graphics, LogicalToDeviceUnits(10));
}
