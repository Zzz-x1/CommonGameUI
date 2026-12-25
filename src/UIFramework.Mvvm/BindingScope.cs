using System.Collections;
using System.Collections.Specialized;
using System.Runtime.ExceptionServices;

namespace UIFramework.Mvvm;

internal sealed partial class BindingScope : IAsyncDisposable
{
    private readonly MvvmRuntime _runtime;
    private readonly IViewModelAssets? _assets;
    private readonly Dictionary<string, object> _sources = new(StringComparer.Ordinal);
    private readonly List<(object Value, IViewModelAssets? Assets)> _owned = new();
    private readonly List<IDisposable> _bindings = new();
    private readonly HashSet<Task> _tasks = new();
    private Exception? _taskFailure;
    private readonly List<Task> _initialCollections = new();
    private readonly List<CommandExecution> _commands = new();
    private IViewBindingConfiguration? _configuration;
    private Task? _dispose;
    private Task? _release;
    private event Action<string>? SourceChanged;
    internal UINode Node { get; }
    public BindingScope(UINode node, MvvmRuntime runtime, IViewModelAssets? assets = null)
    { Node = node; _runtime = runtime; _assets = assets; runtime.Add(this); }
    internal void Configure(IViewBindingConfiguration configuration)
    {
        _configuration = configuration;
        foreach (var source in configuration.Sources)
        {
            if (source.Creation == ViewModelCreation.Manual) continue;
            var value = _runtime.Create(source.Type, source.Template, _assets, source.Creation == ViewModelCreation.SharedAsset, (item, adapter) => _owned.Add((item, adapter)));
            _sources.Add(source.Name, value);
        }
    }
    internal void ApplyConfiguration()
    {
        if (_configuration == null) return;
        foreach (var source in _configuration.Sources)
            if (!source.Type.IsInstanceOfType(Get(source.Name))) throw new InvalidCastException("VM source type mismatch: " + source.Name);
        _configuration.Apply(Node);
    }
    internal void ApplyRows(IViewBindingSlots slots, bool preview, Action<IBindingTarget>? captureProperty, Action<object>? captureCollection)
    {
        Node.Context.Host.VerifyAccess();
        if (_dispose != null) throw new ObjectDisposedException(nameof(BindingScope));
        int start = _bindings.Count;
        for (int slot = 0; slot < slots.Count; slot++)
        {
            BindingRule rule = default;
            object? native = null;
            try
            {
                if (!slots.IsEnabled(slot)) continue;
                rule = slots.GetRule(slot);
                native = slots.GetTarget(slot);
                var plan = _runtime.Plans.Resolve(rule, native.GetType());
                switch (rule.Kind)
                {
                    case ViewBindingKind.Property:
                        var target = plan.Property!.CreateTarget(native, rule.Mode);
                        try { captureProperty?.Invoke(target); }
                        catch (Exception error)
                        {
                            try { target.Dispose(); } catch (Exception cleanup) { UIFailure.AddSecondary(error, cleanup); }
                            throw;
                        }
                        BindProperty(rule.Source, target, plan.Options!, preview, plan);
                        break;
                    case ViewBindingKind.Command:
                        if (!slots.CommandTargetType.IsInstanceOfType(native))
                            throw new InvalidCastException("Command target must be " + slots.CommandTargetType.FullName);
                        Own(new CommandBinding(this, rule.Source, preview ? null : slots.CreateCommandTarget(native), plan.Command!));
                        break;
                    case ViewBindingKind.Collection:
                        captureCollection?.Invoke(native);
                        Collection(rule.Source, slots.CreateCollectionTarget(Node, slot, preview), rule.OneTimeCollection);
                        break;
                    default: throw new ArgumentOutOfRangeException(nameof(rule.Kind));
                }
            }
            catch (Exception error)
            {
                _runtime.Report(error, $"Bind {Node.Name} row {slot}: {rule.Source} -> {native?.GetType().Name}.{rule.Member}");
                for (int i = _bindings.Count - 1; i >= start; i--)
                {
                    var binding = _bindings[i];
                    _bindings.RemoveAt(i);
                    try { binding.Dispose(); } catch (Exception cleanup) { UIFailure.AddSecondary(error, cleanup); }
                }
                throw;
            }
        }
    }
    internal async Task InitializeAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ApplyConfiguration();
        var canceled = new TaskCompletionSource<bool>();
        using (token.Register(() => canceled.TrySetResult(true)))
        {
            while (_initialCollections.Count != 0)
            {
                _initialCollections.RemoveAll(task => task.IsCompletedSuccessfully);
                if (_initialCollections.Count == 0) break;
                var completed = await Task.WhenAny(_initialCollections.Append(canceled.Task));
                token.ThrowIfCancellationRequested();
                await completed;
                _initialCollections.Remove(completed);
            }
        }
        token.ThrowIfCancellationRequested();
    }
    public void Set(string name, object value)
    {
        Node.Context.Host.VerifyAccess();
        if (_dispose != null) throw new ObjectDisposedException(nameof(BindingScope));
        if (_assets is IViewModelAssetPolicy policy) policy.ValidateBorrowed(value, _runtime.OwnsShared(value));
        if (value is not IMvvmObject) throw new InvalidOperationException("VM must be woven: " + value.GetType().FullName);
        if (_sources.TryGetValue(name, out var previous) && ReferenceEquals(previous, value)) return;
        _sources[name] = value;
        PublishSource(name);
    }
    public object Get(string name, Type? requestedType = null)
    {
        Node.Context.Host.VerifyAccess();
        if (_dispose != null) throw new ObjectDisposedException(nameof(BindingScope));
        if (_sources.TryGetValue(name, out var value) && (requestedType == null || requestedType.IsInstanceOfType(value)))
            return value;
        var request = $"node '{Node.Name}' ({Node.Owner.GetType().FullName}), source '{name}', requested type '{requestedType?.FullName ?? typeof(object).FullName}'";
        if (value == null)
        {
            if (name == "Item") throw new KeyNotFoundException($"Missing collection-injected VM source 'Item'; requested by {request}.");
            value = _runtime.GetGlobalViewModel<object>(name, request);
        }
        if (requestedType != null && !requestedType.IsInstanceOfType(value))
            throw new InvalidCastException($"VM source '{name}' has type '{value.GetType().FullName}'; requested by {request}.");
        return value;
    }
    public T Create<T>(string name, object? template) where T : class
    {
        Node.Context.Host.VerifyAccess();
        if (_dispose != null) throw new ObjectDisposedException(nameof(BindingScope));
        if (_sources.ContainsKey(name)) throw new ArgumentException("Duplicate VM source: " + name);
        var value = (T)_runtime.Create(typeof(T), template, _assets, false, (item, adapter) => _owned.Add((item, adapter)));
        _sources.Add(name, value);
        PublishSource(name);
        return value;
    }
    private void PublishSource(string name)
    {
        if (SourceChanged == null) return;
        _runtime.EnterInput();
        Exception? first = null;
        foreach (Action<string> notify in SourceChanged.GetInvocationList())
            try { notify(name); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        _runtime.ExitInput(first);
    }
    public IDisposable Bind(string path, IBindingTarget target, BindingOptions options) => BindProperty(path, target, options);
    private IDisposable BindProperty(string path, IBindingTarget target, BindingOptions options, bool preview = false, CompiledBinding? plan = null)
    {
        var binding = new PropertyBinding(this, path, target, options, plan);
        try
        {
            Node.Context.Host.VerifyAccess();
            if (_dispose != null) throw new ObjectDisposedException(nameof(BindingScope));
            Own(binding);
            binding.Initialize(preview);
            return binding;
        }
        catch (Exception error)
        {
            try { binding.Dispose(); } catch (Exception cleanup) { UIFailure.AddSecondary(error, cleanup); }
            if (plan == null) binding.Report(error); // Serialized rows report the slot and target at their caller.
            throw;
        }
    }
    public void PauseBinding(string propertyName) => ChangeBindingState(propertyName, true);
    public void ResumeBinding(string propertyName) => ChangeBindingState(propertyName, false);
    private void ChangeBindingState(string propertyName, bool pause)
    {
        Exception? first = null;
        try
        {
            Node.Context.Host.VerifyAccess();
            if (_dispose != null) throw new ObjectDisposedException(nameof(BindingScope));
            if (string.IsNullOrWhiteSpace(propertyName)) throw new ArgumentException("A VM property name or source path is required.", nameof(propertyName));
            var matches = (from binding in _bindings.OfType<PropertyConnection>()
                           where !binding.Disposed && binding is not TypedConnection { IsProperty: false }
                           from source in binding.Sources
                           let path = source.Path
                           where path == propertyName || path.EndsWith("." + propertyName, StringComparison.Ordinal) && !propertyName.Contains('.')
                           select (binding, path, source.Root)).ToArray();
            if (matches.Length == 0) throw new KeyNotFoundException("No property binding: " + propertyName);
            if (matches.Any(match => match.path != matches[0].path || !ReferenceEquals(match.Root, matches[0].Root)))
                throw new InvalidOperationException("Ambiguous property binding: " + propertyName);
            var bindings = matches.Select(match => match.binding).Distinct().ToArray();
            if (bindings.Any(binding => binding.Paused == pause))
                throw new InvalidOperationException(pause ? "Property binding is already paused: " + propertyName : "Property binding is not paused: " + propertyName);
            foreach (var binding in bindings)
            {
                binding.CancelPending();
                binding.Paused = pause;
            }
            if (!pause)
            {
                foreach (var binding in bindings)
                    try { binding.RefreshNow(); }
                    catch (Exception error) { binding.Report(error); MvvmRuntime.Failure(ref first, error); }
            }
        }
        catch (Exception error) { _runtime.Report(error, pause ? "MVVM pause binding" : "MVVM resume binding"); throw; }
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }
    public IDisposable Command(string path, ICommandTarget target, object? parameter) => Own(new CommandBinding(this, path, target, parameter));
    public IDisposable Command(string path, ICommandTarget target, CommandBindingOptions options) => Own(new CommandBinding(this, path, target, options));
    public IDisposable Collection(string path, ICollectionTarget target, bool oneTime) => Own(new CollectionBinding(this, path, target, oneTime));
    private T Own<T>(T binding) where T : IDisposable
    {
        if (Node is PageView page) page.OpeningBindings = this;
        _bindings.Add(binding);
        return binding;
    }
    internal void Observe(Task task)
    {
        if (_tasks.Add(task)) _runtime.Observe(task, this);
    }
    internal void ObserveCollection(Task task)
    {
        Observe(task);
        if (Node.State == NodeState.Initializing) _initialCollections.Add(task);
    }
    internal void Add(CommandExecution command) => _commands.Add(command);
    internal void Forget(Task task)
    {
        _tasks.Remove(task);
        MvvmRuntime.CollectResult(task, ref _taskFailure);
    }
    internal void Remove(CommandExecution command)
    {
        _commands.Remove(command);
        // Window commands belong to the original operation, even after a cached reopen.
        if (!command.Completion.IsCompletedSuccessfully && !InWindow())
            MvvmRuntime.CollectResult(command.Completion, ref _taskFailure);
    }
    internal bool HasCaller => _commands.Any(command => command.IsCaller);
    internal Task Run(IMvvmObject vm, string command, object? parameter) => _runtime.Execute(this, vm, command, parameter);
    public ValueTask DisposeAsync()
    {
        if (_dispose == null)
        {
            var closed = new TaskCompletionSource<Task>();
            var released = new TaskCompletionSource<Task>();
            _dispose = closed.Task.Unwrap(); _release = released.Task.Unwrap();
            // Multiple commands can await the same window close, delivered by a later frame.
            _deferCommands = _commands.Count != 0 && InWindow();
            if (_deferCommands || HasCaller) _runtime.ObserveRelease(_release);
            closed.SetResult(CloseAsync()); released.SetResult(ReleaseAsync());
        }
        return new ValueTask(_deferCommands || HasCaller ? _dispose : _release!);
    }
    private async Task CloseAsync()
    {
        Exception? first = _taskFailure;
        foreach (var binding in _bindings.AsEnumerable().Reverse())
            try { binding.Dispose(); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        var others = _commands.Where(command => !command.IsCaller).ToArray();
        foreach (var command in others)
            try { command.Cancel(); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        first = await _runtime.WaitOnUiAsync(
            _deferCommands ? _tasks : others.Select(command => command.Completion).Concat(_tasks), first);
        _sources.Clear(); _bindings.Clear();
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }
    private async Task ReleaseAsync()
    {
        Exception? first = null;
        try { await new MvvmRuntime.UiTask(_dispose!, _runtime); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        first = await _runtime.WaitOnUiAsync(_commands.Select(command => command.Completion), first);
        foreach (var value in _owned.AsEnumerable().Reverse())
            try { await _runtime.Release(value.Value, value.Assets); }
            catch (Exception error) { _runtime.Report(error, "MVVM VM release"); MvvmRuntime.Failure(ref first, error); }
        _runtime.Remove(this); _owned.Clear(); _commands.Clear(); _tasks.Clear(); _initialCollections.Clear();
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }
    internal sealed class Path : IDisposable
    {
        private readonly BindingScope _scope;
        private readonly string[] _parts;
        private readonly List<(IMvvmObject Model, int Edge, int Guard)> _subscriptions = new();
        private readonly bool _observe;
        private readonly bool _command;
        private bool _disposed;
        internal event Action? Changed;

        internal Path(BindingScope scope, string path, bool observe, bool command = false)
        {
            _scope = scope;
            _parts = scope._runtime.Plans.Path(path);
            _observe = observe;
            _command = command;
            if (observe) scope.SourceChanged += OnSourceChanged;
        }

        internal (IMvvmObject? Owner, string Member) Resolve(bool reconnect = false)
        {
            object? value = _scope.Get(_parts[0]);
            for (int i = 1; i < _parts.Length && value != null && !_disposed; i++)
            {
                var model = (IMvvmObject)value;
                if (reconnect && _observe && (i > _subscriptions.Count || !ReferenceEquals(_subscriptions[i - 1].Model, model)))
                {
                    UnsubscribeFrom(i);
                    Subscribe(i, model);
                }
                if (!_disposed && i < _parts.Length - 1) value = model.Read(_parts[i]);
            }
            return (_disposed ? null : (IMvvmObject?)value, _parts[_parts.Length - 1]);
        }

        internal object? Read(bool reconnect = false)
        {
            var (owner, member) = Resolve(reconnect);
            return owner?.Read(member);
        }

        private void OnSourceChanged(string name)
        {
            if (_disposed || _scope.Dormant || name != _parts[0]) return;
            UnsubscribeFrom(1);
            Changed?.Invoke();
        }

        private void Subscribe(int part, IMvvmObject model)
        {
            var name = _parts[part];
            var leaf = part + 1 == _parts.Length;
            var command = leaf && _command;
            var runtime = _scope._runtime;
            var member = runtime.Plans.Member(model, name, command ? MvvmMemberKind.Command : MvvmMemberKind.Property);
            if (!command && !member.Observable)
            {
                if (!leaf) throw new InvalidOperationException("Reactive path requires FieldNotify: " + name);
                return;
            }
            if (_disposed) return;
            void Notify()
            {
                if (_disposed || _scope.Dormant) return;
                if (!leaf) UnsubscribeFrom(part + 1);
                Changed?.Invoke();
            }
            int edge = runtime.Subscribe(model, name, Notify);
            int guard = 0;
            try
            {
                if (command && member.CanExecute != null) guard = runtime.Subscribe(model, member.CanExecute, Notify);
                if (_disposed || _scope.Dormant) return;
                _subscriptions.Add((model, edge, guard));
                edge = guard = 0;
            }
            finally
            {
                runtime.Unsubscribe(guard);
                runtime.Unsubscribe(edge);
            }
        }

        internal void UnsubscribeFrom(int firstPart)
        {
            Exception? first = null;
            for (var i = _subscriptions.Count - 1; i >= firstPart - 1; i--)
            {
                var (_, edge, guard) = _subscriptions[i];
                _subscriptions.RemoveAt(i);
                try { _scope._runtime.Unsubscribe(guard); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
                try { _scope._runtime.Unsubscribe(edge); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            }
            if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
        }

        public void Dispose()
        {
            _disposed = true;
            _scope.SourceChanged -= OnSourceChanged;
            UnsubscribeFrom(1);
        }
    }
    private sealed class PropertyBinding : PropertyConnection
    {
        private Path? _path;
        private readonly IBindingTarget _target;
        private readonly BindingOptions _options;
        private readonly CompiledBinding? _plan;
        private Type? _validatedOwner;
        private bool _initialized;
        protected override bool RefreshOnWake => !_initialized ||
            _options.Mode is BindingMode.OneWay or BindingMode.TwoWay && !_options.HasConstantValue;
        private bool _input;
        private Action? _listener;
        private string SourcePath { get; }
        internal PropertyBinding(BindingScope scope, string path, IBindingTarget target, BindingOptions options, CompiledBinding? plan)
            : base(scope, options.HasConstantValue ? [] : [new(path)], options.UpdateTiming)
        {
            _target = target; _options = options; _plan = plan; SourcePath = path;
        }
        internal void Initialize(bool preview)
        {
            ValidateTiming();
            var mode = _options.Mode;
            if (_target is IRegisteredBindingTarget registered) registered.ValidateMode(mode);
            bool twoWay = mode == BindingMode.TwoWay;
            if (_options.HasConstantValue && (twoWay || mode == BindingMode.OneWayToViewModel))
                throw new InvalidOperationException("Constant input cannot be written back to a ViewModel.");
            if (!_options.HasConstantValue)
            {
                bool observesValues = twoWay || mode == BindingMode.OneWay;
                var path = new Path(Scope, SourcePath, observesValues);
                if (Disposed) { path.Dispose(); return; }
                _path = path;
                if (observesValues) path.Changed += SourceUpdated;
            }
            if (mode == BindingMode.OneWayToViewModel && preview)
            {
                var (owner, member) = _path!.Resolve();
                ValidateMember(owner ?? throw new InvalidOperationException("Cannot write through a null VM path."), member);
                _initialized = true;
            }
            else Refresh();
            _input = !preview && (twoWay || mode == BindingMode.OneWayToViewModel);
            if (!Disposed && !Scope.Dormant) Resume();
        }
        protected override void Resume()
        {
            if (!_input) return;
            Action? current = null;
            current = () =>
            {
                if (ReferenceEquals(_listener, current)) Push();
            };
            try { _target.Changed += current; }
            catch (Exception error)
            {
                try { _target.Changed -= current; } catch (Exception cleanup) { UIFailure.AddSecondary(error, cleanup); }
                throw;
            }
            if (Disposed || Scope.Dormant) _target.Changed -= current;
            else _listener = current;
        }
        private void Detach()
        {
            var listener = _listener;
            _listener = null;
            if (listener != null) _target.Changed -= listener;
        }
        private void SourceUpdated()
        {
            try { RequestRefresh(); }
            catch (Exception error) { Report(error); throw; }
        }
        private void ValidateMember(IMvvmObject owner, string name)
        {
            var ownerType = owner.GetType();
            if (ownerType == _validatedOwner || _plan?.ValidatedOwners.Contains(ownerType) == true) return;
            var member = Scope._runtime.Plans.Member(owner, name, MvvmMemberKind.Property);
            if (!member.Observable && _options.Mode is BindingMode.OneWay or BindingMode.TwoWay)
                throw new InvalidOperationException("Reactive binding requires FieldNotify: " + SourcePath);
            if (_options.Mode is BindingMode.TwoWay or BindingMode.OneWayToViewModel)
            {
                if (!member.Writable) throw new InvalidOperationException("Binding requires a writable property: " + SourcePath);
                ValidateConversion(_target.ValueType, member.Type, _options.ConvertBack, _options.BackwardConverter);
            }
            if (_options.Mode != BindingMode.OneWayToViewModel)
                ValidateConversion(member.Type, _target.ValueType, _options.Convert, _options.ForwardConverter);
            _validatedOwner = ownerType;
            _plan?.ValidatedOwners.Add(ownerType);
        }
        private void ValidateConversion(Type from, Type to, Func<object?, object?>? convert, ConverterInfo? definition)
        {
            // Code bindings may provide an arbitrary delegate; its own invocation checks its contract.
            if (definition == null && convert != null) return;
            if (definition != null && !definition.Input.IsAssignableFrom(from) || !to.IsAssignableFrom(definition?.Output ?? from))
                throw new InvalidCastException($"Binding {SourcePath} cannot convert {from.FullName} to {to.FullName}.");
        }
        protected override void ApplyCurrent()
        {
            if (!_initialized && _options.Mode == BindingMode.OneWayToViewModel)
                WriteToModel();
            else
                WriteToTarget();
            _initialized = true;
        }
        private void WriteToTarget()
        {
            object? value = _options.ConstantValue;
            if (!_options.HasConstantValue)
            {
                var (owner, member) = _path!.Resolve(reconnect: true);
                if (!Active) return;
                if (owner == null)
                {
                    if (!_options.HasNullValue) throw new InvalidOperationException("Null binding path.");
                    _target.Write(_options.NullValue);
                    return;
                }
                ValidateMember(owner, member);
                if (!Active) return;
                value = owner.Read(member);
            }
            if (Active && _options.Convert != null) value = _options.Convert(value);
            if (Active) _target.Write(value);
        }
        private void WriteToModel()
        {
            var (owner, member) = _path!.Resolve();
            if (!Active) return;
            if (owner == null) throw new InvalidOperationException("Cannot write through a null VM path.");
            ValidateMember(owner, member);
            if (!Active) return;
            var value = _target.Read();
            if (Active && _options.ConvertBack != null) value = _options.ConvertBack(value);
            if (Active) owner.Write(member, value);
        }
        private void Push()
        {
            try { WriteCurrent(); }
            catch (Exception error) { Report(error); throw; }
        }
        private void WriteCurrent()
        {
            if (!Active || Updating || !Scope.AcceptsInput) return;
            Scope.Node.Context.Host.VerifyAccess();
            int start = MvvmNotifications.BeginEdit(Scope._runtime);
            Updating = true;
            Exception? first = null;
            try { WriteToModel(); }
            catch (Exception error) { first = error; }
            finally
            {
                Updating = false;
                if (_options.Mode == BindingMode.TwoWay)
                    try { RequestRefresh(); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
                MvvmNotifications.EndEdit(start, first);
            }
        }
        protected override void Suspend()
        {
            Exception? first = null;
            try { Detach(); } catch (Exception error) { first = error; }
            try { _path?.UnsubscribeFrom(1); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
        }
        protected override void Disconnect()
        {
            Exception? first = null;
            try { _path?.Dispose(); } catch (Exception error) { first = error; }
            try { Detach(); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            try { _target.Dispose(); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }
    }
    private sealed class CommandBinding : PropertyConnection
    {
        private readonly BindingScope _scope; private readonly Path _path; private readonly ICommandTarget? _target; private object? _parameter;
        private readonly Path? _parameterPath;
        private readonly CommandBindingOptions _options;
        private Type? _parameterType;
        private Action? _invoke;
        internal CommandBinding(BindingScope scope, string path, ICommandTarget target, object? parameter)
            : this(scope, path, target, new CommandBindingOptions { Mode = parameter == null ? CommandParameterMode.None : CommandParameterMode.Constant, ConstantValue = parameter }) { }
        internal CommandBinding(BindingScope scope, string path, ICommandTarget? target, CommandBindingOptions options)
            : base(scope, [], BindingUpdateTiming.Immediate)
        {
            _scope = scope; _target = target; _options = options;
            try
            {
                if (options == null) throw new ArgumentNullException(nameof(options));
                _path = new Path(scope, path, true, true);
                if (options.Mode == CommandParameterMode.SourcePath) _parameterPath = new Path(scope, options.ParameterPath, false);
                else _parameter = options.ConstantValue;
                var (vm, member) = _path.Resolve(reconnect: true);
                if (vm == null) throw new InvalidOperationException("Null command source.");
                ValidateSignature(vm, member);
                if (target == null) { _path.Dispose(); _parameterPath?.Dispose(); return; }
                _path.Changed += RequestRefresh;
                Resume();
                Refresh();
            }
            catch (Exception error)
            { try { Dispose(); } catch (Exception cleanup) { Exception? first = error; MvvmRuntime.Failure(ref first, cleanup); } throw; }
        }
        private void ValidateSignature(IMvvmObject vm, string member)
        {
            var type = _scope._runtime.Plans.Member(vm, member, MvvmMemberKind.Command).Type;
            if (type == _parameterType) return;
            if (_options.Mode == CommandParameterMode.None && type != typeof(void))
                throw new ArgumentException("Command requires a business parameter.");
            if (_parameterPath != null)
            {
                var (owner, name) = _parameterPath.Resolve();
                if (owner == null) throw new InvalidOperationException("Null command parameter source.");
                var property = _scope._runtime.Plans.Member(owner, name, MvvmMemberKind.Property);
                if (!type.IsAssignableFrom(property.Type)) throw new InvalidCastException("Command parameter source type mismatch.");
            }
            else
            {
                if (_options.Mode == CommandParameterMode.Constant && _options.ConstantText != null)
                    _parameter = CommandParameters.ParseConstant(_options.ConstantText, type);
                CommandParameters.Validate(type, _parameter);
            }
            _parameterType = type;
        }
        protected override void ApplyCurrent()
        {
            if (_target == null || _scope.Node.State is NodeState.Disposing or NodeState.Disposed) return;
            var (vm, member) = _path.Resolve(reconnect: true);
            if (!Active) return;
            if (vm == null) throw new InvalidOperationException("Null command source.");
            ValidateSignature(vm, member);
            _target.SetEnabled(!_scope._runtime.IsRunning(vm, member) && vm.CanExecute(member));
        }
        protected override void Resume()
        {
            if (_target == null) return;
            Action? current = null;
            current = () =>
            {
                if (ReferenceEquals(_invoke, current)) Invoke();
            };
            _invoke = current;
            _target.Invoked += current;
        }
        private void Invoke()
        {
            if (!Active || !Scope.AcceptsInput) return;
            try
            {
                var (vm, member) = _path.Resolve();
                if (_scope._runtime.IsRunning(vm!, member) || !vm!.CanExecute(member)) throw new InvalidOperationException("Command is unavailable.");
                var parameter = _parameterPath == null ? _parameter : _parameterPath.Read();
                CommandParameters.Validate(_scope._runtime.Plans.Member(vm, member, MvvmMemberKind.Command).Type, parameter);
                _scope.Run(vm, member, parameter);
            }
            catch (Exception error) { _scope._runtime.Report(error, "MVVM command parameter"); throw; }
        }
        protected override void Suspend()
        {
            var invoke = _invoke;
            _invoke = null;
            _path?.UnsubscribeFrom(1);
            if (_target != null && invoke != null) _target.Invoked -= invoke;
        }
        protected override void Disconnect()
        {
            Exception? first = null;
            try { Suspend(); } catch (Exception error) { first = error; }
            _path?.Dispose();
            _parameterPath?.Dispose();
            try { _target?.Dispose(); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
        }
    }
    private sealed class CollectionBinding : IDisposable, ILifetimeBinding
    {
        private readonly BindingScope _scope; private readonly Path _path; private readonly ICollectionTarget _target; private readonly bool _oneTime;
        private IEnumerable? _items;
        private bool _disposed;
        internal CollectionBinding(BindingScope scope, string path, ICollectionTarget target, bool oneTime)
        { _scope = scope; _target = target; _oneTime = oneTime; try { _path = new Path(scope, path, !oneTime); _path.Changed += Reload; Reload(); } catch (Exception error) { try { Dispose(); } catch (Exception cleanup) { Exception? first = error; MvvmRuntime.Failure(ref first, cleanup); } throw; } }
        private void Reload()
        {
            if (_disposed || _scope.Hidden) { _dirty = true; return; }
            var items = _path.Read(true) as IEnumerable ?? throw new InvalidOperationException("Collection source is null or not enumerable.");
            if (ReferenceEquals(items, _items)) return;
            if (!_oneTime && items is not INotifyCollectionChanged) throw new InvalidOperationException("Dynamic collections require INotifyCollectionChanged.");
            if (!_oneTime && _items is INotifyCollectionChanged old) old.CollectionChanged -= Changed;
            _items = items;
            Rebuild(items);
            if (!_oneTime) ((INotifyCollectionChanged)items).CollectionChanged += Changed;
        }
        private void Rebuild(IEnumerable items)
        {
            _target.Clear();
            foreach (var item in items) _target.Insert(int.MaxValue, item);
        }
        private void Changed(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (_disposed || !ReferenceEquals(sender, _items)) return;
            if (_scope.Hidden) { _dirty = true; return; }
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add: for (int i = 0; i < e.NewItems!.Count; i++) _target.Insert(e.NewStartingIndex + i, e.NewItems[i]!); break;
                case NotifyCollectionChangedAction.Remove: for (int i = 0; i < e.OldItems!.Count; i++) _target.Remove(e.OldStartingIndex); break;
                case NotifyCollectionChangedAction.Move:
                    for (int i = 0; i < e.OldItems!.Count; i++)
                        _target.Move(e.OldStartingIndex < e.NewStartingIndex ? e.OldStartingIndex : e.OldStartingIndex + i,
                            e.OldStartingIndex < e.NewStartingIndex ? e.NewStartingIndex + e.OldItems.Count - 1 : e.NewStartingIndex + i);
                    break;
                case NotifyCollectionChangedAction.Replace: for (int i = 0; i < e.OldItems!.Count; i++) _target.Remove(e.OldStartingIndex); for (int i = 0; i < e.NewItems!.Count; i++) _target.Insert(e.NewStartingIndex + i, e.NewItems[i]!); break;
                case NotifyCollectionChangedAction.Reset: Rebuild(_items!); break;
            }
        }
        private bool _dirty;
        public void Sleep()
        {
            if (_disposed || _oneTime) return;
            _path.UnsubscribeFrom(1);
            if (_items is INotifyCollectionChanged old) old.CollectionChanged -= Changed;
            _items = null;
            _dirty = true;
        }
        public void Wake()
        {
            Show();
        }
        public void Show()
        {
            if (_disposed || !_dirty || _scope.Hidden) return;
            _dirty = false;
            var previous = _items;
            Reload();
            if (_items != null && ReferenceEquals(previous, _items)) Rebuild(_items);
        }
        public void Dispose() { if (_disposed) return; _disposed = true; if (_path != null) { _path.Changed -= Reload; _path.Dispose(); } if (!_oneTime && _items is INotifyCollectionChanged collection) collection.CollectionChanged -= Changed; _items = null; if (_target is IAsyncDisposable asyncTarget) _scope.Observe(asyncTarget.DisposeAsync().AsTask()); else _target.Dispose(); }
    }
}
