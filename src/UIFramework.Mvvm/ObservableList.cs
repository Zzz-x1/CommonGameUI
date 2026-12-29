using System.Collections.ObjectModel;

namespace UIFramework.Mvvm;

internal readonly struct ListEdit(int first, int end, object? removed = null, bool reset = false)
{
    internal readonly int First = first;
    internal readonly int End = end;
    internal readonly object? Removed = removed;
    internal readonly bool Reset = reset;
}

internal interface IListEditSource
{
    event Action<ListEdit>? Edited;
}

/// <summary>A collection of item ViewModels that sends edits to bound lists by value.</summary>
public sealed class ObservableList<T> : Collection<T>, IListEditSource where T : class
{
    private event Action<ListEdit>? Edited;

    public ObservableList()
    {
    }

    public ObservableList(IEnumerable<T> items) : base(new List<T>(items))
    {
    }

    event Action<ListEdit>? IListEditSource.Edited
    {
        add { Edited += value; }
        remove { Edited -= value; }
    }

    protected override void SetItem(int index, T item)
    {
        var old = this[index];
        base.SetItem(index, item);
        Edited?.Invoke(new ListEdit(index, index + 1, old));
    }

    protected override void InsertItem(int index, T item)
    {
        base.InsertItem(index, item);
        Edited?.Invoke(new ListEdit(index, int.MaxValue));
    }

    protected override void RemoveItem(int index)
    {
        var old = this[index];
        base.RemoveItem(index);
        Edited?.Invoke(new ListEdit(index, int.MaxValue, old));
    }

    protected override void ClearItems()
    {
        base.ClearItems();
        Edited?.Invoke(new ListEdit(0, int.MaxValue, reset: true));
    }

    /// <summary>Move the item to its final index while retaining its row identity.</summary>
    public void Move(int from, int to)
    {
        if ((uint)to >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(to));
        var item = this[from];
        base.RemoveItem(from);
        base.InsertItem(to, item);
        Edited?.Invoke(new ListEdit(Math.Min(from, to), Math.Max(from, to) + 1));
    }
}
