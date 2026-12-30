using System.Runtime.ExceptionServices;

namespace UIFramework;

internal class PresentationSession(ContainerNode container, UINode node)
{
    internal readonly WeakReference<ContainerNode> Owner = container.OpeningOwner;
    internal readonly UINode Node = node;
    internal bool Ended => EndTask != null;
    internal bool Destroyed, Exiting;
    internal Task? EndTask;
    private readonly TaskCompletionSource<Task> _closed = new();

    internal void End(Task completion)
    {
        if (Ended) return;
        // Normal navigation ends the opening before disposal. A lifetime loss ends it during disposal.
        Destroyed = Node.State == NodeState.Disposing;
        EndTask = completion;
        _closed.SetResult(completion);
    }

    internal async Task WaitForCloseAsync(CancellationToken token)
    {
        if (!token.CanBeCanceled)
        {
            var completion = await _closed.Task;
            await completion;
            return;
        }
        var canceled = new TaskCompletionSource<bool>();
        using (token.Register(() => canceled.TrySetResult(true)))
        {
            await Task.WhenAny(_closed.Task, canceled.Task);
            token.ThrowIfCancellationRequested();
            var completion = await _closed.Task;
            await Task.WhenAny(completion, canceled.Task);
            token.ThrowIfCancellationRequested();
            await completion;
        }
    }
}

/// <summary>A container's serial lane. Only UIKernel advances it.</summary>
internal sealed class ContainerOperations(ContainerNode owner)
{
    internal enum Intent { Other, Close, CloseTo, Back, Open, CloseAll }

    internal abstract class Request(string operation, CancellationToken token, PresentationSession? target, bool allowCached, Intent intent)
    {
        internal long Order;
        internal readonly Intent Kind = intent;
        internal readonly string Operation = operation;
        internal readonly CancellationToken Token = token;
        internal JointClose? Joint;
        internal UIOperation? Result;
        internal readonly PresentationSession? Target = target;
        internal readonly bool AllowCached = allowCached;
        internal UINode.OperationFrame? Caller = UINode.CurrentOperation;
        internal ExecutionContext? Context = ExecutionContext.Capture()
            ?? throw new InvalidOperationException("Container operations require execution context flow.");
        internal readonly HashSet<Request> Dependencies = new();
        internal Request? Predecessor;
        internal UINode? Leaving;
        internal IReadOnlyList<PresentationSession>? Removed;
        internal CancellationTokenRegistration Registration;
        internal Exception? Failure;
        internal OperationCanceledException? LifetimeCancellation;
        internal bool Settled;
        internal abstract Task Completion { get; }
        internal abstract Task InvokeAsync(CancellationToken cancellation);
        internal abstract void Deliver(UIContext ui);
        internal void Release()
        {
            Registration.Dispose();
            for (var frame = Caller; frame != null; frame = frame.Previous)
                frame.Request?.Dependencies.Remove(this);
            Leaving = null;
            Removed = null;
            Dependencies.Clear();
            Predecessor = null;
            Caller = null;
            Context = null;
            LifetimeCancellation = null;
        }
    }

    private sealed class Request<T>(string operation, Func<CancellationToken, Task<T>> action, CancellationToken token,
        PresentationSession? target, bool allowCached, Intent intent) : Request(operation, token, target, allowCached, intent)
    {
        private TaskCompletionSource<bool>? _delivered;
        private Task<T>? _completion;
        private T _value = default!;
        internal override Task Completion => Task;
        internal Task<T> Task => _completion ??= WaitAsync();

        private async Task<T> WaitAsync()
        {
            _delivered = new();
            await _delivered.Task;
            if (Failure != null) ExceptionDispatchInfo.Capture(Failure).Throw();
            return _value;
        }

        internal override async Task InvokeAsync(CancellationToken cancellation)
        {
            _value = await action(cancellation);
        }

        internal override void Deliver(UIContext ui)
        {
            Result?.Finish(Failure == null ? null : ExceptionDispatchInfo.Capture(Failure));
            _delivered?.TrySetResult(true);
            Result?.Resume(ui);
        }
    }

