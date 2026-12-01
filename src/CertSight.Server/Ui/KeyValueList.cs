namespace CertSight.Server.Ui;

/// <summary>Two-column list of labelled values (web &lt;dl&gt;), updated in place.</summary>
internal sealed class KeyValueList : TableLayoutPanel
{
    private readonly Dictionary<string, Label> _values = [];

    public KeyValueList()
    {
        ColumnCount = 2;
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Fill;
        Margin = new Padding(0, 0, 0, 8);
    }

    public void Set(string key, string value, Color? color = null)
    {
        if (!_values.TryGetValue(key, out var label))
        {
            Controls.Add(new Label
            {
                Text = key,
                AutoSize = true,
                Font = Theme.Body,
                ForeColor = Theme.Muted,
                Margin = new Padding(0, 4, 24, 4),
            });
            label = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = Theme.Strong,
                Margin = new Padding(0, 4, 0, 4),
            };
            Controls.Add(label);
            _values.Add(key, label);
        }

        label.Text = value;
        label.ForeColor = color ?? Theme.Text;
    }
}
