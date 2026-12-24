using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Runtime.ExceptionServices;

namespace UIFramework.Mvvm;

internal interface IListRow
{
    bool Assigning { get; }
    bool HasItem { get; }
    WindowViewBase? Candidate { get; }
    bool CanInteract { get; }
}

internal sealed class ListBinding<T, TKey> : IListBinding, IListRows<TKey> where T : class where TKey : notnull
{
    private sealed class Row(ListBinding<T, TKey> owner) : IListRow
    {
        internal readonly BindingSource<T> Source = new();
        internal IUINode? Node;
        internal TKey Key = default!;
        internal T? Item;
        internal long Version;
        internal bool Ready, Invalid;
        internal CancellationTokenSource? Loading;
        internal float X, Y, Width, Height;
        public bool Assigning { get; set; }
        public bool HasItem => Item != null;
        public WindowViewBase? Candidate => owner._scope.Candidate;
        public bool CanInteract => Ready && !Invalid && owner.Available && !owner._scope.Previewing && !owner._sourceDirty;
    }

    private sealed class Seek(TKey key)
    {
        internal readonly TKey Key = key;
        internal T? Item;
        internal bool Positioned;
        internal readonly TaskCompletionSource<bool> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationTokenRegistration Registration;
    }

    private readonly BindingScope _scope;
    private readonly IListViewport _view;
    private readonly Action<IUINode, BindingSource<T>> _setup;
    private readonly ListIndex<T, TKey> _index;
    private readonly Dictionary<TKey, Row> _active = new();
    private readonly List<Row> _remove = new();
    private readonly Stack<Row> _pool = new();
    private ObservableCollection<T>? _items;
    private NotifyCollectionChangedEventHandler? _changed;
    private ListRange _range;
    private float _size, _offset;
    private int _remainingBudget;
    private Seek? _seek;
    private bool? _end;
    private bool _dirty, _sourceDirty = true;
    private float _extent = float.NaN;
    private TaskCompletionSource<bool>? _initial;
    public BindingScope.TypedConnection Connection
    {
        get;
        set
        {
            field = value;
            _view.State.Binding = this;
        }
    } = null!;
    private bool Available => !Connection.Disposed && !Connection.Paused && !_scope.Hidden && !_scope.Dormant;

    internal ListBinding(BindingScope scope, IListViewport view, Func<T, TKey> key, Action<IUINode, BindingSource<T>> setup)
    {
        _scope = scope;
        _view = view;
        _setup = setup;
        _index = new(key);
    }

    public void SourceChanged()
    {
        _sourceDirty = true;
    }

    private void Subscribe(ObservableCollection<T>? items)
    {
        if (_items != null) _items.CollectionChanged -= _changed;
        _items = items;
        _changed = null;
        if (items == null) return;
        // An event invocation can outlive its subscription, even across A -> B -> A.
        NotifyCollectionChangedEventHandler? handler = null;
        handler = (sender, change) =>
        {
            if (ReferenceEquals(handler, _changed)) Changed(sender, change);
        };
        _changed = handler;
        items.CollectionChanged += handler;
    }

    private void Changed(object? sender, NotifyCollectionChangedEventArgs change)
    {
        if (!ReferenceEquals(sender, _items)) return;
        _scope.Node.Context.Host.VerifyAccess();
        _dirty = true;
        // A removal must invalidate a captured press even if the same VM is reinserted before repaint.
        if (change.Action == NotifyCollectionChangedAction.Reset)
        {
            FinishSeek(false);
            foreach (var row in _active.Values)
                row.Invalid = true;
        }
        else if (change.Action != NotifyCollectionChangedAction.Move && change.OldItems != null)
        {
            for (int i = 0; i < change.OldItems.Count; i++)
            {
                var removed = change.OldItems[i];
                if (_seek != null && ReferenceEquals(removed, _seek.Item)) FinishSeek(false);
                foreach (var row in _active.Values)
                    if (ReferenceEquals(removed, row.Item)) row.Invalid = true;
            }
        }
        Connection.InvalidateList();
    }