    private static readonly AsyncLocal<Request?> Executing = new();
    internal static Request? ExecutingRequest => Executing.Value;

    // The lost participant's lifetime may be shorter than the container's.
    // Only this cancellation should stay quiet as it reaches the outer request.
    internal static void RecordLifetimeCancellation(Exception error)
    {
        if (error is OperationCanceledException canceled && ExecutingRequest is { } request)
            request.LifetimeCancellation = canceled;
    }

    private readonly List<Request> _incoming = new();
    private readonly List<Request> _pending = new();
    private readonly List<Request> _members = new();
    private int _admitted;
    private Request? _active;
    private CancellationTokenSource? _execution;
    private CancellationToken _commitLifetime;
    private TaskCompletionSource<bool>? _resume, _commit, _notify;
    private UIOperation? _idle;
    private Exception? _failure, _error;
    private bool _stopping, _restart, _validated, _published, _finished, _advancing, _pendingCancellation;
    internal bool Scheduled;
    internal long Order { get; private set; }
    internal ContainerNode Owner => owner;
    internal UINode? Entering { get; private set; }
    internal bool Ready => _validated && _commit != null;
    internal bool MixedClear => _active?.Joint != null;
    internal bool DisplayApplied { get; private set; }
    internal ExceptionDispatchInfo? CommitFailure;
    internal UINode? Leaving => _active?.Leaving;
    internal bool IsBusy => _idle != null;
    internal bool JointPending => _active?.Joint is { Joined: false, Failure: null };
    internal bool JointCanceled => _active?.Token.IsCancellationRequested == true || _commitLifetime.IsCancellationRequested;
    internal IReadOnlyList<PresentationSession>? Removed => _active?.Removed;

    internal bool HasEarlierClear(long order)
    {
        if (_active is { Kind: Intent.CloseAll, Settled: false } && _active.Order < order) return true;
        foreach (var request in _pending)
        {
            if (request.Order >= order) break;
            if (request.Kind == Intent.CloseAll && !request.Settled) return true;
        }
        return false;
    }

    internal void MoveCachedDisplays(UIKernel kernel)
    {
        if (!_validated || _commit == null || _active == null) return;
        if (_active.Removed != null)
        {
            foreach (var entry in _active.Removed)
                if (!entry.Ended) kernel.MoveToCache(entry.Node);
        }
        else if (_active.Kind == Intent.Close) kernel.MoveToCache(_active.Leaving);
    }

    internal Task CurrentTask => _members[0].Completion;
    internal Task WhenIdle => _idle?.AsTask() ?? Task.CompletedTask;

    // A retained page keeps its Lifetime across openings. Stop only the queues
    // below departing pages and reject new child work until this request releases.
    internal async Task StopChildrenAsync(UINode page, IReadOnlyList<PresentationSession>? removed = null)
    {
        // Custom containers may use the protected presentation helper without
        // a queued navigation request. They own their operation lifetime.
        if (_active is not { } request) return;
        request.Leaving = page;
        request.Removed = removed;
        var kernel = owner.Context.Kernel;
        while (true)
        {
            UIOperation? pending = null;
            if (removed == null) pending = kernel.CancelPages(page, out _, request);
            else
            {
                foreach (var entry in removed)
                    if (!entry.Ended) pending = kernel.CancelPages(entry.Node, out _, request) ?? pending;
            }
            if (pending == null) return;
            // The child owns the canceled result. Resume only after its writer
            // has finished restoring the last committed presentation.
            try { await pending; }
            catch (OperationCanceledException) { }
            await ResumeOnFrame();
        }
    }

