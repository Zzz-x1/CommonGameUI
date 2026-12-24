using System.Runtime.ExceptionServices;

namespace UIFramework.Mvvm;

public sealed partial class MvvmRuntime
{
    private sealed class ArgumentWatch
    {
        internal Action? Listeners;
        internal Delegate[]? Snapshot;

        internal void Replace()
        {
            if (Listeners != null) MvvmNotifications.Replace(Snapshot ??= Listeners.GetInvocationList());
        }
    }

    private readonly Dictionary<WindowViewBase, ArgumentWatch> _arguments = new(ReferenceComparer.Instance);

    internal void WatchArguments(WindowViewBase window, Action replace)
    {
        if (!_arguments.TryGetValue(window, out var watch))
        {
            watch = new ArgumentWatch();
            _arguments.Add(window, watch);
            window.ArgumentsCommitted += watch.Replace;
        }
        watch.Listeners += replace;
        watch.Snapshot = null;
    }

    internal void UnwatchArguments(WindowViewBase window, Action replace)
    {
        var watch = _arguments[window];
        watch.Listeners -= replace;
        watch.Snapshot = null;
        if (watch.Listeners != null) return;
        window.ArgumentsCommitted -= watch.Replace;
        _arguments.Remove(window);
    }
}

internal sealed partial class BindingScope
{
    internal sealed partial class TypedConnection : PropertyConnection
    {
        private struct Watch
        {
            internal IMvvmObject Model;
            internal string Name;
            internal Func<TypedConnection?, object?> Resolve;
            internal int Edge;
            internal bool Used;
            internal bool Branch;
        }

        internal override IListBinding? List { get; }
        private readonly Action<TypedConnection> _apply;
        private readonly List<Watch> _models = new();
        private readonly List<object> _roots = new();
        private readonly ICommandTarget? _command;
        private readonly Action _replace;
        private readonly Action _refresh;
        private Action? _invoke;
        private Func<TypedConnection?, object?>? _commandOwner;
        private object? _parameter;
        private WindowViewBase? _opening;
        private bool _rendered;
        private bool _ready;
        internal bool Ready
        {
            get => _ready && Active;
            private set => _ready = value;
        }

        internal TypedConnection(BindingScope scope, string[] names, BindingUpdateTiming timing,
            Action<TypedConnection> apply, ICommandTarget? command, IListBinding? list) : base(scope, names, timing)
        {
            _replace = Replace;
            _refresh = list == null ? RequestRefresh : InvalidateSource;
            List = list;
            if (list != null) list.Connection = this;
            _apply = apply;
            _command = command;
        }

        internal void Start()
        {
            ValidateTiming();
            if (Scope.Node is WindowViewBase { State: NodeState.Initializing } window)
            {
                _opening = window;
                window.ArgumentsCommitted += StartAfterOpen;
                return;
            }
            StartAfterOpen();
        }

        private void StartAfterOpen()
        {
            if (Disposed) return;
            if (_opening != null)
            {
                _opening.ArgumentsCommitted -= StartAfterOpen;
                _opening = null;
                // Native attachment mutates the tree. Wait until publication has finished.
                if (List != null)
                {
                    InvalidateList();
                    return;
                }
            }
            Resume();
            Refresh();
        }

        protected override void Resume()
        {
            if (_command == null || _invoke != null) return;
            Action? current = null;
            current = () =>
            {
                if (ReferenceEquals(current, _invoke)) Invoke();
            };
            _invoke = current;
            _command.Invoked += current;
        }

        private void RemoveAt(int index)
        {
            var edge = _models[index].Edge;
            _models.RemoveAt(index);
            Scope._runtime.Unsubscribe(edge);
        }

        internal void InvalidateList()
        {
            Request(false);
        }

        private void InvalidateSource()
        {
            List!.SourceChanged();
            InvalidateList();
        }

        private void Replace()
        {
            if (Disposed || Scope.Dormant) return;
            Scope.Node.Context.Host.VerifyAccess();
            MvvmNotifications.Touch(Scope._runtime);
            // Drop obsolete edges now, including when presentation is paused.
            for (int i = _models.Count - 1; i >= 0; i--)
            {
                var watch = _models[i];
                if (!ReferenceEquals(watch.Resolve(null), watch.Model) && !Disposed)
                    RemoveAt(i);
                if (Disposed) return;
            }
            if (Scope.ListRow is { Assigning: true } row)
            {
                // A physical row keeps its bindings, but every assignment has fresh input listeners.
                CancelPending();
                DetachInput();
                _rendered = false;
                Ready = false;
                if (Active && row.HasItem)
                {
                    Resume();
                    Refresh();
                }
                return;
            }
            if (List != null) InvalidateSource();
            else Request(!_rendered || Timing == BindingUpdateTiming.Immediate);
        }

        internal void WatchRoot(IReplaceableSource root, bool available)
        {
            Ready &= available;
            if (Tracks(root)) return;
            root.Changed += Replace;
            _roots.Add(root);
        }

        private bool Tracks(object source)
        {
            foreach (var root in _roots)
                if (ReferenceEquals(root, source)) return true;
            return false;
        }

        internal bool WatchWindow(WindowViewBase window)
        {
            if (!Tracks(window))
            {
                Scope._runtime.WatchArguments(window, _replace);
                _roots.Add(window);
            }
            if (!window.HasCommittedArguments) Ready = false;
            return window.HasCommittedArguments;
        }