    internal void Update(ObservableCollection<T>? items)
    {
        if (!Available) return;
        try
        {
            if (!ReferenceEquals(_items, items))
            {
                Subscribe(items);
                _dirty = true;
            }
            if (_dirty)
            {
                if (items == null) _index.Clear();
                else _index.Reset(items);
                _dirty = false;
            }
            _sourceDirty = false;
            Reconcile();
        }
        catch (Exception error)
        {
            FinishSeek(false, error);
            if (!FinishInitial(error)) throw;
        }
    }

    private void Reconcile(bool afterLayout = false)
    {
        var layout = _view.Layout;
        float size = _view.ViewportSize;
        float offset = _view.Offset;
        var range = layout.Range(_index.Count, offset, size);
        if (_extent != range.Extent || _size != size)
        {
            _view.SetExtent(range.Extent);
            _extent = range.Extent;
        }
        if (_end is bool bottom)
        {
            offset = bottom ? range.Extent : 0;
            _end = null;
        }
        if (_seek is { } seek)
        {
            if (seek.Result.Task.IsCompleted || !_index.TryFind(seek.Key, out int index) ||
                (seek.Item != null && !ReferenceEquals(_index[index], seek.Item))) FinishSeek(false);
            else
            {
                seek.Item = _index[index];
                // A move retains the explicit wait. A later player scroll supersedes it.
                if (seek.Positioned && offset != _offset) FinishSeek(false);
                else if (size > 0)
                {
                    offset = layout.ScrollTo(index, _index.Count, size);
                    seek.Positioned = true;
                }
            }
        }
        int budget = afterLayout ? _remainingBudget : layout.Budget;
        _range = layout.Range(_index.Count, offset, size);
        if (_view.Offset != _range.Offset) _view.Offset = _range.Offset;
        _offset = _view.Offset;
        _size = size;

        _remove.Clear();
        foreach (var row in _active.Values)
        {
            if (!_index.TryFind(row.Key, out int index) || index < _range.Start || index >= _range.Limit ||
                row.Invalid || !ReferenceEquals(row.Item, _index[index]))
                _remove.Add(row);
        }
        foreach (var row in _remove)
            Recycle(row);
        _remove.Clear();

        bool visible = Fill(layout, _range.First, _range.End, ref budget);
        bool before = Buffer(layout, _range.Start, _range.First, ref budget);
        bool after = Buffer(layout, _range.End, _range.Limit, ref budget);
        if (!Available) return;
        _remainingBudget = budget;
        if (!visible || !before || !after) Connection.InvalidateList();
        CheckReady();
    }

    private bool Buffer(ListLayout layout, int start, int end, ref int budget)
    {
        try { return Fill(layout, start, end, ref budget); }
        catch (Exception error)
        {
            // Report failures through the same path as async creation without failing visible rows.
            _scope.Observe(Task.FromException(error));
            return true;
        }
    }

    private bool Fill(ListLayout layout, int start, int end, ref int budget)
    {
        for (int i = start; i < end; i++)
        {
            if (!Available || _dirty || _sourceDirty) return false;
            var key = _index.Key(i);
            if (!_active.TryGetValue(key, out var row))
            {
                if (_pool.Count == 0 && budget == 0) return false;
                row = _pool.Count > 0 ? _pool.Pop() : new Row(this);
                row.Key = key;
                row.Item = _index[i];
                row.Version = ++_view.State.Version;
                _active.Add(key, row);
                if (row.Node == null)
                {
                    budget--;
                    Start(row);
                    continue;
                }
            }
            if (row.Node == null) continue;
            try
            {
                Place(row, layout, i);
                if (!row.Ready) Assign(row);
                else if (_scope.Previewing) MvvmExtensions.Scope(row.Node.Node).PrepareRow();
            }
            catch (Exception error)
            {
                Discard(row, error);
                throw;
            }
        }
        return true;
    }

    private void Place(Row row, ListLayout layout, int index)
    {
        var (x, y) = layout.Position(index);
        if (row.X == x && row.Y == y && row.Width == layout.Width && row.Height == layout.Height) return;
        _view.Place(row.Node!, x, y, layout.Width, layout.Height);
        (row.X, row.Y, row.Width, row.Height) = (x, y, layout.Width, layout.Height);
    }

