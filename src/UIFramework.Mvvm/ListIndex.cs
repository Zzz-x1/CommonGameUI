namespace UIFramework.Mvvm;

internal sealed class ListIndex<T, TKey> where T : class where TKey : notnull
{
    private sealed class Snapshot
    {
        internal readonly List<(T Item, TKey Key)> Rows = new();
        internal readonly Dictionary<TKey, int> Positions = new();

        internal void Clear()
        {
            Rows.Clear();
            Positions.Clear();
        }
    }

    // Keep the boxing null check off the hot path for non-nullable value keys on Mono.
    private static readonly bool KeyCanBeNull = default(TKey) is null;
    private readonly Func<T, TKey> _key;
    private Snapshot _current = new();
    private Snapshot _next = new();

    internal ListIndex(Func<T, TKey> key)
    {
        _key = key ?? throw new ArgumentNullException(nameof(key));
    }

    internal int Count => _current.Rows.Count;
    internal T this[int index] => _current.Rows[index].Item;

    internal TKey Key(int index)
    {
        return _current.Rows[index].Key;
    }

    internal bool TryFind(TKey key, out int index)
    {
        return _current.Positions.TryGetValue(key, out index);
    }

    internal T? FindPending(IReadOnlyList<T> items, TKey key, out int index)
    {
        // Seeks and row failures can precede the next structural refresh. Don't replace the
        // published index while its visible range and physical rows still refer to it.
        if (TryFind(key, out index) && index < items.Count)
        {
            var candidate = items[index];
            if (EqualityComparer<TKey>.Default.Equals(_key(candidate), key)) return candidate;
        }
        for (index = 0; index < items.Count; index++)
        {
            var item = items[index];
            if (EqualityComparer<TKey>.Default.Equals(_key(item), key)) return item;
        }
        return null;
    }

    internal void Reset(IReadOnlyList<T> items)
    {
        if (items == null) throw new ArgumentNullException(nameof(items));
        var count = items.Count;
        if (_next.Rows.Capacity < count) _next.Rows.Capacity = count;
        _next.Positions.EnsureCapacity(count);
        try
        {
            for (int i = 0; i < count; i++)
            {
                var item = items[i] ?? throw new InvalidOperationException($"Null list item at index {i}.");
                var key = _key(item);
                if (KeyCanBeNull && key is null)
                    throw new InvalidOperationException($"Null list key at index {i}.");
                if (!_next.Positions.TryAdd(key, i))
                    throw new InvalidOperationException($"Duplicate list key '{key}' at index {i}.");
                _next.Rows.Add((item, key));
            }
            (_current, _next) = (_next, _current);
        }
        finally
        {
            // Release the previous rows on success or the partial snapshot on failure.
            _next.Clear();
        }
    }

    internal void Clear()
    {
        _current.Clear();
    }
}