        private void Observe(IMvvmObject model, string name, Func<TypedConnection?, object?> resolve, bool branch)
        {
            if (!Active) return;
            for (int i = 0; i < _models.Count; i++)
            {
                var watch = _models[i];
                if (!ReferenceEquals(watch.Model, model) || watch.Name != name ||
                    watch.Branch != branch || watch.Resolve != resolve) continue;
                watch.Used = true;
                _models[i] = watch;
                return;
            }
            int edge = Scope._runtime.Subscribe(model, name, branch ? _replace : _refresh);
            if (!Active) Scope._runtime.Unsubscribe(edge);
            else _models.Add(new Watch { Model = model, Name = name, Resolve = resolve, Edge = edge, Used = true, Branch = branch });
        }

        internal void WatchProperty(object owner, string name, Type type,
            Func<TypedConnection?, object?> resolve, bool branch = false)
        {
            if (owner is WindowViewBase) return;
            if (owner is not IMvvmObject model) throw new InvalidOperationException("ViewModel has not been woven.");
            var member = Scope._runtime.Plans.Member(model, name, MvvmMemberKind.Property);
            if (!member.Observable) throw new InvalidOperationException("Reactive binding requires FieldNotify: " + name);
            if (member.Type != type) throw new InvalidCastException("Binding type mismatch: " + name);
            Observe(model, name, resolve, branch);
        }

        internal void UpdateCommand(object? owner, string name, object? parameter, Func<TypedConnection?, object?> resolve)
        {
            var model = owner as IMvvmObject ?? throw new InvalidOperationException("Missing woven command source.");
            var member = Scope._runtime.Plans.Member(model, name, MvvmMemberKind.Command);
            CommandParameters.Validate(member.Type, parameter);
            _parameter = parameter;
            _commandOwner = resolve;
            Observe(model, name, resolve, false);
            if (member.CanExecute != null) Observe(model, member.CanExecute, resolve, false);
            _command!.SetEnabled(!Scope._runtime.IsRunning(model, name) && model.CanExecute(name));
        }

        private void Invoke()
        {
            if (!Active || !Scope.AcceptsInput) return;
            Scope.Node.Context.Host.VerifyAccess();
            var name = SourcePaths[0];
            try
            {
                // An earlier immediate handler may invoke before our own refresh.
                if (_commandOwner?.Invoke(null) is not IMvvmObject model ||
                    Scope._runtime.IsRunning(model, name) || !model.CanExecute(name))
                    throw new InvalidOperationException("Command is unavailable.");
                CommandParameters.Validate(Scope._runtime.Plans.Member(model, name, MvvmMemberKind.Command).Type, _parameter);
                Scope.Run(model, name, _parameter);
            }
            catch (Exception error)
            {
                Report(error);
                throw;
            }
        }

        protected override void ApplyCurrent()
        {
            Ready = true;
            for (int i = 0; i < _models.Count; i++)
            {
                var watch = _models[i];
                watch.Used = false;
                _models[i] = watch;
            }
            try
            {
                _apply(this);
                if (!Ready && Active) _command?.SetEnabled(false);
                _rendered |= Ready;
            }
            finally
            {
                for (int i = _models.Count - 1; i >= 0; i--)
                {
                    if (!_models[i].Used) RemoveAt(i);
                }
            }
        }

        protected override void Suspend()
        {
            if (_opening != null) _opening.ArgumentsCommitted -= StartAfterOpen;
            _opening = null;
            _commandOwner = null;
            _rendered = false;
            Ready = false;
            foreach (var root in _roots)
            {
                if (root is WindowViewBase window) Scope._runtime.UnwatchArguments(window, _replace);
                else ((IReplaceableSource)root).Changed -= Replace;
            }
            _roots.Clear();
            Exception? first = null;
            while (_models.Count > 0)
                try { RemoveAt(_models.Count - 1); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            try { List?.Suspend(); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            try { DetachInput(); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
        }

        private void DetachInput()
        {
            Exception? first = null;
            var invoke = _invoke;
            _invoke = null;
            if (_command != null && invoke != null)
                try { _command.Invoked -= invoke; } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            try { DisconnectInput(); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
        }

        protected override void Disconnect()
        {
            Exception? first = null;
            try { Suspend(); } catch (Exception error) { first = error; }
            try { List?.Disconnect(); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            try { _command?.Dispose(); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
        }
    }

    internal IListRow? ListRow { get; set; }
    internal bool AcceptsInput => !Hidden && (ListRow == null || ListRow.CanInteract);

    internal IDisposable Connect(string[] names, BindingUpdateTiming timing, Action<TypedConnection> apply,
        ICommandTarget? command = null, IListBinding? list = null)
    {
        Node.Context.Host.VerifyAccess();
        if (_dispose != null) throw new ObjectDisposedException(nameof(BindingScope));
        var binding = Own(new TypedConnection(this, names, timing, apply, command, list));
        try
        {
            binding.Start();
            return binding;
        }
        catch (Exception error)
        {
            try { binding.Dispose(); } catch (Exception cleanup) { UIFailure.AddSecondary(error, cleanup); }
            binding.Report(error);
            throw;
        }
    }
}
