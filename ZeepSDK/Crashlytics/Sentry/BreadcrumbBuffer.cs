using System.Collections.Generic;

namespace ZeepSDK.Crashlytics.Sentry;

/// <summary>
/// A thread-safe ring buffer that keeps the most recent breadcrumbs.
/// </summary>
internal sealed class BreadcrumbBuffer
{
    public const int DefaultCapacity = 100;

    private readonly object _lock = new();
    private readonly Queue<SentryBreadcrumb> _items = new();

    public BreadcrumbBuffer(int capacity = DefaultCapacity)
    {
        Capacity = capacity < 0 ? 0 : capacity;
    }

    public int Capacity { get; }

    public int Count
    {
        get
        {
            lock (_lock)
                return _items.Count;
        }
    }

    public void Add(SentryBreadcrumb breadcrumb)
    {
        if (breadcrumb == null || Capacity == 0)
            return;

        lock (_lock)
        {
            _items.Enqueue(breadcrumb);
            while (_items.Count > Capacity)
                _items.Dequeue();
        }
    }

    public List<SentryBreadcrumb> Snapshot()
    {
        lock (_lock)
            return new List<SentryBreadcrumb>(_items);
    }

    public void Clear()
    {
        lock (_lock)
            _items.Clear();
    }
}