    private void Start(Row row)
    {
        var cancel = row.Loading = new CancellationTokenSource();
        Task<IUINode> creation;
        try { creation = _view.CreateRowAsync(_scope.Node.Owner, cancel.Token); }
        catch
        {
            _active.Remove(row.Key);
            cancel.Dispose();
            throw;
        }
        if (!creation.IsCompleted)
        {
            // Rollback can dispose the window before a canceled native load returns.
            var completion = CompleteAsync(row, creation, cancel);
            if (_scope.Previewing) _scope.Node.Context.GetMvvm().Observe(completion);
            else _scope.Observe(completion);
            return;
        }
        try { Initialize(row, creation.GetAwaiter().GetResult()); }
        catch (Exception error)
        {
            Discard(row, error);
            throw;
        }
        finally
        {
            row.Loading = null;
            cancel.Dispose();
        }
    }

    private async Task CompleteAsync(Row row, Task<IUINode> creation, CancellationTokenSource cancel)
    {
        try
        {
            var node = await creation;
            if (cancel.IsCancellationRequested)
            {
                await node.DisposeAsync();
                return;
            }
            Initialize(row, node);
            CheckReady();
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!cancel.IsCancellationRequested)
            {
                bool awaited = false;
                // A replacement may already own the same key before the next list flush.
                if (!row.Invalid && !_sourceDirty && _index.TryFind(row.Key, out int index) &&
                    ReferenceEquals(_index[index], row.Item))
                {
                    if (_seek != null && EqualityComparer<TKey>.Default.Equals(_seek.Key, row.Key))
                        FinishSeek(false, error);
                    if (index >= _range.First && index < _range.End)
                        awaited = FinishInitial(error);
                }
                Discard(row, error);
                if (awaited) return;
            }
            throw;
        }
        finally
        {
            row.Loading = null;
            cancel.Dispose();
        }
    }

    private void Initialize(Row row, IUINode node)
    {
        row.Node = node;
        _view.SetReady(node, false);
        MvvmExtensions.Scope(node.Node).ListRow = row;
        _setup(node, row.Source);
        if (!Available || row.Invalid || _dirty || _sourceDirty)
        {
            Connection.InvalidateList();
            return;
        }
        if (!_index.TryFind(row.Key, out int index)) return;
        Place(row, _view.Layout, index);
        Assign(row);
    }

    private void Assign(Row row)
    {
        row.Assigning = true;
        try { row.Source.Value = row.Item; }
        finally { row.Assigning = false; }
        if (!Available || row.Invalid) return;
        if (_scope.Previewing) MvvmExtensions.Scope(row.Node!.Node).PrepareRow();
        _view.SetReady(row.Node!, true);
        row.Ready = true;
    }

    private void Recycle(Row row)
    {
        _active.Remove(row.Key);
        row.Ready = false;
        row.Invalid = false;
        row.Item = null;
        row.Key = default!;
        if (row.Node == null)
        {
            row.Loading?.Cancel();
            return;
        }
        try
        {
            _view.SetReady(row.Node, false);
            row.Assigning = true;
            row.Source.Value = null;
            _pool.Push(row);
        }
        catch (Exception error)
        {
            Release(row, error);
            throw;
        }
        finally { row.Assigning = false; }
    }

    private void Discard(Row row, Exception error)
    {
        _active.Remove(row.Key);
        Release(row, error);
    }

    private void Release(Row row, Exception? original = null)
    {
        row.Ready = false;
        if (row.Node == null) return;
        try
        {
            var cleanup = row.Node.DisposeAsync();
            if (!cleanup.IsCompletedSuccessfully) _scope.Observe(cleanup.AsTask());
        }
        catch (Exception error) when (original != null) { UIFailure.AddSecondary(original, error); }
    }

    public Task? PrepareVisible()
    {
        if (!Available) return null;
        // Layout may give a formerly zero-sized viewport its first visible rows.
        // An unchanged viewport keeps its remaining work on the next frame's budget.
        if (!_dirty && !_sourceDirty && (_view.Offset != _offset || _view.ViewportSize != _size))
            Reconcile(afterLayout: true);
        if (CheckReady()) return null;
        return (_initial ??= new()).Task;
    }

    private bool CheckReady()
    {
        if (!Available) return true;
        if (_dirty || _sourceDirty) return false;
        if (_view.Offset != _offset || _view.ViewportSize != _size)
        {
            Connection.InvalidateList();
            return false;
        }
        if (_seek is { Positioned: true } seek && _index.TryFind(seek.Key, out int target) &&
            target >= _range.First && target < _range.End && Find(seek.Key, out _, out _)) FinishSeek(true);
        bool waiting = false;
        for (int i = _range.First; i < _range.End; i++)
        {
            if (_active.TryGetValue(_index.Key(i), out var row) && row.Ready) continue;
            waiting = true;
            break;
        }
        if (!waiting) FinishInitial(null);
        else if (_initial == null && !_scope.Previewing && _scope.Node.State == NodeState.Initializing)
        {
            _initial = new();
            _scope.ObserveCollection(_initial.Task);
        }
        return !waiting;
    }

    public bool Find(TKey key, out IUINode node, out long version)
    {
        _scope.Node.Context.Host.VerifyAccess();
        if (Available && !_sourceDirty && _active.TryGetValue(key, out var row) && row.Ready && !row.Invalid)
        {
            node = row.Node!;
            version = row.Version;
            return true;
        }
        node = null!;
        version = 0;
        return false;
    }

    public void Visit(Action<IUINode, int> visit)
    {
        _scope.Node.Context.Host.VerifyAccess();
        if (!Available || _sourceDirty) return;
        for (int i = _range.First; i < _range.End && Available; i++)
            if (Find(_index.Key(i), out var node, out _)) visit(node, i);
    }

    public Task<bool> ScrollToAsync(TKey key, CancellationToken token)
    {
        _scope.Node.Context.Host.VerifyAccess();
        if (token.IsCancellationRequested) return Task.FromCanceled<bool>(token);
        FinishSeek(false);
        _end = null;
        if (!Available || (!_dirty && !_sourceDirty && !_index.TryFind(key, out _))) return Task.FromResult(false);
        var seek = _seek = new Seek(key);
        if (_index.TryFind(key, out int index) && !_dirty && !_sourceDirty) seek.Item = _index[index];
        if (token.CanBeCanceled)
            seek.Registration = token.Register(() => seek.Result.TrySetCanceled(token));
        Connection.InvalidateList();
        return seek.Result.Task;
    }

    public void Scroll(bool bottom)
    {
        _scope.Node.Context.Host.VerifyAccess();
        FinishSeek(false);
        _end = bottom;
        Connection.InvalidateList();
    }

    private void FinishSeek(bool ready, Exception? failure = null)
    {
        var seek = _seek;
        if (seek == null) return;
        _seek = null;
        seek.Registration.Dispose();
        if (failure == null) seek.Result.TrySetResult(ready);
        else seek.Result.TrySetException(failure);
    }

    // Only the preview request owns its failure. Regular rows report via the MVVM runtime.
    private bool FinishInitial(Exception? error)
    {
        var initial = _initial;
        if (initial == null) return false;
        _initial = null;
        bool preview = _scope.Previewing;
        if (error == null) initial.TrySetResult(true);
        else initial.TrySetException(error);
        return preview;
    }

    public void Suspend()
    {
        Subscribe(null);
        _index.Clear();
        _range = default;
        _extent = float.NaN;
        _sourceDirty = true;
        _end = null;
        FinishSeek(false);
        FinishInitial(null);
        _remove.Clear();
        foreach (var row in _active.Values)
            _remove.Add(row);
        Exception? first = null;
        foreach (var row in _remove)
            try { Recycle(row); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        _remove.Clear();
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    public void Disconnect()
    {
        _view.State.Binding = null;
        while (_pool.Count > 0)
            Release(_pool.Pop());
    }
}