    internal static UIOperation? StopDescendants(UINode page, Request? request, ref bool revoked)
    {
        List<ContainerOperations>? queues = null;
        void Collect(UINode node)
        {
            if (node is ContainerNode { Queue: { } queue } && (queue.IsBusy || queue._failure != null))
            {
                if (request != null && queue._active is { } child && request.Dependencies.Add(child) &&
                    Reaches(child, request, new HashSet<Request>()))
                    throw new InvalidOperationException("Circular dependency while waiting for a child operation.");
                (queues ??= new()).Add(queue);
            }
            for (int i = 0; i < node.ChildrenCore.Count; i++)
                Collect(node.ChildrenCore[i]);
        }

        Collect(page);
        if (queues == null) return null;
        // Signal every descendant before waiting. One child may depend on another.
        UIOperation? pending = null;
        foreach (var queue in queues)
        {
            foreach (var child in queue._pending)
                queue.Settle(child, new OperationCanceledException(child.Token));
            queue._pending.Clear();
            queue._restart = false;
            if (!queue._validated && queue._execution is { IsCancellationRequested: false })
            {
                revoked = true;
                page.Context.CancelAndReport(queue._execution, "Stop child operation");
            }
            queue.RetireIfIdle();
            pending = queue._idle ?? pending;
        }
        if (pending == null)
            foreach (var queue in queues)
                if (queue._failure != null) ExceptionDispatchInfo.Capture(queue._failure).Throw();
        return pending;
    }

    internal static bool Departing(UINode node)
    {
        if (node.Parent is not ContainerNode parent || parent.Queue?._active is not { } request) return false;
        if (request.Leaving == node) return true;
        if (request.Removed is { } removed)
            for (int i = 1; i < removed.Count; i++)
                if (removed[i].Node == node) return true;
        return false;
    }

    internal void Block(Exception failure)
    {
        _failure ??= failure;
    }

    internal Task<T> Enqueue<T>(string operation, Func<CancellationToken, Task<T>> action,
        CancellationToken token, bool allowCached, PresentationSession? target = null, Intent intent = Intent.Other)
    {
        return QueueRequest(operation, action, token, allowCached, target, intent).Task;
    }

    internal UIOperation EnqueueOperation(string operation, Func<CancellationToken, Task<bool>> action,
        CancellationToken token, bool allowCached = false, PresentationSession? target = null, Intent intent = Intent.Other,
        JointClose? joint = null)
    {
        var request = QueueRequest(operation, action, token, allowCached, target, intent);
        request.Joint = joint;
        return request.Result = new UIOperation();
    }

    private Request<T> QueueRequest<T>(string operation, Func<CancellationToken, Task<T>> action,
        CancellationToken token, bool allowCached, PresentationSession? target, Intent intent)
    {
        var ui = owner.Context;
        ui.Host.VerifyAccess();
        if (ui.Host is not IUIFrameHost)
            throw new InvalidOperationException("Container requests require a UI frame host.");
        if (_stopping || ui.Root.State != NodeState.Ready)
            throw new ObjectDisposedException(owner.Name);
        var request = new Request<T>(operation, action, token, target, allowCached, intent) { Order = ui.Kernel.NextRegisteredOrder() };
        _incoming.Add(request);
        _idle ??= new UIOperation();
        ui.Kernel.WakeRegistered(this);
        return request;
    }

    // No callbacks during collection. Anything enqueued after the swap waits for the next frame.
    internal void Collect()
    {
        Scheduled = false;
        _admitted = _pending.Count;
        foreach (var request in _incoming)
        {
            request.Predecessor = _pending.LastOrDefault() ?? _active;
            _pending.Add(request);
        }
        _incoming.Clear();
        Order = _active?.Order ?? _pending.FirstOrDefault()?.Order ?? 0;
    }

    private void Wake()
    {
        owner.Context.Kernel.WakeRegistered(this);
    }

    private void Cancel()
    {
        _pendingCancellation = true;
        Wake();
    }

