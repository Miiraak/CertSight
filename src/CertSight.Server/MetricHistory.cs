namespace CertSight.Server;

/// <summary>Last values of a live metric, oldest first; null marks a missing sample.</summary>
internal sealed class MetricHistory(int capacity)
{
    private readonly Queue<double?> _values = new(capacity);

    public int Capacity => capacity;

    public IReadOnlyCollection<double?> Values => _values;

    public double? Latest { get; private set; }

    public void Add(double? value)
    {
        if (_values.Count == capacity)
        {
            _values.Dequeue();
        }

        _values.Enqueue(value);
        Latest = value;
    }
}
