using System.Runtime.ExceptionServices;

namespace UIFramework;

internal class PresentationSession(ContainerNode container, UINode node)
{
    internal readonly Guid ContainerId = container.Id;
    internal readonly UINode Node = node;
    internal bool Ended;
    internal int PendingExits;
    internal object? ExitFocus;
    internal Task? EndTask, CloseTask;
    private readonly TaskCompletionSource<Task> _closed = new();

    internal void End(Task completion)
    {
        if (Ended) return;
        Ended = true; EndTask = completion;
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

/// <summary>UI-thread FIFO, with request-local completion and active-call dependencies.</summary>
internal sealed class ContainerOperations(ContainerNode owner)
{
    internal abstract class Request
    {
        internal UINode.OperationFrame? Caller = UINode.CurrentOperation;
        internal ExecutionContext? Context = ExecutionContext.Capture()
            ?? throw new InvalidOperationException("Container operations require execution context flow.");
        internal readonly HashSet<Request> Dependencies = new();
        internal Request? Predecessor;
        internal UINode? Leaving;
        internal IReadOnlyList<PresentationSession>? Removed;
        internal readonly CancellationTokenSource Cancellation;
        internal readonly CancellationToken Token;
        internal CancellationTokenRegistration Registration;
        internal volatile bool Started;
        internal abstract Task Completion { get; }
        internal abstract Task InvokeAsync();
        internal abstract void Fail(Exception error);
        internal abstract void Complete(Exception? error);
        protected Request(CancellationTokenSource cancellation) { Cancellation = cancellation; Token = cancellation.Token; }
        internal void Release()
        {
            Registration.Dispose(); Cancellation.Dispose();
            for (var frame = Caller; frame != null; frame = frame.Previous) frame.Request?.Dependencies.Remove(this);
            Leaving = null;
            Removed = null;
            Dependencies.Clear(); Predecessor = null; Caller = null; Context = null;
        }
    }
    private sealed class Result<T>(T value, Exception? error)
    { internal readonly T Value = value; internal readonly Exception? Error = error; }
    private sealed class Request<T> : Request
    {
        private readonly Func<CancellationToken, Task<T>> _action;
        private readonly TaskCompletionSource<Result<T>> _result = new();
        private readonly Task<T> _completion;
        private T _value = default!;
        internal Request(Func<CancellationToken, Task<T>> action, CancellationTokenSource cancellation) : base(cancellation)
        { _action = action; _completion = WaitAsync(); }
        internal override Task Completion => _completion;
        internal Task<T> Task => _completion;
        private async Task<T> WaitAsync()
        {
            var result = await _result.Task;
            if (result.Error != null) ExceptionDispatchInfo.Capture(result.Error).Throw();
            return result.Value;
        }
        internal override async Task InvokeAsync() { Token.ThrowIfCancellationRequested(); _value = await _action(Token); }
        internal override void Complete(Exception? error) => _result.TrySetResult(new Result<T>(_value, error));
        internal override void Fail(Exception error) => _result.TrySetResult(new Result<T>(default!, error));
    }
    private static readonly AsyncLocal<Request?> Executing = new();
    internal static Request? ExecutingRequest => Executing.Value;
    private readonly Queue<Request> _pending = new();
    private Request? _active;
    private bool _draining;
    private Exception? _failure;
    private TaskCompletionSource<bool>? _idle;
    private Task? _drain;
    internal bool IsBusy => _draining;
    internal Task CurrentTask => _active!.Completion;
    internal Task WhenIdle => _draining ? _idle!.Task : _drain ?? Task.CompletedTask;

    // A retained page keeps its Lifetime across openings. Stop only the queues
    // below departing pages and reject new child work until this request releases.
    internal async Task StopChildrenAsync(UINode page, IReadOnlyList<PresentationSession>? removed = null)
    {
        // Custom containers may use the protected presentation helper without
        // a queued navigation request. They own their operation lifetime.
        if (_active is not { } request) return;
        request.Leaving = page;
        request.Removed = removed;
        List<ContainerOperations>? queues = null;
        void Collect(UINode node)
        {
            if (node is ContainerNode { Queue: { } queue } && (queue.IsBusy || queue._failure != null))
            {
                if (queue._active is { } child)
                {
                    if (Reaches(child, request, new HashSet<Request>()))
                        throw new InvalidOperationException("Circular dependency while waiting for a child operation.");
                    request.Dependencies.Add(child);
                }
                (queues ??= new()).Add(queue);
            }
            for (int i = 0; i < node.ChildrenCore.Count; i++)
                Collect(node.ChildrenCore[i]);
        }

        if (removed == null) Collect(page);
        else
            for (int i = 0; i < removed.Count; i++)
                Collect(removed[i].Node);
        if (queues == null) return;

        // A writer may be awaiting another queue. Release pending callers and
        // signal all writers before waiting for any one of them to finish.
        foreach (var queue in queues)
        {
            while (queue._pending.Count != 0)
            {
                var pending = queue._pending.Dequeue();
                pending.Release();
                pending.Fail(new OperationCanceledException(pending.Token));
            }
            try { queue._active?.Cancellation.Cancel(); }
            catch (Exception error) { owner.Context.Report(error, "Stop child operation"); }
        }
        foreach (var queue in queues)
            await queue.WhenIdle;
        foreach (var queue in queues)
            if (queue._failure != null) ExceptionDispatchInfo.Capture(queue._failure).Throw();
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

    internal void Block(Exception failure) => _failure ??= failure;
    internal void Verify(bool allowCached = false)
    {
        owner.Context.Host.VerifyAccess(); owner.Context.VerifyMutation();
        owner.Context.VerifyStructure();
        if (_failure != null) ExceptionDispatchInfo.Capture(_failure).Throw();
        for (UINode? node = owner; node != null; node = node.Parent)
        {
            if (node.State is NodeState.Disposing or NodeState.Disposed)
                throw new ObjectDisposedException(node.Name);
            if (Departing(node)) throw new OperationCanceledException();
        }
        if (owner.State != NodeState.Ready || owner.IsCached && !allowCached)
            throw new InvalidOperationException($"Container {owner.Name} is not available.");
        for (var frame = UINode.CurrentOperation; frame != null; frame = frame.Previous)
            if (frame.Active)
                for (var node = frame.Node; node != null; node = node.Parent)
                    if (ReferenceEquals(node, owner))
                        throw new InvalidOperationException($"Reentrant structural operation on {owner.Name} from an active lifecycle or operation.");
    }
    internal Task<T> Enqueue<T>(string operation, Func<CancellationToken, Task<T>> action, CancellationToken token, bool allowCached)
    {
        Request<T>? request = null;
        try
        {
            Verify(allowCached); token.ThrowIfCancellationRequested();
            var tokens = new List<CancellationToken> { token };
            for (UINode? node = owner; node != null; node = node.Parent) tokens.Add(node.Lifetime);
            request = new Request<T>(action, CancellationTokenSource.CreateLinkedTokenSource(tokens.ToArray()));
            request.Predecessor = _pending.LastOrDefault() ?? _active;
            var callers = new HashSet<Request>();
            for (var frame = request.Caller; frame != null; frame = frame.Previous)
                if (frame.Active && frame.Request is { } caller && !caller.Completion.IsCompleted) callers.Add(caller);
            foreach (var caller in callers)
            {
                if (Reaches(request, caller, new HashSet<Request>()))
                    throw new InvalidOperationException($"Circular container operation dependency while requesting {operation} on {owner.Name}.");
                caller.Dependencies.Add(request);
            }
            var queued = request;
            request.Registration = request.Token.Register(() =>
            { if (!queued.Started) queued.Fail(new OperationCanceledException(queued.Token)); });
            _pending.Enqueue(request);
            if (!_draining)
            { _draining = true; _idle = new TaskCompletionSource<bool>(); _drain = DrainAsync(); }
            return request.Task;
        }
        catch (Exception error)
        {
            owner.ReportFailure(error, $"Submit {operation} {owner.Name}");
            if (request != null) { request.Fail(error); request.Release(); return request.Task; }
            return ThrowAsync<T>(error);
        }
    }
    private static async Task<T> ThrowAsync<T>(Exception error)
    { await Task.CompletedTask; ExceptionDispatchInfo.Capture(error).Throw(); return default!; }
    private static bool Reaches(Request request, Request target, HashSet<Request> visited)
    {
        if (!visited.Add(request)) return false;
        if (request.Completion.IsCompleted)
            return request.Predecessor != null && Reaches(request.Predecessor, target, visited);
        if (ReferenceEquals(request, target)) return true;
        if (request.Predecessor != null && Reaches(request.Predecessor, target, visited)) return true;
        return request.Dependencies.Any(next => Reaches(next, target, visited));
    }
    // Requests observe their own outcome; disposal also observes an unexpected drain failure.
    private async Task DrainAsync()
    {
        var idle = _idle!;
        try
        {
            while (_pending.Count != 0)
            {
                var request = _pending.Dequeue();
                if (request.Completion.IsCompleted) { request.Release(); continue; }
                _active = request; request.Started = true;
                Exception? error = null;
                try
                {
                    await InvokeWithContext(request);
                }
                catch (Exception failure) { error = failure; owner.ReportFailure(failure, $"Queued operation {owner.Name}"); }
                finally { _active = null; request.Release(); }
                // Release an empty queue before resuming callers, so a follow-up request
                // can start immediately with its own input lock in the same frame.
                var emptied = _pending.Count == 0;
                if (emptied) { _draining = false; idle.TrySetResult(true); }
                request.Complete(error);
                if (emptied) return;
            }
        }
        catch (Exception error)
        {
            Block(error); owner.ReportFailure(error, $"Drain operations {owner.Name}");
            _active?.Fail(error);
            while (_pending.Count != 0) { var request = _pending.Dequeue(); request.Fail(error); request.Release(); }
            idle.TrySetException(error);
            throw;
        }
        finally { if (ReferenceEquals(_idle, idle)) _draining = false; idle.TrySetResult(true); }
    }
    private Task InvokeWithContext(Request request)
    {
        Task invocation = null!;
        ExecutionContext.Run(request.Context!, _ =>
        { Executing.Value = request; invocation = InvokeAsync(request); }, null);
        return invocation;
    }
    private async Task InvokeAsync(Request request)
    { VerifyForExecution(); await request.InvokeAsync(); }
    private void VerifyForExecution()
    {
        if (_failure != null) ExceptionDispatchInfo.Capture(_failure).Throw();
        for (UINode? node = owner; node != null; node = node.Parent)
            if (node.State is NodeState.Disposing or NodeState.Disposed || Departing(node))
                throw new OperationCanceledException();
    }
}