    private bool Admit(Request request)
    {
        // Requests from a child's cancellation callbacks still enter through the
        // next frame, but cannot restart work while the parent is draining it.
        if (owner.Context.Kernel.IsDeparting(owner)) return false;
        if (request.Token.IsCancellationRequested) _pendingCancellation = true;
        else if (request.Token.CanBeCanceled)
            request.Registration = ((IUIFrameHost)owner.Context.Host).RegisterCancellation(request.Token, Cancel);
        for (var frame = request.Caller; frame != null; frame = frame.Previous)
        {
            if (!frame.Active || frame.Request is not { } caller || caller.Settled) continue;
            for (var node = frame.Node; node != null; node = node.Parent)
                if (ReferenceEquals(node, owner))
                    throw new InvalidOperationException($"Reentrant structural operation on {owner.Name} from an active lifecycle or operation.");
            if (Reaches(request, caller, new HashSet<Request>()))
                throw new InvalidOperationException($"Circular container operation dependency while requesting {request.Operation} on {owner.Name}.");
            caller.Dependencies.Add(request);
        }
        return true;
    }

    private static bool Reaches(Request request, Request target, HashSet<Request> visited)
    {
        if (!visited.Add(request)) return false;
        if (ReferenceEquals(request, target)) return true;
        if (request.Predecessor != null && Reaches(request.Predecessor, target, visited)) return true;
        return request.Dependencies.Any(next => Reaches(next, target, visited));
    }

    internal void Advance()
    {
        if (_stopping) return;
        _advancing = true;
        try
        {
            for (var i = _admitted; i < _pending.Count; i++)
            {
                var request = _pending[i];
                try
                {
                    if (!Admit(request))
                        Settle(request, new OperationCanceledException(request.Token));
                    else if (!request.Token.IsCancellationRequested && request.Kind == Intent.CloseAll)
                    {
                        SupersedeOpens(i);
                        i = _pending.IndexOf(request);
                    }
                }
                catch (Exception error)
                {
                    owner.ReportFailure(error, request.Operation);
                    Settle(request, error);
                }
                if (request.Settled)
                {
                    _pending.RemoveAt(i);
                    CancelReturns(i--);
                }
            }
            if (_finished) Finish();
            while (_active == null && _pending.Count > 0)
            {
                if (owner is ModalContainerNode modal && _pending[0].Kind == Intent.Open &&
                    owner.Context.Kernel.HasEarlierClear(modal, _pending[0].Order)) break;
                _active = _pending[0];
                _pending.RemoveAt(0);
                _members.Add(_active);
                if (!_active.Token.IsCancellationRequested || _active.Kind == Intent.CloseTo)
                    JoinCloses();
                if (!Reconcile()) continue;
                Start();
                break;
            }
            if (_active != null && !_validated && !_finished)
            {
                JoinCloses();
                Reconcile();
            }
            if (_pendingCancellation)
            {
                _pendingCancellation = false;
                for (int i = _pending.Count - 1; i >= 0; i--)
                {
                    var request = _pending[i];
                    if (!request.Token.IsCancellationRequested) continue;
                    Settle(request, new OperationCanceledException(request.Token));
                    _pending.RemoveAt(i);
                    CancelReturns(i);
                }
            }
            if (_finished) Finish();
            RetireIfIdle();
        }
        finally { _advancing = false; }
    }

    private void SupersedeOpens(int before)
    {
        for (int i = before - 1; i >= 0; i--)
        {
            var request = _pending[i];
            if (request.Kind != Intent.Open) continue;
            _pending.RemoveAt(i);
            Settle(request, new OperationCanceledException(request.Token));
            CancelReturns(i);
        }
        if (_active?.Kind != Intent.Open || _validated || _published) return;
        owner.Context.CancelAndReport(_execution, "Cancel pending opening");
    }

    // A targetless return depends on its predecessor's structural outcome.
    // A targeted request or new open starts a separate chain.
    private void CancelReturns(int index)
    {
        while (index < _pending.Count && _pending[index].Kind == Intent.Back)
        {
            var request = _pending[index];
            _pending.RemoveAt(index);
            Settle(request, new OperationCanceledException(request.Token));
        }
        if (index < _pending.Count)
            _pending[index].Predecessor = index == 0 ? _active : _pending[index - 1];
    }

