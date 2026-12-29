using System.Collections.Specialized;

namespace UIFramework.Mvvm;

internal sealed class ListIndex<T, TKey> where T : class where TKey : notnull
{
    private sealed class Snapshot
    {
        internal readonly List<(T Item, TKey Key)> Rows = new();
        internal readonly Dictionary<TKey, int> Positions = new();

        internal void Reserve(int count)
        {
            if (Rows.Capacity >= count) return;
            Rows.Capacity = Math.Max(count, Rows.Capacity * 2);
            Positions.EnsureCapacity(Rows.Capacity);
        }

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
    private int _first = int.MaxValue, _end;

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

    internal bool Dirty => _first < _end;

    internal void Invalidate(NotifyCollectionChangedEventArgs? change = null)
    {
        // A size change shifts all later positions. Leave the suffix open until flush.
        int first = 0, end = int.MaxValue;
        switch (change?.Action)
        {
            case NotifyCollectionChangedAction.Add:
                first = change.NewStartingIndex;
                break;
            case NotifyCollectionChangedAction.Remove:
                first = change.OldStartingIndex;
                break;
            case NotifyCollectionChangedAction.Replace:
                first = change.NewStartingIndex;
                if (change.NewItems!.Count == change.OldItems!.Count)
                    end = first + change.NewItems.Count;
                break;
            case NotifyCollectionChangedAction.Move:
                first = Math.Min(change.OldStartingIndex, change.NewStartingIndex);
                end = Math.Max(change.OldStartingIndex, change.NewStartingIndex) + change.NewItems!.Count;
                break;
        }
        if (first < 0) Include(0, int.MaxValue);
        else Include(first, end);
    }

    internal void Include(int first, int end)
    {
        _first = Math.Min(_first, first);
        _end = Math.Max(_end, end);
    }

    internal void Refresh(IReadOnlyList<T>? items)
    {
        if (items == null) Clear();
        else if (_first == 0 && _end >= items.Count) Reset(items);
        else Rebuild(items, _first, _end);
    }

    internal void Reset(IReadOnlyList<T> items)
    {
        if (items == null) throw new ArgumentNullException(nameof(items));
        Rebuild(items, 0, int.MaxValue);
    }

    private void Rebuild(IReadOnlyList<T> items, int first, int end)
    {
        int count = items.Count;
        int oldEnd = Math.Min(end, Count);
        int newEnd = Math.Min(end, count);
        bool full = first == 0 && end == int.MaxValue;
        _first = int.MaxValue;
        _end = 0;
        try
        {
            _next.Reserve(newEnd - first);
            for (int i = first; i < newEnd; i++)
            {
                var item = items[i] ?? throw new InvalidOperationException($"Null list item at index {i}.");
                var key = _key(item);
                if (Dirty)
                {
                    // The selector changed the collection. Retry the combined range on its next flush.
                    Include(first, end);
                    return;
                }
                if (KeyCanBeNull && key is null)
                    throw new InvalidOperationException($"Null list key at index {i}.");
                if ((!full && TryFind(key, out int old) && (old < first || old >= oldEnd)) ||
                    !_next.Positions.TryAdd(key, i))
                    throw new InvalidOperationException($"Duplicate list key '{key}' at index {i}.");
                _next.Rows.Add((item, key));
            }
            if (full) (_current, _next) = (_next, _current);
            else Publish(first, oldEnd, count);
        }
        catch
        {
            Include(first, end);
            throw;
        }
        finally
        {
            if (full) _next.Clear();
            else
            {
                // Dictionary.Clear touches every bucket, even for a one-item patch.
                foreach (var row in _next.Rows)
                    _next.Positions.Remove(row.Key);
                _next.Rows.Clear();
            }
        }
    }

    private void Publish(int first, int oldEnd, int count)
    {
        _current.Reserve(count);
        for (int i = first; i < oldEnd; i++)
            _current.Positions.Remove(_current.Rows[i].Key);
        if (count < Count) _current.Rows.RemoveRange(count, Count - count);
        int position = first;
        foreach (var row in _next.Rows)
        {
            if (position < Count) _current.Rows[position] = row;
            else _current.Rows.Add(row);
            _current.Positions.Add(row.Key, position++);
        }
    }

    internal void Clear()
    {
        _first = int.MaxValue;
        _end = 0;
        _current.Clear();
    }
}
