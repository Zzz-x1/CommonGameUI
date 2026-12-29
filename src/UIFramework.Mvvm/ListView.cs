using System.Collections.ObjectModel;

namespace UIFramework.Mvvm;

/// <summary>Native scrolling and row hosting. Coordinates are measured from the content's top left.</summary>
public interface IListViewport
{
    ListViewState State { get; }
    ListLayout Layout { get; }
    float Offset { get; set; }
    float ViewportSize { get; }
    void SetExtent(float extent);
    Task<IUINode> CreateRowAsync(IUINode owner, CancellationToken token);
    void Place(IUINode row, float x, float y, float width, float height);
    void SetReady(IUINode row, bool ready);
}

/// <summary>Supplies the binding slots of each physical row once, when first assigned.</summary>
public interface ISerializedListViewport : IListViewport
{
    IViewBindingSlots GetRowBindings(IUINode row);
}

internal interface IListBinding
{
    BindingScope.TypedConnection Connection { get; set; }
    void SourceChanged();
    Task? PrepareVisible();
    void Suspend();
    void Disconnect();
    void Scroll(bool bottom);
    void Visit(Action<IUINode, int> visit);
}

internal interface IListRows<TKey>
{
    bool Find(TKey key, out IUINode row, out long version);
    Task<bool> ScrollToAsync(TKey key, CancellationToken token);
}

/// <summary>A viewport owns one binding at a time. Native scroll and resize events invalidate it.</summary>
public sealed class ListViewState : IDisposable
{
    internal IListBinding? Binding;
    internal long Version;
    public bool IsPreview { get; internal set; }

    public void Invalidate()
    {
        Binding?.Connection.InvalidateList();
    }

    public void Dispose()
    {
        Binding?.Connection.Dispose();
    }
}

public static class ListViewExtensions
{
    public static bool TryGetItemView<TKey>(this IListViewport list, TKey key, out IUINode row)
    {
        return list.TryGetItemView(key, out row, out _);
    }

    public static bool TryGetItemView<TKey>(this IListViewport list, TKey key, out IUINode row, out long version)
    {
        if (list.State.Binding is IListRows<TKey> rows) return rows.Find(key, out row, out version);
        if (list.State.Binding is IListRows<object> serialized && key != null)
            return serialized.Find(key, out row, out version);
        row = null!;
        version = 0;
        return false;
    }

    public static void ForEachVisibleItem(this IListViewport list, Action<IUINode, int> visit)
    {
        if (visit == null) throw new ArgumentNullException(nameof(visit));
        list.State.Binding?.Visit(visit);
    }

    public static Task<bool> ScrollToAsync<TKey>(this IListViewport list, TKey key, CancellationToken cancellationToken = default)
    {
        if (list.State.Binding is IListRows<TKey> rows) return rows.ScrollToAsync(key, cancellationToken);
        return list.State.Binding is IListRows<object> serialized && key != null
            ? serialized.ScrollToAsync(key, cancellationToken) : Task.FromResult(false);
    }

    public static void ScrollToTop(this IListViewport list)
    {
        list.State.Binding?.Scroll(false);
    }

    public static void ScrollToBottom(this IListViewport list)
    {
        list.State.Binding?.Scroll(true);
    }
}

public readonly partial struct Binder
{
    public IDisposable Items<TOwner, T, TKey>(IListViewport list, PropertyRef<TOwner, ObservableList<T>> source,
        Func<T, TKey> key, Action<IUINode, BindingSource<T>> setup)
        where TOwner : class where T : class where TKey : notnull
    {
        return BindItems(list, source, key, setup);
    }

    public IDisposable Items<TOwner, T, TKey>(IListViewport list, PropertyRef<TOwner, ObservableCollection<T>> source,
        Func<T, TKey> key, Action<IUINode, BindingSource<T>> setup)
        where TOwner : class where T : class where TKey : notnull
    {
        return BindItems(list, source, key, setup);
    }

    private IDisposable BindItems<TOwner, TCollection, T, TKey>(IListViewport list, PropertyRef<TOwner, TCollection> source,
        Func<T, TKey> key, Action<IUINode, BindingSource<T>> setup)
        where TOwner : class where TCollection : class, IReadOnlyList<T> where T : class where TKey : notnull
    {
        if (list == null) throw new ArgumentNullException(nameof(list));
        if (key == null) throw new ArgumentNullException(nameof(key));
        if (setup == null) throw new ArgumentNullException(nameof(setup));
        if (list.State.Binding != null) throw new InvalidOperationException("The ListView is already bound.");
        var items = new ListBinding<T, TKey>(_scope, list, binding => source.Read(binding).Value, key, setup);
        return items.Bind(source.Member);
    }
}