    private void JoinCloses()
    {
        var active = _active!;
        if (active.Kind == Intent.Other || active.Target == null || _execution?.IsCancellationRequested == true) return;
        while (_pending.Count > 0)
        {
            var next = _pending[0];
            if (next.Kind != Intent.Close || next.Target == null) return;
            if (active.Kind == Intent.Close)
            {
                if (!ReferenceEquals(active.Target, next.Target)) return;
            }
            else if (!((ModalContainerNode)owner).Above(active.Target, next.Target)) return;
            _members.Add(next);
            _pending.RemoveAt(0);
        }
    }

    // Cancellation belongs to each caller. The execution token only stops playback
    // when no request needs it or a different target must be prepared.
    private bool Reconcile()
    {
        var active = _active!;
        if (_restart || _execution?.IsCancellationRequested == true) return false;
        if (_execution != null && !_members.Exists(member => !member.Token.IsCancellationRequested))
        {
            // The final waiters observe a fully restored presentation, including input.
            owner.Context.CancelAndReport(_execution, "Cancel container operation");
            return false;
        }
        for (int i = _members.Count - 1; i >= 0; i--)
        {
            var member = _members[i];
            if (!member.Token.IsCancellationRequested) continue;
            _members.RemoveAt(i);
            Settle(member, new OperationCanceledException(member.Token));
        }
        if (_members.Count != 0 && (active.Kind != Intent.CloseTo || !active.Token.IsCancellationRequested ||
            ((ModalContainerNode)owner).CoversRange(active.Target!, _members))) return true;
        _restart = _members.Count != 0;
        if (_execution != null) owner.Context.CancelAndReport(_execution, "Cancel container operation");
        else Finish();
        return false;
    }

    private void Start()
    {
        var request = _active!;
        try
        {
            owner.Context.VerifyStructure();
            if (_failure != null) ExceptionDispatchInfo.Capture(_failure).Throw();
            if (owner.State != NodeState.Ready || owner.IsCached && !request.AllowCached)
                throw new InvalidOperationException($"Container {owner.Name} is not available.");
            var tokens = new List<CancellationToken>();
            for (UINode? node = owner; node != null; node = node.Parent)
                tokens.Add(node.Lifetime);
            _execution = CancellationTokenSource.CreateLinkedTokenSource(tokens.ToArray());
            // Mono also captures a copy of the synchronization context. Keep
            // continuations on this exact frame pump across publication barriers.
            var pump = SynchronizationContext.Current;
            ExecutionContext.Run(request.Context!, state =>
            {
                var previous = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(pump);
                try
                {
                    Executing.Value = request;
                    _ = ExecuteAsync(request, _execution.Token);
                }
                finally { SynchronizationContext.SetSynchronizationContext(previous); }
            }, null);
        }
        catch (Exception error)
        {
            owner.ReportFailure(error, request.Operation);
            _error = error;
            _finished = true;
        }
    }

    private async Task ExecuteAsync(Request request, CancellationToken token)
    {
        try { await request.InvokeAsync(token); }
        catch (Exception error)
        {
            _error = error;
            if (!UIFailure.IsCancellation(error, token, _stopping || request.Target?.Destroyed == true))
                owner.ReportFailure(error, request.Operation);
        }
        _finished = true;
        if (_stopping) Finish();
        else if (!_advancing) Wake();
    }

    internal void Prepare()
    {
        _advancing = true;
        try
        {
            Resume();
            if (_finished) Finish();
        }
        finally { _advancing = false; }
    }

    internal Task ResumeOnFrame()
    {
        return _advancing ? Task.CompletedTask : AwaitPreparation(nextFrame: true);
    }

    internal Task AwaitPreparation(bool nextFrame)
    {
        if (_stopping) return Task.CompletedTask;
        _resume = new TaskCompletionSource<bool>();
        if (nextFrame) Wake();
        return _resume.Task;
    }

