using System.ComponentModel;

namespace UIFramework.Mvvm;

internal sealed partial class BindingScope
{
    internal sealed class TypedConnection : PropertyConnection
    {
        private sealed class Watch
        {
            internal readonly IMvvmObject Model;
            internal readonly List<(string Name, bool Branch, Func<TypedConnection?, object?> Owner)> Members = new();
            private readonly TypedConnection _binding;
            private bool _connected = true;

            internal Watch(TypedConnection binding, IMvvmObject model)
            {
                _binding = binding;
                Model = model;
                model.PropertyChanged += Changed;
            }

            private void Changed(object? sender, PropertyChangedEventArgs args)
            {
                if (!_connected) return;
                bool changed = _binding._command != null && _binding._model == Model;
                bool branch = false;
                foreach (var member in Members)
                {
                    if (!string.IsNullOrEmpty(args.PropertyName) && member.Name != args.PropertyName) continue;
                    changed = true;
                    branch |= member.Branch;
                }
                if (branch) _binding.Replace();
                else if (changed) _binding.RequestRefresh();
            }

            internal bool StillUsed()
            {
                foreach (var member in Members)
                    if (ReferenceEquals(member.Owner(null), Model)) return true;
                return false;
            }

            internal void Remove()
            {
                _connected = false;
                Model.PropertyChanged -= Changed;
            }
        }

        private readonly Action<TypedConnection> _apply;
        private readonly List<Watch> _models = new();
        private readonly List<object> _roots = new();
        private readonly ICommandTarget? _command;
        private IMvvmObject? _model;
        private Func<TypedConnection?, object?>? _commandOwner;
        private object? _parameter;
        private WindowViewBase? _opening;
        private bool _rendered;
        internal bool Ready { get; private set; }

        internal TypedConnection(BindingScope scope, string[] names, BindingUpdateTiming timing,
            Action<TypedConnection> apply, ICommandTarget? command) : base(scope, names, timing)
        {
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
            if (_opening != null) _opening.ArgumentsCommitted -= StartAfterOpen;
            _opening = null;
            if (_command != null)
            {
                _command.Invoked += Invoke;
                Scope._runtime.CommandStateChanged += RequestRefresh;
            }
            Refresh();
        }

        private void Replace()
        {
            if (!Active) return;
            Scope.Node.Context.Host.VerifyAccess();
            if (!_rendered && !Updating)
            {
                CancelPending();
                Refresh();
                return;
            }
            // A detached branch must not deliver an old callback after A -> B -> A.
            // Keep shared owners that are still reached through another input.
            if (Timing == BindingUpdateTiming.EndOfFrame && !Updating)
            {
                for (int i = _models.Count - 1; i >= 0; i--)
                {
                    if (_models[i].StillUsed()) continue;
                    _models[i].Remove();
                    _models.RemoveAt(i);
                }
            }
            RequestRefresh();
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
                window.ArgumentsCommitted += Replace;
                _roots.Add(window);
            }
            if (!window.HasCommittedArguments) Ready = false;
            return window.HasCommittedArguments;
        }

        private Watch Observe(IMvvmObject model)
        {
            foreach (var watch in _models)
                if (ReferenceEquals(watch.Model, model)) return watch;
            var added = new Watch(this, model);
            _models.Add(added);
            return added;
        }

        internal void WatchProperty(object owner, string name, Type type,
            Func<TypedConnection?, object?> resolve, bool branch = false)
        {
            if (owner is WindowViewBase) return;
            if (owner is not IMvvmObject model) throw new InvalidOperationException("ViewModel has not been woven.");
            var member = Scope._runtime.Plans.Member(model, name, MvvmMemberKind.Property);
            if (!member.Observable) throw new InvalidOperationException("Reactive binding requires FieldNotify: " + name);
            if (member.Type != type) throw new InvalidCastException("Binding type mismatch: " + name);
            Observe(model).Members.Add((name, branch, resolve));
        }

        internal void UpdateCommand(object? owner, string name, object? parameter, Func<TypedConnection?, object?> resolve)
        {
            _model = owner as IMvvmObject ?? throw new InvalidOperationException("Missing woven command source.");
            var member = Scope._runtime.Plans.Member(_model, name, MvvmMemberKind.Command);
            CommandParameters.Validate(member.Type, parameter);
            _parameter = parameter;
            _commandOwner = resolve;
            Observe(_model).Members.Add((name, false, resolve));
            _command!.SetEnabled(!Scope._runtime.IsRunning(_model, name) && _model.CanExecute(name));
        }

        private void Invoke()
        {
            if (!Active) return;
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
            _model = null;
            foreach (var watch in _models)
                watch.Members.Clear();
            try
            {
                _apply(this);
                if (!Ready) _command?.SetEnabled(false);
                _rendered |= Ready;
            }
            finally
            {
                for (int i = _models.Count - 1; i >= 0; i--)
                {
                    if (_models[i].Members.Count != 0) continue;
                    _models[i].Remove();
                    _models.RemoveAt(i);
                }
            }
        }

        protected override void Disconnect()
        {
            if (_opening != null) _opening.ArgumentsCommitted -= StartAfterOpen;
            _model = null;
            foreach (var root in _roots)
            {
                if (root is WindowViewBase window) window.ArgumentsCommitted -= Replace;
                else ((IReplaceableSource)root).Changed -= Replace;
            }
            foreach (var watch in _models)
                watch.Remove();
            if (_command != null)
            {
                Scope._runtime.CommandStateChanged -= RequestRefresh;
                _command.Invoked -= Invoke;
                _command.Dispose();
            }
        }
    }

    internal IDisposable Connect(string[] names, BindingUpdateTiming timing, Action<TypedConnection> apply,
        ICommandTarget? command = null)
    {
        Node.Context.Host.VerifyAccess();
        if (_dispose != null) throw new ObjectDisposedException(nameof(BindingScope));
        var binding = Own(new TypedConnection(this, names, timing, apply, command));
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
