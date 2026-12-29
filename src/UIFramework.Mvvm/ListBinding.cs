using System.Collections.Specialized;
using System.Runtime.ExceptionServices;

namespace UIFramework.Mvvm;

internal interface IListRow
{
    bool Assigning { get; }
    bool HasItem { get; }
    bool IsSerialized { get; }
    BindingScope ParentScope { get; }
    bool CanInteract { get; }
}

internal sealed class ListBinding<T, TKey> : IListBinding, IListRows<TKey> where T : class where TKey : notnull
{
    private sealed class Subscription : IDisposable
    {
        internal IListBinding? Binding;

        public void Dispose()
        {
            Binding?.Connection.Dispose();
        }
    }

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
        public bool IsSerialized => owner._serializedSource != null;
        public BindingScope ParentScope => owner._scope;
        public bool CanInteract => Ready && !Invalid && owner.Available && !owner.SourceDirty;
    }

    private sealed class Seek(TKey key, T item, float offset)
    {
        internal readonly TKey Key = key;
        internal readonly T Item = item;
        internal float ExpectedOffset = offset;
        internal bool Positioned;
        internal readonly TaskCompletionSource<bool> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationTokenRegistration Registration;
    }

    private readonly BindingScope _scope;
    private readonly IListViewport _view;
    private readonly BindingScope.ListSource? _serializedSource;
    private readonly Func<BindingScope.TypedConnection, IReadOnlyList<T>?> _read;
    private readonly Action<IUINode, BindingSource<T>> _setup;
    private readonly ListIndex<T, TKey> _index;
    private readonly Dictionary<TKey, Row> _active = new();
    private readonly List<Row> _rows = new();
    private readonly Stack<Row> _pool = new();
    private IReadOnlyList<T>? _items;
    private NotifyCollectionChangedEventHandler? _changed;
    private Action<ListEdit>? _edited;
    private ListRange _range;
    private float _size, _offset;
    private int _remainingBudget;
    private readonly UIFrameClock? _clock;
    private readonly Action _fillBuffer;
    private Subscription? _subscription;
    private bool _bufferQueued;
    private Seek? _seek;
    private bool? _end;
    private int _sourceChanges = 1;
    private float _extent = float.NaN;
    private TaskCompletionSource<bool>? _initial;
    public BindingScope.TypedConnection Connection
    {
        get;
        set
        {
            field = value;
            _view.State.Binding = this;
            if (_serializedSource != null) _serializedSource.Path.Changed += value.InvalidateSource;
            if (_clock != null) value.Runtime.AttachList(_clock);
        }
    } = null!;
    private bool SourceDirty => _sourceChanges != 0;
    private bool Available => !Connection.Disposed && !_scope.Hidden && !_scope.Dormant;

    internal ListBinding(BindingScope scope, IListViewport view, Func<BindingScope.TypedConnection, IReadOnlyList<T>?> read,
        Func<T, TKey> key, Action<IUINode, BindingSource<T>> setup, BindingScope.ListSource? serializedSource = null)
    {
        _scope = scope;
        _clock = (scope.Node.Context.Host as IUIFrameHost)?.Clock;
        _fillBuffer = FillBuffer;
        _view = view;
        _read = read;
        _setup = setup;
        _serializedSource = serializedSource;
        _index = new(key);
    }

    internal IDisposable Bind(BindingScope.BindingMember source)
    {
        // A caller can keep the handle after the viewport or owning node disconnects.
        var subscription = new Subscription { Binding = this };
        _subscription = subscription;
        _scope.Connect([source], BindingUpdateTiming.EndOfFrame, Update, list: this);
        return subscription;
    }

    public void SourceChanged()
    {
        _sourceChanges++;
        if (_seek == null) return;
        // A collection can change and change back before the next presentation.
        try
        {
            if (!ReferenceEquals(_items, _read(Connection))) FinishSeek(false);
        }
        catch (Exception error)
        {
            FinishSeek(false, error);
            throw;
        }
    }

    private void Subscribe(IReadOnlyList<T>? items)
    {
        if (ReferenceEquals(_items, items)) return;
        _index.Invalidate();
        if (_items != null)
        {
            if (_items is IListEditSource edits) edits.Edited -= _edited;
            else if (_items is INotifyCollectionChanged old) old.CollectionChanged -= _changed;
            FinishSeek(false);
        }
        _items = items;
        _changed = null;
        _edited = null;
        if (items is IListEditSource editsSource) Listen(editsSource);
        else if (items is INotifyCollectionChanged source) Listen(source);
    }

    private void Listen(IListEditSource source)
    {
        Action<ListEdit>? handler = null;
        handler = edit =>
        {
            if (!ReferenceEquals(_edited, handler)) return;
            _scope.Node.Context.Host.VerifyAccess();
            _index.Include(edit.First, edit.End);
            if (edit.Reset) InvalidateRows();
            else if (edit.Removed != null) InvalidateRow(edit.Removed);
            Connection.InvalidateList();
        };
        _edited = handler;
        source.Edited += handler;
    }

    private void Listen(INotifyCollectionChanged source)
    {
        // An event invocation can outlive its subscription, even across A -> B -> A.
        NotifyCollectionChangedEventHandler? handler = null;
        handler = (sender, change) =>
        {
            if (ReferenceEquals(handler, _changed)) Changed(sender, change);
        };
        _changed = handler;
        source.CollectionChanged += handler;
    }

    private void Changed(object? sender, NotifyCollectionChangedEventArgs change)
    {
        if (!ReferenceEquals(sender, _items)) return;
        _scope.Node.Context.Host.VerifyAccess();
        _index.Invalidate(change);
        // A removal must invalidate a captured press even if the same VM is reinserted before repaint.
        if (change.Action == NotifyCollectionChangedAction.Reset) InvalidateRows();
        else if (change.Action != NotifyCollectionChangedAction.Move && change.OldItems != null)
        {
            for (int i = 0; i < change.OldItems.Count; i++)
                InvalidateRow(change.OldItems[i]);
        }
        Connection.InvalidateList();
    }

    private void InvalidateRows()
    {
        FinishSeek(false);
        foreach (var row in _active.Values)
            row.Invalid = true;
    }

    private void InvalidateRow(object? removed)
    {
        if (_seek != null && ReferenceEquals(removed, _seek.Item)) FinishSeek(false);
        foreach (var row in _active.Values)
            if (ReferenceEquals(removed, row.Item)) row.Invalid = true;
    }

    internal void Update(BindingScope.TypedConnection binding)
    {
        if (!Available) return;
        try
        {
            int changes = _sourceChanges;
            var items = _read(binding);
            Subscribe(binding.Ready ? items : null);
            if (_index.Dirty) _index.Refresh(_items);
            // Keep the previous source inert until validation succeeds without another edit.
            if (_index.Dirty || changes != _sourceChanges) return;
            _sourceChanges = 0;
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
            // A player scroll takes precedence even before the first positioning pass.
            if (seek.Result.Task.IsCompleted || offset != seek.ExpectedOffset ||
                !_index.TryFind(seek.Key, out int index) || !ReferenceEquals(_index[index], seek.Item))
                FinishSeek(false);
            else if (size > 0)
            {
                offset = layout.ScrollTo(index, _index.Count, size);
                seek.Positioned = true;
            }
        }
        int budget = afterLayout ? _remainingBudget : layout.Budget;
        _range = layout.Range(_index.Count, offset, size);
        if (_view.Offset != _range.Offset) _view.Offset = _range.Offset;
        _offset = _view.Offset;
        if (_seek != null) _seek.ExpectedOffset = _offset;
        _size = size;

        // Retained cards must move even if an earlier gap exhausts the creation budget.
        // Recycle and Discard both remove from the active set.
        _rows.Clear();
        _rows.AddRange(_active.Values);
        foreach (var row in _rows)
        {
            if (!_index.TryFind(row.Key, out int index) || index < _range.Start || index >= _range.Limit ||
                row.Invalid || !ReferenceEquals(row.Item, _index[index]))
            {
                Recycle(row);
                continue;
            }
            if (!row.Ready) continue;
            try { Place(row, layout, index); }
            catch (Exception error)
            {
                Discard(row, error);
                if (index >= _range.First && index < _range.End) throw;
                _scope.Observe(Task.FromException(error));
            }
        }
        _rows.Clear();

        bool visible = Fill(layout, _range.First, _range.End, ref budget);
        if (!Available) return;
        _remainingBudget = budget;
        if (!visible) Connection.InvalidateList();
        else if (!_bufferQueued && (_range.Start < _range.First || _range.End < _range.Limit))
        {
            _bufferQueued = _clock?.Defer(_fillBuffer) == true;
            if (!_bufferQueued) FillBuffer();
        }
        CheckReady();
    }

    private void FillBuffer()
    {
        _bufferQueued = false;
        if (!Available || _index.Dirty || SourceDirty) return;
        bool before = Buffer(_range.Start, _range.First);
        bool after = Buffer(_range.End, _range.Limit);
        if (!before || !after) Connection.InvalidateList();
    }

    private bool Buffer(int start, int end)
    {
        if (start == end) return true;
        try { return Fill(_view.Layout, start, end, ref _remainingBudget, _clock); }
        catch (Exception error)
        {
            // Report failures through the same path as async creation without failing visible rows.
            _scope.Observe(Task.FromException(error));
            return true;
        }
    }

    private bool Fill(ListLayout layout, int start, int end, ref int budget, UIFrameClock? clock = null)
    {
        for (int i = start; i < end; i++)
        {
            if (!Available || _index.Dirty || SourceDirty) return false;
            var key = _index.Key(i);
            if (!_active.TryGetValue(key, out var row))
            {
                if (_pool.Count == 0 && budget == 0) return false;
                if (clock != null && !clock.HasTime()) return false;
                row = _pool.Count > 0 ? _pool.Pop() : new Row(this);
                row.Key = key;
                row.Item = _index[i];
                row.Version = ++_view.State.Version;
                _active.Add(key, row);
                if (row.Node == null)
                {
                    budget--;
                    try { Start(row); }
                    finally { clock?.EndStep(); }
                    continue;
                }
            }
            if (row.Node == null || (row.Ready && !_scope.Previewing)) continue;
            try
            {
                if (!row.Ready)
                {
                    Place(row, layout, i);
                    Assign(row);
                }
                else MvvmExtensions.Scope(row.Node.Node).PrepareRow();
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
                long version = row.Version;
                bool awaited = FailRow(row, error);
                // Failing the opening can synchronously recycle its rows.
                if (row.Item != null && row.Version == version) Discard(row, error);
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

    private bool FailRow(Row row, Exception error)
    {
        if (row.Invalid || (_initial == null && _seek == null)) return false;
        try
        {
            // A replacement already ended its own seek. A player scroll can still precede this receipt.
            if (_seek is { } seek && ReferenceEquals(seek.Item, row.Item))
                FinishSeek(false, _view.Offset == seek.ExpectedOffset ? error : null);
            if (_initial == null || (SourceDirty && !ReferenceEquals(_items, _read(Connection)))) return false;
            if (!ReferenceEquals(CurrentItem(row.Key, out int index), row.Item)) return false;
            var range = _view.Layout.Range(_items!.Count, _view.Offset, _view.ViewportSize);
            if (index < range.First || index >= range.End) return false;
        }
        catch (Exception check)
        {
            UIFailure.AddSecondary(error, check);
            FinishSeek(false, error);
        }
        return FinishInitial(error);
    }

    private void Initialize(Row row, IUINode node)
    {
        row.Node = node;
        _view.SetReady(node, false);
        MvvmExtensions.Scope(node.Node).ListRow = row;
        _setup(node, row.Source);
        if (!Available || row.Invalid || _index.Dirty || SourceDirty)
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
        if (!_index.Dirty && !SourceDirty && (_view.Offset != _offset || _view.ViewportSize != _size))
            Reconcile(afterLayout: true);
        if (CheckReady()) return null;
        return (_initial ??= new()).Task;
    }

    private bool CheckReady()
    {
        if (!Available) return true;
        if (_index.Dirty || SourceDirty) return false;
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
        if (Available && !SourceDirty && _active.TryGetValue(key, out var row) && row.Ready && !row.Invalid)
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
        if (!Available || SourceDirty) return;
        for (int i = _range.First; i < _range.End && Available; i++)
            if (Find(_index.Key(i), out var node, out _)) visit(node, i);
    }

    private T? CurrentItem(TKey key, out int index)
    {
        if (!_index.Dirty) return _index.TryFind(key, out index) ? _index[index] : null;
        index = -1;
        return _items == null ? null : _index.FindPending(_items, key, out index);
    }

    public Task<bool> ScrollToAsync(TKey key, CancellationToken token)
    {
        _scope.Node.Context.Host.VerifyAccess();
        if (token.IsCancellationRequested) return Task.FromCanceled<bool>(token);
        FinishSeek(false);
        _end = null;
        if (!Available) return Task.FromResult(false);
        // Observe the requested collection now so removal/reinsertion before the next flush
        // invalidates this exact item, and late events from the previous collection cannot.
        if (SourceDirty) Subscribe(_read(Connection));
        var item = CurrentItem(key, out _);
        if (item == null) return Task.FromResult(false);
        var seek = _seek = new Seek(key, item, _view.Offset);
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
        Exception? first = null;
        try { _serializedSource?.Suspend(); } catch (Exception error) { first = error; }
        Subscribe(null);
        _index.Clear();
        _range = default;
        _extent = float.NaN;
        _sourceChanges++;
        _end = null;
        FinishSeek(false);
        FinishInitial(null);
        _rows.Clear();
        _rows.AddRange(_active.Values);
        foreach (var row in _rows)
            try { Recycle(row); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        _rows.Clear();
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    public void Disconnect()
    {
        if (_subscription != null) _subscription.Binding = null;
        _view.State.Binding = null;
        _view.State.IsPreview = false;
        Exception? first = null;
        try { _serializedSource?.Path.Dispose(); } catch (Exception error) { first = error; }
        while (_pool.Count > 0)
            try { Release(_pool.Pop()); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        try { if (_clock != null) Connection.Runtime.DetachList(_clock); }
        catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }
}