    private void Resume()
    {
        var resume = _resume;
        _resume = null;
        resume?.TrySetResult(true);
    }

    internal Task ReadyToCommit(UINode? target = null, CancellationToken lifetime = default)
    {
        if (_stopping) throw new OperationCanceledException();
        Entering = target;
        _commitLifetime = lifetime;
        _commit = new TaskCompletionSource<bool>();
        if (_active?.Joint is { } joint)
        {
            joint.Prepared.Finish(null);
            joint.Prepared.Resume(owner.Context);
        }
        if (!_advancing) Wake();
        return _commit.Task;
    }

    internal Task ReadyToNotify()
    {
        _published = true;
        if (_stopping) return Task.CompletedTask;
        _notify = new TaskCompletionSource<bool>();
        if (!_advancing) Wake();
        return _notify.Task;
    }

    internal void Validate()
    {
        if (_commit == null || _stopping) return;
        _validated = Reconcile() && !_commitLifetime.IsCancellationRequested && !JointPending;
    }

    internal void Publish()
    {
        if (_commit == null || !_stopping && JointPending && !JointCanceled && _execution?.IsCancellationRequested != true) return;
        var commit = _commit;
        _commit = null;
        Entering = null;
        _commitLifetime = default;
        _advancing = true;
        try
        {
            if (_active?.Joint?.Failure is { } jointError) commit.TrySetException(jointError.SourceException);
            else if (CommitFailure != null) commit.TrySetException(CommitFailure.SourceException);
            else
            {
                DisplayApplied = _validated;
                commit.TrySetResult(true);
            }
        }
        finally { _advancing = false; }
    }

    internal void Notify()
    {
        var notify = _notify;
        _notify = null;
        _advancing = true;
        try
        {
            notify?.TrySetResult(true);
            if (_finished) Finish();
        }
        finally { _advancing = false; }
    }

    private void Settle(Request request, Exception? error)
    {
        if (request.Settled) return;
        if (error != null && request.Joint is { Joined: false, Failure: null } joint) joint.Fail(error);
        request.Settled = true;
        request.Failure = error;
        if (!ReferenceEquals(request, _active)) request.Release();
        if (request.Kind == Intent.CloseAll && owner is ModalContainerNode modal)
            owner.Context.Kernel.WakeModalOpen(modal);
        owner.Context.Kernel.CompleteRegistered(request);
    }

    private void Finish()
    {
        if (_active == null) return;
        if (_active.Settled) _active.Release();
        _active = null;
        if (_restart && !_stopping && (_error == null || _error is OperationCanceledException))
            _pending.InsertRange(0, _members);
        else
        {
            if (!_published && (_error != null || _members.Count == 0)) CancelReturns(0);
            foreach (var request in _members)
                Settle(request, _error);
        }
        _members.Clear();
        _execution?.Dispose();
        _execution = null;
        _error = null;
        CommitFailure = null;
        DisplayApplied = false;
        _finished = _restart = _validated = _published = false;
        if (_pending.Count != 0) Wake();
        RetireIfIdle();
    }

    private void RetireIfIdle()
    {
        if (_active != null || _pending.Count != 0 || _incoming.Count != 0 || _idle == null) return;
        var idle = _idle;
        _idle = null;
        owner.Context.Kernel.RetireRegistered(this);
        idle.Finish(null);
        idle.Resume(owner.Context);
    }

    internal void Shutdown()
    {
        if (_stopping) return;
        _stopping = true;
        var error = new OperationCanceledException();
        foreach (var request in _incoming) Settle(request, error);
        _incoming.Clear();
        foreach (var request in _pending) Settle(request, error);
        _pending.Clear();
        if (!_validated) owner.Context.CancelAndReport(_execution, "Stop container operation");
        Resume();
        Publish();
        Notify();
        RetireIfIdle();
    }
}
