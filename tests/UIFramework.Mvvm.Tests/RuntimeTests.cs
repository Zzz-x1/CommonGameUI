using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using UIFramework.Mvvm;
using UIFramework.Tests;
using Xunit;

namespace UIFramework.Mvvm.Tests;

[ViewModel]
public class OwnedVm : IDisposable
{
    [FieldNotify] public int Gold { get; set; }
    [FieldNotify] public OwnedVm? Other { get; set; }
    [FieldNotify] public ObservableCollection<OwnedVm> Items { get; set; } = new();
    public int Disposals { get; private set; }
    public TaskCompletionSource Started { get; } = new();
    public TaskCompletionSource Finish { get; } = new();
    public Exception Error { get; } = new IOException("command identity");
    [Command] public async Task Wait(CancellationToken token)
    { Started.SetResult(); await Finish.Task.WaitAsync(token); }
    [Command] public Task Fail() => Task.FromException(Error);
    public void Dispose() => Disposals++;
}

[ViewModel]
public class ClosingVm : IDisposable, IAsyncDisposable
{
    public Func<CancellationToken, Task> Action { get; set; } = null!;
    public int Disposals { get; private set; }
    public Exception? ReleaseError { get; set; }
    public Func<Task> Release { get; set; } = () => Task.CompletedTask;
    public async ValueTask DisposeAsync() { await Release(); Dispose(); }
    [Command] public Task Close(CancellationToken token) => Action(token);
    [Command] public Task Other(CancellationToken token) => OtherAction(token);
    public Func<CancellationToken, Task> OtherAction { get; set; } = null!;
    public void Dispose() { Disposals++; if (ReleaseError != null) throw ReleaseError; }
}

public class RuntimeTests
{
    [ViewModel]
    private sealed class InventoryVm
    {
        internal static readonly IOException Failure = new("Failed to load inventory");

        public InventoryVm()
        {
            throw Failure;
        }

        public InventoryVm(int count)
        {
            Count = count;
        }

        public int Count { get; }
    }

    [ViewModel]
    private sealed class OrderVm(int id)
    {
        public int Id { get; } = id;
    }

    private sealed class DisposingNode(Action disposing) : UINode
    {
        protected override Task OnDisposeAsync()
        {
            disposing();
            return Task.CompletedTask;
        }
    }

    private sealed class HeldPosts(BlockingCollection<Action> posts) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            posts.Add(() => callback(state));
        }
    }

    private sealed class InlineContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            callback(state);
        }
    }

    private sealed class RecordingButton : ICommandTarget
    {
        internal readonly List<(bool Enabled, int Thread)> Changes = new();
        public event Action? Invoked;

        public void Press()
        {
            Invoked!();
        }

        public void SetEnabled(bool enabled)
        {
            Changes.Add((enabled, Environment.CurrentManagedThreadId));
        }

        public void Dispose()
        {
        }
    }

    private sealed class EqualOrder : ClosingVm
    {
        public override bool Equals(object? other)
        {
            return other is EqualOrder;
        }

        public override int GetHashCode()
        {
            return 1;
        }
    }

    private sealed class Host : IUIHost, ITestFrameHost
    {
        public void VerifyAccess() { }
        public object? CaptureFocus() => null;
        public bool ContainsFocus(IUIElement scope, object target) => false;
        public bool TryFocus(IUIElement? scope, object? target) => false;
        public void ClearFocus() { }
    }
    private sealed class Loader : IUIResourceLoader
    { public Task<IUIResource> LoadAsync(string path, CancellationToken token) => throw new NotSupportedException(); }
    private sealed class Log : IUILog
    { public readonly List<Exception> Errors = new(); public void Error(string message) => new ConsoleUILog().Error(message);
        public void Exception(Exception error, string context) => Errors.Add(error); }
    private sealed class Config(params ViewModelSource[] sources) : IViewBindingConfiguration
    { public IReadOnlyList<ViewModelSource> Sources => sources; public void Apply(UINode node) { } }
    private sealed class Assets : IViewModelAssets, IViewModelAssetLifecycle
    {
        public readonly List<object> Initialized = new();
        public Func<ValueTask>? Disposing;
        public Action? Releasing;

        public ValueTask DisposeAsync(object instance)
        {
            ((OwnedVm)instance).Dispose();
            return Disposing?.Invoke() ?? default;
        }
        public Action<OwnedVm>? Initializer;
        public void Initialize(object instance) { Initialized.Add(instance); Initializer?.Invoke((OwnedVm)instance); }
        public bool CanCreate(Type type) => false;
        public object CreateInstance(Type type) => throw new NotSupportedException();
        public readonly List<object> Released = new();
        public bool IsAsset(object value) => value is OwnedVm;
        public object Clone(object template) => new OwnedVm { Gold = ((OwnedVm)template).Gold };
        public void Remap(object template, object instance, Func<object, object> resolve)
        { var source = (OwnedVm)template; var clone = (OwnedVm)instance; clone.Other = source.Other == null ? null : (OwnedVm)resolve(source.Other); clone.Items = new(source.Items.Select(item => (OwnedVm)resolve(item))); }
        public Exception? ReleaseError;
        public void Release(object value)
        {
            Releasing?.Invoke();
            Released.Add(value);
            if (ReleaseError != null) throw ReleaseError;
        }
    }
    private sealed class Click : ICommandTarget
    { public bool Enabled; public event Action? Invoked; public void SetEnabled(bool value) => Enabled = value; public void Press() => Invoked!(); public void Dispose() { } }
    [Fact]
    public async Task NativeInitializationRunsAfterRemapAndOnlyOncePerInstance()
    {
        var child = new OwnedVm { Gold = 2 }; var template = new OwnedVm { Gold = 1, Other = child };
        template.Items.Add(child);
        var assets = new Assets();
        assets.Initializer = vm => { if (vm.Other != null) { Assert.NotSame(child, vm.Other); Assert.Same(vm.Other, vm.Items.Single()); Assert.Contains(vm.Other, assets.Initialized); } };
        await using var runtime = new MvvmRuntime(); runtime.RegisterGlobalViewModelProvider(new Provider(assets, template));
        var value = runtime.GetGlobalViewModel<OwnedVm>("Player");
        Assert.Same(value, runtime.GetGlobalViewModel<OwnedVm>("Player"));
        Assert.Equal(2, assets.Initialized.Count); Assert.DoesNotContain(template, assets.Initialized);
        Assert.Equal(new object[] { value.Other!, value }, assets.Initialized);
    }
    [Fact]
    public async Task InitializationCannotPublishAnUnfinishedSharedInstance()
    {
        var log = new Log(); var assets = new Assets();
        await using var runtime = new MvvmRuntime(log);
        runtime.RegisterGlobalViewModelProvider(new Provider(assets, new OwnedVm()));
        assets.Initializer = _ => runtime.GetGlobalViewModel<OwnedVm>("Player");
        var error = Assert.Throws<InvalidOperationException>(() => runtime.GetGlobalViewModel<OwnedVm>("Player"));
        Assert.Contains("still being initialized", error.Message);
    }
    [Fact]
    public async Task NativeInitializationFailureIsLoggedAndPropagatesOriginalException()
    {
        var error = new IOException("initialize identity"); var log = new Log();
        var assets = new Assets { Initializer = _ => throw error };
        var runtime = new MvvmRuntime(log); runtime.RegisterGlobalViewModelProvider(new Provider(assets, new OwnedVm()));
        Assert.Same(error, Assert.Throws<IOException>(() => runtime.GetGlobalViewModel<OwnedVm>("Player")));
        Assert.Contains(error, log.Errors);
        await runtime.DisposeAsync(); Assert.Single(assets.Released);
    }
    private sealed class Provider(Assets assets, params object[] definitions) : IGlobalViewModelProvider
    { public IReadOnlyDictionary<string, object> ViewModels => definitions.Select((value, index) => (value, index)).ToDictionary(entry => entry.index == 0 ? "Player" : "Player" + entry.index, entry => entry.value); public IViewModelAssets Assets => assets; }
    [Fact]
    public async Task GlobalProvidersRegisterDefinitionsAndCreateContextInstancesOnDemand()
    {
        var template = new OwnedVm { Gold = 42 }; var assets = new Assets();
        var firstRuntime = new MvvmRuntime(); var secondRuntime = new MvvmRuntime();
        firstRuntime.RegisterGlobalViewModelProvider(new Provider(assets, template));
        secondRuntime.RegisterGlobalViewModelProvider(new Provider(assets, template));
        Assert.Empty(assets.Released);
        var config = new Config(new ViewModelSource { Name = "Player", Type = typeof(OwnedVm), Creation = ViewModelCreation.Manual });
        var first = Context(firstRuntime, config, assets); var second = Context(secondRuntime, config, assets);
        var a = new UINode(); await a.AttachAsync(first.Root, "A");
        var b = new UINode(); await b.AttachAsync(first.Root, "B");
        var c = new UINode(); await c.AttachAsync(second.Root, "C");
        var vm = a.GetViewModel<OwnedVm>("Player");
        Assert.Same(vm, b.GetViewModel<OwnedVm>("Player"));
        Assert.Same(vm, firstRuntime.GetGlobalViewModel<OwnedVm>("Player"));
        Assert.Throws<KeyNotFoundException>(() => firstRuntime.GetGlobalViewModel<OwnedVm>("player"));
        Assert.NotSame(vm, c.GetViewModel<OwnedVm>("Player"));
        vm.Gold = 100; Assert.Equal(42, template.Gold);
        await a.DisposeAsync(); Assert.Equal(0, vm.Disposals);
        Assert.Throws<ArgumentException>(() => firstRuntime.RegisterGlobalViewModelProvider(new Provider(assets, template)));
        Assert.Throws<KeyNotFoundException>(() => firstRuntime.GetGlobalViewModel<OwnedVm>("Missing"));
        await first.DisposeAsync(); Assert.Equal(1, vm.Disposals);
        await second.DisposeAsync(); Assert.Equal(2, assets.Released.Count);
    }
    [Fact]
    public async Task MissingGlobalVmReportsNameNodeAndSource()
    {
        var runtime = new MvvmRuntime();
        var source = new ViewModelSource { Name = "Player", Type = typeof(OwnedVm), Creation = ViewModelCreation.Manual };
        var ui = Context(runtime, new Config(source), new Assets());
        var node = new UINode();
        var error = await Assert.ThrowsAsync<KeyNotFoundException>(() => node.AttachAsync(ui.Root, "MainMenu"));
        Assert.Contains("Global VM", error.Message);
        Assert.Contains("MainMenu", error.Message);
        Assert.Contains("Player", error.Message);
        await ui.DisposeAsync();
    }
    private sealed class AutomaticSourceNode : UINode
    {
        public OwnedVm Model { get; private set; } = null!;
        protected override Task OnInitializeAsync(CancellationToken token)
        { Model = this.GetViewModel<OwnedVm>("Player"); return Task.CompletedTask; }
    }
    [Fact]
    public Task AutomaticSourceResolvesDuringInitializationAndCodeBinding()
    {
        return FrameTest.Run(async () =>
        {
            var assets = new Assets(); var runtime = new MvvmRuntime();
            runtime.RegisterGlobalViewModelProvider(new Provider(assets, new OwnedVm { Gold = 42 }));
            var ui = Context(runtime); var node = new AutomaticSourceNode(); await node.AttachAsync(ui.Root, "Shop");
            Assert.Same(runtime.GetGlobalViewModel<OwnedVm>("Player"), node.Model);
            var displayed = 0;
            node.Bind("Player.Gold", new BindingValueTarget<int>(() => displayed, value => displayed = value, _ => { }, () => { }));
            Assert.Equal(42, displayed); node.Model.Gold = 60;
            runtime.FlushBindings(); Assert.Equal(60, displayed);
            var items = new SerializedListView();
            items.Bind(node, key: "Gold");
            node.Model.Items.Add(new OwnedVm());
            runtime.FlushBindings();
            Assert.Single(items.Items);
            await node.DisposeAsync(); Assert.Equal(0, node.Model.Disposals);
            await ui.DisposeAsync(); Assert.Equal(1, node.Model.Disposals);
        });
    }
    [Fact]
    public async Task AutomaticSourcePrefersLocalAndRebindsWithoutReleasingSharedModel()
    {
        var assets = new Assets(); var runtime = new MvvmRuntime();
        runtime.RegisterGlobalViewModelProvider(new Provider(assets, new OwnedVm { Gold = 10 }));
        var ui = Context(runtime); var node = await Node(ui, "Inventory");
        var shared = node.GetViewModel<OwnedVm>("Player"); var displayed = 0;
        node.Bind("Player.Gold", new BindingValueTarget<int>(() => displayed, value => displayed = value, _ => { }, () => { }));
        var local = new OwnedVm { Gold = 20 }; node.SetViewModel("Player", local);
        Assert.Same(local, node.GetViewModel<OwnedVm>("Player"));
        runtime.FlushBindings(); Assert.Equal(20, displayed);
        shared.Gold = 99; runtime.FlushBindings(); Assert.Equal(20, displayed);
        local.Gold = 30; runtime.FlushBindings(); Assert.Equal(30, displayed);
        await node.DisposeAsync(); Assert.Equal(0, local.Disposals); Assert.Equal(0, shared.Disposals);
        await ui.DisposeAsync(); Assert.Equal(0, local.Disposals); Assert.Equal(1, shared.Disposals);
    }
    [Fact]
    public async Task AutomaticSourceReportsWrongLocalTypeAndMissingItem()
    {
        var runtime = new MvvmRuntime(); runtime.RegisterGlobalViewModelProvider(new Provider(new Assets(), new OwnedVm()));
        var ui = Context(runtime); var node = await Node(ui, "Shop");
        node.SetViewModel("Player", new ClosingVm());
        var error = Assert.Throws<InvalidCastException>(() => node.GetViewModel<OwnedVm>("Player"));
        Assert.Contains("Shop", error.Message); Assert.Contains(typeof(OwnedVm).FullName!, error.Message);
        Assert.Throws<KeyNotFoundException>(() => node.GetViewModel<OwnedVm>("Item"));
        await ui.DisposeAsync();
    }
    private static UIContext Context(MvvmRuntime runtime, Config? config = null, Assets? assets = null)
    { var ui = new UIContext(new Host(), new Loader(), new Log()); ui.ConfigureMvvm(runtime, _ => config, assets); return ui; }
    private static ViewModelSource Source(string name, ViewModelCreation mode, object? template = null) => new() { Name = name, Type = typeof(OwnedVm), Creation = mode, Template = template };
    private static async Task<UINode> Node(UIContext ui, string name)
    {
        var node = new UINode();
        await node.AttachAsync(ui.Root, name, initiallyVisible: true);
        return node;
    }

    [Fact] public Task CommandMayCloseItsCachedWindowWithoutDisposingTheModel()
    {
        return FrameTest.Run(async () =>
        {
            await using var runtime = new MvvmRuntime(); await using var ui = Context(runtime);
            ui.Register(() => new UINode(), cacheMode: NodeCacheMode.KeepAlive);
            var windows = new PanelContainerNode(); await windows.AttachAsync(ui.Root, "Windows");
            var node = await windows.OpenAsync<UINode>(); var vm = node.CreateViewModel<ClosingVm>("Dialog");
            vm.Action = token => node.CloseAsync(cancellationToken: token).AsTask();
            var click = new Click(); node.BindCommand("Dialog.Close", click); click.Press();
            await runtime.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(3));
            Assert.True(node.IsCached); Assert.Equal(0, vm.Disposals);
            Assert.Same(node, await windows.OpenAsync<UINode>()); Assert.Same(vm, node.GetViewModel<ClosingVm>("Dialog"));
            click.Press(); await runtime.WhenIdleAsync(); await ui.ClearCacheAsync(); Assert.Equal(1, vm.Disposals);
        });
    }

    [Fact]
    public Task ClosingAndReopeningWithAnEqualVmIsolatesCommandCompletion()
    {
        return FrameTest.Run(async () =>
        {
            await using var runtime = new MvvmRuntime();
            await using var ui = Context(runtime);
            ui.Register(() => new UINode(), cacheMode: NodeCacheMode.KeepAlive);
            var windows = new PanelContainerNode();
            await windows.AttachAsync(ui.Root, "Orders");
            var node = await windows.OpenAsync<UINode>();
            var first = new TaskCompletionSource();
            var second = new TaskCompletionSource();
            var old = new EqualOrder { Action = _ => first.Task };
            var current = new EqualOrder { Action = _ => second.Task };
            node.SetViewModel("Order", old);
            var button = new Click();
            node.BindCommand("Order.Close", button);
            button.Press();
            Assert.False(button.Enabled);
            await node.CloseAsync();
            node.SetViewModel("Order", current);
            Assert.Same(node, await windows.OpenAsync<UINode>());
            Assert.True(button.Enabled);
            button.Press();
            Assert.False(button.Enabled);
            first.SetResult();
            await Task.Yield();
            runtime.ObserveTasks();
            Assert.False(button.Enabled);
            second.SetResult();
            await runtime.WhenIdleAsync();
            Assert.True(button.Enabled);
            Assert.Equal(0, old.Disposals + current.Disposals);
        });
    }

    [Fact]
    public Task VisibleModalBackgroundUpdatesAndCachedCollectionsRebuildFromLatestSource()
    {
        return FrameTest.Run(async () =>
        {
            await using var runtime = new MvvmRuntime();
            await using var ui = Context(runtime);
            ui.Register(() => new UINode(), cacheMode: NodeCacheMode.KeepAlive);
            var windows = new PanelContainerNode();
            await windows.AttachAsync(ui.Root, "Windows");
            var dialogs = new ModalContainerNode();
            await dialogs.AttachAsync(ui.Root, "Dialogs");
            var shop = await windows.OpenAsync<UINode>();
            var vm = new OwnedVm();
            shop.SetViewModel("Shop", vm);
            var target = new SerializedListView();
            target.Bind(shop, "Shop.Items", "Gold");
            var modal = await dialogs.OpenAsync<UINode>();
            Assert.True(shop.IsVisible);
            Assert.False(shop.IsActive);
            var item = new OwnedVm();
            vm.Items.Add(item);
            runtime.FlushBindings();
            Assert.Same(item, Assert.Single(target.Items));
            await modal.CloseAsync();
            await shop.HideAsync();
            vm.Items.Clear();
            Assert.Single(target.Rows);
            await shop.ShowAsync();
            runtime.FlushBindings();
            Assert.Empty(target.Items);
            await shop.CloseAsync();
            var previous = vm.Items;
            var latest = new OwnedVm();
            vm.Items = new() { latest };
            previous.Add(item);
            Assert.Empty(target.Items);
            Assert.Same(shop, await windows.OpenAsync<UINode>());
            previous.Clear();
            runtime.FlushBindings();
            Assert.Same(latest, Assert.Single(target.Items));
        });
    }

    [Fact] public async Task PrivateAssetGraphCopiesAndReleasesCyclesOnce()
    {
        await using var runtime = new MvvmRuntime(); var assets = new Assets(); var template = new OwnedVm { Gold = 100 }; template.Other = template; template.Items.Add(template);
        await using var ui = Context(runtime, new Config(Source("Player", ViewModelCreation.CreateInstance, template)), assets);
        var a = await Node(ui, "A"); var b = await Node(ui, "B"); var first = a.GetViewModel<OwnedVm>("Player"); var second = b.GetViewModel<OwnedVm>("Player");
        Assert.NotSame(first, second); Assert.Same(first, first.Other); Assert.Same(first, first.Items[0]); Assert.NotSame(template.Items, first.Items);
        first.Gold = 30; first.Items.Clear(); Assert.Equal(100, template.Gold); Assert.Single(template.Items);
        await a.DisposeAsync(); Assert.Equal(1, first.Disposals); Assert.Equal(0, second.Disposals); Assert.Contains(first, assets.Released); Assert.Equal(0, template.Disposals);
    }
    [Fact] public async Task SharedAssetCrossesContextsAndLivesUntilRuntimeDisposal()
    {
        var runtime = new MvvmRuntime(); var assets = new Assets(); var template = new OwnedVm { Gold = 40 }; var config = new Config(Source("Player", ViewModelCreation.SharedAsset, template));
        await using var one = Context(runtime, config, assets); await using var two = Context(runtime, config, assets);
        var a = await Node(one, "A"); var b = await Node(two, "B"); var vm = a.GetViewModel<OwnedVm>("Player"); Assert.Same(vm, b.GetViewModel<OwnedVm>("Player"));
        await a.DisposeAsync(); Assert.Equal(0, vm.Disposals); await runtime.DisposeAsync(); Assert.Equal(1, vm.Disposals); Assert.Single(assets.Released); Assert.Equal(0, template.Disposals);
    }
    [Fact] public async Task FactoryOwnsCreatedVmButManualVmIsBorrowed()
    {
        await using var runtime = new MvvmRuntime(); var created = new OwnedVm(); runtime.RegisterFactory(() => created);
        await using var ui = Context(runtime, new Config(Source("Created", ViewModelCreation.CreateInstance)));
        var node = await Node(ui, "A"); var manual = new OwnedVm(); node.SetViewModel("Manual", manual); await node.DisposeAsync(); Assert.Equal(1, created.Disposals); Assert.Equal(0, manual.Disposals);
    }
    [Fact] public Task CollectionMovePreservesIdentityAndReplacementUnsubscribes()
    {
        return FrameTest.Run(async () =>
        {
            await using var runtime = new MvvmRuntime();
            await using var ui = Context(runtime);
            var node = await Node(ui, "A");
            var vm = new OwnedVm();
            var a = new OwnedVm { Gold = 1 };
            var b = new OwnedVm { Gold = 2 };
            vm.Items.Add(a);
            vm.Items.Add(b);
            node.SetViewModel("Player", vm);
            var list = new SerializedListView();
            list.Bind(node, key: "Gold");
            var first = list.Ordered[0];
            vm.Items.Move(0, 1);
            runtime.FlushBindings();
            Assert.Equal(new[] { b, a }, list.Items);
            Assert.Same(first, list.Ordered[1]);
            var old = vm.Items;
            vm.Items = new();
            old.Add(new());
            runtime.FlushBindings();
            Assert.Empty(list.Items);
            vm.Items.Add(b);
            vm.Items[0] = a;
            runtime.FlushBindings();
            Assert.Same(a, Assert.Single(list.Items));
            vm.Items.Clear();
            runtime.FlushBindings();
            Assert.Empty(list.Items);
            list.State.Dispose();
            await node.DisposeAsync();
            Assert.All(list.Rows, row => Assert.Equal(NodeState.Disposed, row.State));
        });
    }
    [Fact] public async Task CompletedWorkDoesNotAccumulateOnALiveNode()
    {
        await using var runtime = new MvvmRuntime(); await using var ui = Context(runtime);
        var node = await Node(ui, "Persistent"); var vm = node.CreateViewModel<ClosingVm>("Dialog");
        vm.Action = _ => Task.CompletedTask;
        var click = new Click(); node.BindCommand("Dialog.Close", click);
        for (var i = 0; i < 100; i++) { click.Press(); node.ObserveMvvmTask(Task.CompletedTask); }
        runtime.ObserveTasks();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var scopes = (System.Collections.IList)typeof(MvvmRuntime).GetField("_scopes", flags)!.GetValue(runtime)!;
        var scope = scopes.Cast<object>().Single(value => ReferenceEquals(value.GetType().GetProperty("Node", flags)!.GetValue(value), node));
        foreach (var owner in new[] { (object)runtime, scope })
            foreach (var field in new[] { "_commands", "_tasks" })
                Assert.Empty((System.Collections.IEnumerable)owner.GetType().GetField(field, flags)!.GetValue(owner)!);
        Assert.Equal(0, vm.Disposals);
    }

    [Fact] public Task SharedCommandDisablesAllButtonsUntilCompletion()
    {
        return UiPump.Run(async () =>
        {
            await using var runtime = new MvvmRuntime(); await using var ui = Context(runtime); var a = await Node(ui, "A"); var b = await Node(ui, "B"); var vm = new OwnedVm(); a.SetViewModel("Player", vm); b.SetViewModel("Player", vm);
            var first = new Click(); var second = new Click(); a.BindCommand("Player.Wait", first); b.BindCommand("Player.Wait", second); first.Press(); await vm.Started.Task;
            Assert.False(first.Enabled); Assert.False(second.Enabled); vm.Finish.SetResult(); await Task.Yield(); runtime.ObserveTasks(); Assert.True(first.Enabled); Assert.True(second.Enabled);
        });
    }
    [Theory]
    [InlineData("idle")]
    [InlineData("node")]
    [InlineData("context")]
    public async Task ParallelFailuresKeepAllOriginalErrorsAcrossObservationAndCleanup(string wait)
    {
        var runtime = new MvvmRuntime();
        var ui = Context(runtime);
        var node = await Node(ui, "Shop");
        var cancellation = new CancellationToken(canceled: true);
        var first = new IOException("prices");
        var second = new IOException("images");
        var third = new IOException("rows");
        var late = new TaskCompletionSource();
        var prices = Task.FromException(first);
        var imagesAndRows = Task.WhenAll(Task.FromException(second), Task.FromException(third));
        node.ObserveMvvmTask(Task.FromCanceled(cancellation));
        node.ObserveMvvmTask(prices);
        node.ObserveMvvmTask(prices);
        node.ObserveMvvmTask(imagesAndRows);
        node.ObserveMvvmTask(late.Task);

        var waiting = wait switch
        {
            "node" => node.DisposeAsync().AsTask(),
            "context" => ui.DisposeAsync().AsTask(),
            _ => ui.WhenMvvmIdleAsync()
        };
        Assert.False(waiting.IsCompleted);
        late.SetResult();
        Assert.Same(first, await Assert.ThrowsAsync<IOException>(() => waiting));
        Assert.Same(first, await Assert.ThrowsAsync<IOException>(() => ui.DisposeAsync().AsTask()));
        Assert.Collection(UIFailure.GetSecondaryExceptions(first),
            error => Assert.Same(second, error),
            error => Assert.Same(third, error),
            error => Assert.Equal(cancellation, Assert.IsAssignableFrom<OperationCanceledException>(error).CancellationToken));
    }

    [Fact]
    public async Task ContextShutdownIncludesFailuresFromEachNodeAndTheRuntimeOnlyOnce()
    {
        var ui = Context(new MvvmRuntime());
        var shop = await Node(ui, "Shop");
        var bag = await Node(ui, "Bag");
        var failures = new[] { new IOException("prices"), new IOException("offers"), new IOException("items"), new IOException("icons") };
        shop.ObserveMvvmTask(Task.FromException(failures[0]));
        shop.ObserveMvvmTask(Task.FromException(failures[1]));
        bag.ObserveMvvmTask(Task.FromException(failures[2]));
        bag.ObserveMvvmTask(Task.FromException(failures[3]));
        var primary = await Assert.ThrowsAsync<IOException>(() => ui.DisposeAsync().AsTask());
        var others = UIFailure.GetSecondaryExceptions(primary);
        Assert.Contains(primary, failures);
        Assert.Equal(3, others.Count);
        Assert.All(failures.Where(error => !ReferenceEquals(error, primary)), error => Assert.Contains(error, others));
    }

    [Fact]
    public async Task FrameObserverDoesNotSnapshotPendingTasksAndDrainsCompletedOnesOnce()
    {
        await using var runtime = new MvvmRuntime();
        var pending = new TaskCompletionSource();
        runtime.Observe(pending.Task);
        var error = new IOException("completion");
        runtime.Observe(Task.FromException(error));
        Assert.Same(error, Assert.Throws<IOException>(runtime.ObserveTasks));
        runtime.ObserveTasks();
        Assert.Equal(1, runtime.PendingTaskCount);
        var start = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 128; frame++)
            runtime.ObserveTasks();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        pending.SetResult();
        await runtime.WhenIdleAsync();
        Assert.Equal(0, runtime.PendingTaskCount);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public async Task RepeatedObservationOfCancelledTaskPreservesCancellation()
    {
        var runtime = new MvvmRuntime();
        var token = new CancellationToken(canceled: true);
        var canceled = Task.FromCanceled(token);
        runtime.Observe(canceled);
        runtime.Observe(canceled);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(runtime.WhenIdleAsync);
        Assert.Equal(token, error.CancellationToken);
        Assert.Same(error, await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runtime.DisposeAsync().AsTask()));
        Assert.Empty(UIFailure.GetSecondaryExceptions(error));
    }

    [Fact]
    public async Task CommandReturningWhenAllRetainsAllBusinessFailures()
    {
        var runtime = new MvvmRuntime();
        var ui = Context(runtime);
        var node = await Node(ui, "Shop");
        var first = new IOException("order");
        var second = new IOException("receipt");
        node.SetViewModel("Cart", new ClosingVm { Action = _ => Task.WhenAll(Task.FromException(first), Task.FromException(second)) });
        var button = new Click();
        node.BindCommand("Cart.Close", button);
        button.Press();
        Assert.Same(first, await Assert.ThrowsAsync<IOException>(runtime.WhenIdleAsync));
        Assert.Same(second, Assert.Single(UIFailure.GetSecondaryExceptions(first)));
        Assert.Same(first, await Assert.ThrowsAsync<IOException>(() => ui.DisposeAsync().AsTask()));
    }

    [Fact]
    public async Task FrameObserverPreservesEveryFaultFromAnObservedWhenAll()
    {
        await using var runtime = new MvvmRuntime();
        var first = new IOException("primary");
        var second = new IOException("secondary");
        runtime.Observe(Task.WhenAll(Task.FromException(first), Task.FromException(second)));
        Assert.Same(first, Assert.Throws<IOException>(runtime.ObserveTasks));
        Assert.Same(second, Assert.Single(UIFailure.GetSecondaryExceptions(first)));
        runtime.ObserveTasks();
    }

    [Fact] public async Task AsyncFailureKeepsIdentityInObserverAndCleanup()
    {
        var log = new Log(); var runtime = new MvvmRuntime(log); var ui = Context(runtime); var node = await Node(ui, "A"); var vm = new OwnedVm(); node.SetViewModel("Player", vm); var button = new Click(); node.BindCommand("Player.Fail", button); button.Press();
        Assert.Same(vm.Error, Assert.Throws<IOException>(() => runtime.ObserveTasks())); Assert.Same(vm.Error, Assert.Single(log.Errors));
        Assert.Same(vm.Error, await Assert.ThrowsAsync<IOException>(() => node.DisposeAsync().AsTask())); await runtime.DisposeAsync(); await ui.DisposeAsync();
    }
    [Fact] public async Task ScopeDisposalCancelsAndAwaitsItsCommand()
    {
        var runtime = new MvvmRuntime(new Log()); var ui = Context(runtime); var node = await Node(ui, "A"); var vm = new OwnedVm(); node.SetViewModel("Player", vm); var button = new Click(); node.BindCommand("Player.Wait", button); button.Press(); await vm.Started.Task;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => node.DisposeAsync().AsTask());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runtime.DisposeAsync().AsTask()); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ui.DisposeAsync().AsTask());
    }
    [Theory]
    [InlineData("node", false)] [InlineData("node", true)]
    [InlineData("ancestor", false)] [InlineData("context", true)]
    [InlineData("runtime", false)] [InlineData("runtime", true)]
    public Task CommandCanAwaitClosureAndVmLivesUntilCommandFinishes(string owner, bool yieldFirst)
    {
        return UiPump.Run(async () =>
        {
            var runtime = new MvvmRuntime(new Log()); var ui = Context(runtime);
            var parent = await Node(ui, "Parent"); var node = new UINode(); await node.AttachAsync(parent, "Window", initiallyVisible: true);
            var vm = node.CreateViewModel<ClosingVm>("Dialog");
            var closed = new TaskCompletionSource(); var finish = new TaskCompletionSource();
            vm.Action = async token =>
            {
                if (yieldFirst) await Task.Yield();
                if (owner == "node") await node.DisposeAsync();
                else if (owner == "ancestor") await parent.DisposeAsync();
                else if (owner == "context") await ui.DisposeAsync();
                else await runtime.DisposeAsync();
                Assert.Equal(0, vm.Disposals); Assert.False(token.IsCancellationRequested);
                closed.SetResult(); await finish.Task;
            };
            var button = new Click(); node.BindCommand("Dialog.Close", button); button.Press();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(0, vm.Disposals);
            var idle = runtime.WhenIdleAsync(); Assert.False(idle.IsCompleted);
            var disposal = runtime.DisposeAsync().AsTask(); Assert.False(disposal.IsCompleted);
            finish.SetResult(); await disposal.WaitAsync(TimeSpan.FromSeconds(3)); await idle;
            Assert.Equal(1, vm.Disposals); Assert.True(runtime.IsDisposed);
            await ui.DisposeAsync();
        });
    }
    private sealed class QueuedCloseGate : IUITransition, IUITransitionRun
    {
        public readonly TaskCompletionSource Finish = new();
        public IUITransitionRun Create(TransitionContext context) => this;
        public Task PlayAsync(CancellationToken token) => Finish.Task.WaitAsync(token);
        public void Restore() { }
    }
    [Fact] public Task CommandCanAwaitSelfCloseQueuedBehindAnotherWindowOperation()
    {
        return FrameTest.Run(async () =>
        {
            await using var runtime = new MvvmRuntime(new Log()); await using var ui = Context(runtime);
            ui.Register(() => new UINode(), windowMode: WindowInstanceMode.Multiple);
            var panels = new PanelContainerNode(); await panels.AttachAsync(ui.Root, "Windows");
            var blocker = await panels.OpenAsync<UINode>(); var node = await panels.OpenAsync<UINode>();
            var gate = new QueuedCloseGate(); blocker.Transition = gate;
            var blocking = blocker.HideAsync();
            Assert.True(blocker.IsInteractive);
            FrameTest.Tick();
            var duringHide = (blocker.IsInteractive, node.IsInteractive);
            var vm = node.CreateViewModel<ClosingVm>("Dialog");
            vm.Action = async token => { await node.CloseAsync(); Assert.False(token.IsCancellationRequested); Assert.Equal(0, vm.Disposals); };
            var button = new Click(); node.BindCommand("Dialog.Close", button); button.Press();
            Assert.Equal(NodeState.Ready, node.State); gate.Finish.SetResult(); await blocking;
            await runtime.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal((false, true), duringHide);
            Assert.Equal(NodeState.Disposed, node.State); Assert.Equal(1, vm.Disposals);
        });
    }

    [Fact] public async Task ExternalCloseCancelsCommandAndWaitsBeforeReleasingVm()
    {
        var runtime = new MvvmRuntime(new Log()); var ui = Context(runtime); var node = await Node(ui, "Window");
        var vm = node.CreateViewModel<ClosingVm>("Dialog"); var cancelled = new TaskCompletionSource(); var finish = new TaskCompletionSource();
        vm.Action = async token =>
        {
            using var registration = token.Register(() => cancelled.SetResult());
            await cancelled.Task; Assert.Equal(0, vm.Disposals); await finish.Task;
        };
        var button = new Click(); node.BindCommand("Dialog.Close", button); button.Press();
        var close = node.DisposeAsync().AsTask(); await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(close.IsCompleted); Assert.Equal(0, vm.Disposals);
        finish.SetResult(); await close.WaitAsync(TimeSpan.FromSeconds(3)); Assert.Equal(1, vm.Disposals);
        await runtime.DisposeAsync(); await ui.DisposeAsync();
    }
    [Fact] public Task SelfCloseStillCancelsOtherCommandsAndWaitsForThem()
    {
        return UiPump.Run(async () =>
        {
            await using var runtime = new MvvmRuntime(new Log()); await using var ui = Context(runtime); var node = await Node(ui, "Window");
            var vm = node.CreateViewModel<ClosingVm>("Dialog"); var cancelled = new TaskCompletionSource(); var finish = new TaskCompletionSource(); var closed = false;
            vm.OtherAction = async token => { using var registration = token.Register(() => cancelled.SetResult()); await finish.Task; };
            vm.Action = async token => { await node.DisposeAsync(); Assert.False(token.IsCancellationRequested); closed = true; };
            var other = new Click(); var close = new Click(); node.BindCommand("Dialog.Other", other); node.BindCommand("Dialog.Close", close);
            other.Press(); close.Press(); await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(3)); Assert.False(closed); Assert.Equal(0, vm.Disposals);
            finish.SetResult(); await runtime.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(3)); Assert.True(closed); Assert.Equal(1, vm.Disposals);
        });
    }
    [Fact] public async Task FailureAfterSelfCloseAndDeferredReleaseKeepsOriginalException()
    {
        var log = new Log(); var runtime = new MvvmRuntime(log); var ui = Context(runtime); var node = await Node(ui, "Window");
        var vm = node.CreateViewModel<ClosingVm>("Dialog"); var original = new IOException("after close"); var cleanup = new InvalidOperationException("VM release"); vm.ReleaseError = cleanup;
        vm.Action = async _ => { await node.DisposeAsync(); throw original; };
        var button = new Click(); node.BindCommand("Dialog.Close", button); button.Press();
        Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => runtime.WhenIdleAsync()));
        Assert.Equal(1, vm.Disposals); Assert.Contains(original, log.Errors);
        Assert.Contains(cleanup, Assert.IsType<List<Exception>>(original.Data[UIFailure.SecondaryExceptionsKey]));
        Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => runtime.DisposeAsync().AsTask())); Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => ui.DisposeAsync().AsTask()));
    }

    [Fact] public async Task IdleWaitsForDeferredAsyncReleaseEvenAfterCommandFailure()
    {
        var runtime = new MvvmRuntime(new Log()); var ui = Context(runtime); var node = await Node(ui, "Window");
        var vm = node.CreateViewModel<ClosingVm>("Dialog"); var releaseStarted = new TaskCompletionSource(); var releaseFinish = new TaskCompletionSource();
        var original = new IOException("command failed after closing");
        vm.Release = async () => { releaseStarted.SetResult(); await releaseFinish.Task; };
        vm.Action = async _ => { await node.DisposeAsync(); throw original; };
        var button = new Click(); node.BindCommand("Dialog.Close", button); button.Press();
        await releaseStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var idle = runtime.WhenIdleAsync(); Assert.False(idle.IsCompleted); Assert.Equal(0, vm.Disposals);
        releaseFinish.SetResult(); Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => idle)); Assert.Equal(1, vm.Disposals);
        Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => runtime.DisposeAsync().AsTask())); Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => ui.DisposeAsync().AsTask()));
    }

    [Fact] public async Task SelfShutdownDeferredSharedReleaseFailureIsObserved()
    {
        var log = new Log(); var runtime = new MvvmRuntime(log); var ui = Context(runtime); var node = await Node(ui, "Window");
        var original = new IOException("shared asset release"); var assets = new Assets { ReleaseError = original };
        var shared = runtime.GetSharedViewModel(new OwnedVm(), assets); var vm = node.CreateViewModel<ClosingVm>("Dialog");
        vm.Action = _ => runtime.DisposeAsync().AsTask();
        var button = new Click(); node.BindCommand("Dialog.Close", button); button.Press();
        Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => runtime.WhenIdleAsync()));
        Assert.Equal(1, shared.Disposals); Assert.Equal(1, vm.Disposals); Assert.Contains(original, log.Errors);
        Assert.Same(original, Assert.Throws<IOException>(() => runtime.ObserveTasks()));
        runtime.ObserveTasks(); Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => ui.DisposeAsync().AsTask()));
    }

    [Fact]
    public Task AncestorCancellationReachesItsCommandBeforeWaitingForChildren()
    {
        return UiPump.Run(async () =>
        {
            var host = new ManualHost();
            await using var runtime = new MvvmRuntime(host);
            await using var ui = new UIContext(host, new Loader(), host);
            ui.ConfigureMvvm(runtime);
            var parent = await Node(ui, "Parent");
            var child = new UINode();
            await child.AttachAsync(parent, "Child", initiallyVisible: true);
            var parentVm = parent.CreateViewModel<ClosingVm>("Dialog");
            var childVm = child.CreateViewModel<ClosingVm>("Dialog");
            var parentCancelled = new TaskCompletionSource();
            parentVm.Action = async token =>
            {
                using var registration = token.Register(() => parentCancelled.SetResult());
                await parentCancelled.Task;
            };
            childVm.Action = _ => parentCancelled.Task;
            var parentButton = new Click();
            var childButton = new Click();
            parent.BindCommand("Dialog.Close", parentButton);
            child.BindCommand("Dialog.Close", childButton);
            parentButton.Press();
            childButton.Press();
            await parent.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(1, parentVm.Disposals);
            Assert.Equal(1, childVm.Disposals);
            Assert.Empty(host.Errors);
        });
    }

    [Theory]
    [InlineData("success", false)]
    [InlineData("fault", false)]
    [InlineData("cancel", false)]
    [InlineData("success", true)]
    public async Task WorkerCompletionWaitsForUiObservation(string result, bool inlinePosts)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(inlinePosts ? new InlineContext() : null);
        try
        {
            var host = new ManualHost();
            var runtime = new MvvmRuntime(host);
            var frames = new MvvmFrameDriver();
            frames.Attach(runtime);
            var ui = new UIContext(host, new Loader(), host);
            ui.ConfigureMvvm(runtime);
            var node = await Node(ui, "Order");
            var vm = node.CreateViewModel<ClosingVm>("Dialog");
            var action = new TaskCompletionSource();
            var failure = new IOException("payment failed");
            var canceled = new CancellationToken(canceled: true);
            CancellationToken lifetime = default;
            vm.Action = token =>
            {
                lifetime = token;
                return action.Task;
            };
            var button = new RecordingButton();
            node.BindCommand("Dialog.Close", button);
            button.Press();
            var idle = result == "success" ? runtime.WhenIdleAsync() : null;
            Exception? offThread = null;
            var worker = new Thread(() =>
            {
                if (result == "cancel") action.SetCanceled(canceled);
                else if (result == "fault") action.SetException(failure);
                else action.SetResult();
                offThread = Record.Exception(runtime.ObserveTasks);
            });
            worker.Start();
            Assert.True(worker.Join(TimeSpan.FromSeconds(3)));

            Assert.IsType<InvalidOperationException>(offThread);
            if (idle != null) Assert.False(idle.IsCompleted);
            var model = (IMvvmObject)vm;
            Assert.True(runtime.IsRunning(model, "Close"));
            Assert.Equal(2, button.Changes.Count);
            Assert.Empty(host.Errors);
            Assert.Equal(1, runtime.PendingTaskCount);
            Assert.NotNull(lifetime.WaitHandle);

            var error = Record.Exception(frames.Tick);
            if (idle != null) Assert.True(idle.IsCompletedSuccessfully);
            if (result == "cancel")
                Assert.Equal(canceled, Assert.IsAssignableFrom<OperationCanceledException>(error).CancellationToken);
            else if (result == "fault") Assert.Same(failure, error);
            else Assert.Null(error);
            if (error != null) Assert.Same(error, Assert.Single(host.Errors));
            Assert.False(runtime.IsRunning(model, "Close"));
            Assert.Equal(new[] { (true, host.ThreadId), (false, host.ThreadId), (true, host.ThreadId) }, button.Changes);
            Assert.Throws<ObjectDisposedException>(() => lifetime.WaitHandle);
            Assert.Equal(0, runtime.PendingTaskCount);
            frames.Tick();
            await runtime.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(3));
            var cleanup = await Record.ExceptionAsync(() => ui.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.Same(error, cleanup);
            Assert.Equal(1, vm.Disposals);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommandDrainsOnUiWhenUnrelatedWorkerFinishesLast(bool closeNode)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            var host = new ManualHost();
            var runtime = new MvvmRuntime(host);
            var ui = new UIContext(host, new Loader(), host);
            ui.ConfigureMvvm(runtime);
            var node = await Node(ui, "Order");
            var vm = node.CreateViewModel<ClosingVm>("Dialog");
            var action = new TaskCompletionSource();
            vm.Action = _ => action.Task;
            var receipt = MvvmExtensions.Scope(node).Run((IMvvmObject)vm, "Close", null);
            var other = new TaskCompletionSource();
            node.ObserveMvvmTask(other.Task);
            var waiting = closeNode ? node.DisposeAsync().AsTask() : runtime.WhenIdleAsync();
            var failure = new IOException("order");
            action.SetException(failure);
            Assert.True(receipt.IsFaulted);
            var worker = new Thread(other.SetResult);
            worker.Start();
            Assert.True(worker.Join(TimeSpan.FromSeconds(3)));
            Assert.False(waiting.IsCompleted);
            var observed = Record.Exception(runtime.ObserveTasks);
            if (closeNode) Assert.Same(failure, observed);
            else Assert.Null(observed);
            Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(3))));
            Assert.Equal(0, runtime.PendingTaskCount);
            if (closeNode) await ui.DisposeAsync();
            else Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => ui.DisposeAsync().AsTask()));
            Assert.Equal(1, vm.Disposals);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FrameDriverKeepsDisposedRuntimeUntilLastIdleCallbackArrives(bool fail)
    {
        var previous = SynchronizationContext.Current;
        using var posts = new BlockingCollection<Action>();
        SynchronizationContext.SetSynchronizationContext(new HeldPosts(posts));
        try
        {
            var runtime = new MvvmRuntime();
            var driver = new MvvmFrameDriver();
            driver.Attach(runtime);
            var task = new TaskCompletionSource();
            runtime.Observe(task.Task);
            var first = runtime.WhenIdleAsync();
            var second = runtime.WhenIdleAsync();
            var failure = new IOException("order");
            var worker = new Thread(() =>
            {
                if (fail) task.SetException(failure);
                else task.SetResult();
            });
            worker.Start();
            Assert.True(worker.Join(TimeSpan.FromSeconds(3)));

            // Observation and shutdown finish before either posted waiter reaches the UI queue.
            var observed = Record.Exception(driver.Tick);
            if (fail) Assert.Same(failure, observed);
            else Assert.Null(observed);
            Assert.Equal(0, runtime.PendingTaskCount);
            Assert.True(runtime.DisposeAsync().IsCompletedSuccessfully);
            driver.Tick();
            Assert.True(runtime.IsDisposed);
            Assert.False(driver.IsEmpty);
            Assert.False(first.IsCompleted);
            Assert.False(second.IsCompleted);

            for (int delivered = 1; delivered <= 2; delivered++)
            {
                Assert.True(posts.TryTake(out var callback, TimeSpan.FromSeconds(3)));
                var dispatch = new Thread(callback.Invoke);
                dispatch.Start();
                Assert.True(dispatch.Join(TimeSpan.FromSeconds(3)));
                driver.Tick();
                Assert.Equal(delivered, (first.IsCompleted ? 1 : 0) + (second.IsCompleted ? 1 : 0));
                Assert.Equal(delivered == 2, driver.IsEmpty);
            }
            foreach (var idle in new[] { first, second })
            {
                if (fail) Assert.Same(failure, idle.Exception!.InnerException);
                else Assert.True(idle.IsCompletedSuccessfully);
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkerDisposalResumesAssetAndVmCleanupOnUi(bool assetFirst)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            var host = new ManualHost();
            var runtime = new MvvmRuntime(host);
            var ui = new UIContext(host, new Loader(), host);
            var assets = new Assets();
            ui.ConfigureMvvm(runtime, assets: assets);
            var node = await Node(ui, "Order");
            // The scope releases its two owned models in reverse creation order.
            if (!assetFirst) node.CreateViewModel<OwnedVm>("Asset");
            var dialog = node.CreateViewModel<ClosingVm>("Dialog");
            if (assetFirst) node.CreateViewModel<OwnedVm>("Asset");

            var calls = new List<(string Step, int Thread)>();
            var pending = new TaskCompletionSource();
            assets.Disposing = () =>
            {
                calls.Add(("dispose asset", Environment.CurrentManagedThreadId));
                return assetFirst ? new ValueTask(pending.Task) : default;
            };
            assets.Releasing = () =>
            {
                calls.Add(("release asset", Environment.CurrentManagedThreadId));
            };
            dialog.Release = () =>
            {
                calls.Add(("dispose dialog", Environment.CurrentManagedThreadId));
                return assetFirst ? Task.CompletedTask : pending.Task;
            };
            var original = new IOException("order");
            var cleanup = new InvalidOperationException("cleanup");
            dialog.Action = async _ =>
            {
                await node.DisposeAsync();
                throw original;
            };
            var button = new Click();
            node.BindCommand("Dialog.Close", button);
            button.Press();
            var idle = runtime.WhenIdleAsync();
            Assert.Single(calls);
            var worker = new Thread(() => pending.SetException(cleanup));
            worker.Start();
            Assert.True(worker.Join(TimeSpan.FromSeconds(3)));
            Assert.Single(calls);
            Assert.Empty(assets.Released);
            Assert.False(idle.IsCompleted);

            runtime.ObserveTasks();
            Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => idle.WaitAsync(TimeSpan.FromSeconds(3))));
            Assert.Same(cleanup, Assert.Single(UIFailure.GetSecondaryExceptions(original)));
            Assert.Equal(new Exception[] { original, cleanup }, host.Errors);
            var disposeAsset = ("dispose asset", host.ThreadId);
            var releaseAsset = ("release asset", host.ThreadId);
            var disposeDialog = ("dispose dialog", host.ThreadId);
            Assert.Equal(assetFirst
                ? new[] { disposeAsset, releaseAsset, disposeDialog }
                : new[] { disposeDialog, disposeAsset, releaseAsset }, calls);
            Assert.Single(assets.Released);
            Assert.Equal(0, runtime.PendingTaskCount);
            Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => ui.DisposeAsync().AsTask()));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task WorkerAssetCleanupReturnsToUiForTheNextVmAndNode(bool fail, bool disposeContext)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            var host = new ManualHost();
            var runtime = new MvvmRuntime(host);
            var frames = new MvvmFrameDriver();
            frames.Attach(runtime);
            var ui = new UIContext(host, new Loader(), host);
            var assets = new Assets();
            ui.ConfigureMvvm(runtime, assets: assets);
            var calls = new List<(string Step, int Thread)>();
            var node = new DisposingNode(() => calls.Add(("node", Environment.CurrentManagedThreadId)));
            await node.AttachAsync(ui.Root, "Order");
            var dialog = node.CreateViewModel<ClosingVm>("Dialog");
            node.CreateViewModel<OwnedVm>("Asset");
            var pending = new TaskCompletionSource(disposeContext
                ? TaskCreationOptions.RunContinuationsAsynchronously : TaskCreationOptions.None);
            assets.Disposing = () => new ValueTask(pending.Task);
            assets.Releasing = () => calls.Add(("asset", Environment.CurrentManagedThreadId));
            dialog.Release = () =>
            {
                calls.Add(("dialog", Environment.CurrentManagedThreadId));
                return Task.CompletedTask;
            };

            var close = (disposeContext ? ui.DisposeAsync() : node.DisposeAsync()).AsTask();
            var failure = new IOException("asset cleanup");
            var worker = new Thread(() =>
            {
                if (fail) pending.SetException(failure);
                else pending.SetResult();
            });
            worker.Start();
            Assert.True(worker.Join(TimeSpan.FromSeconds(3)));
            Assert.Empty(calls);
            Assert.False(close.IsCompleted);

            // A frame can run under a different context than the original disposal request.
            SynchronizationContext.SetSynchronizationContext(new InlineContext());
            Assert.True(SpinWait.SpinUntil(() =>
            {
                frames.Tick();
                if (disposeContext) host.Pump();
                return close.IsCompleted;
            }, TimeSpan.FromSeconds(3)));
            Assert.Equal(new[] { ("asset", host.ThreadId), ("dialog", host.ThreadId), ("node", host.ThreadId) }, calls);
            if (fail)
            {
                Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => close));
                Assert.Contains(failure, host.Errors);
            }
            else
            {
                await close;
                Assert.Empty(host.Errors);
            }
            Assert.Equal(NodeState.Disposed, node.State);
            Assert.Null(node.Parent);
            // A failed scope must already be unregistered when its context shuts down.
            if (!disposeContext) await ui.DisposeAsync();
            Assert.True(runtime.IsDisposed);
            Assert.Single(assets.Released);
            Assert.Equal(1, dialog.Disposals);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public Task WorkerCompletionUnblocksCloseAndIdleOnUiPump()
    {
        return UiPump.Run(async () =>
        {
            var host = new ManualHost();
            await using var runtime = new MvvmRuntime(host);
            await using var ui = new UIContext(host, new Loader(), host);
            ui.ConfigureMvvm(runtime);
            var node = await Node(ui, "Order");
            var vm = node.CreateViewModel<ClosingVm>("Dialog");
            var action = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            CancellationToken lifetime = default;
            vm.Action = token =>
            {
                lifetime = token;
                return action.Task;
            };
            var button = new Click();
            node.BindCommand("Dialog.Close", button);
            button.Press();
            var idle = runtime.WhenIdleAsync();
            var closing = node.DisposeAsync().AsTask();
            Assert.True(lifetime.IsCancellationRequested);
            var worker = new Thread(action.SetResult);
            worker.Start();
            Assert.True(worker.Join(TimeSpan.FromSeconds(3)));
            Assert.False(closing.IsCompleted);
            Assert.False(idle.IsCompleted);
            Assert.Equal(0, vm.Disposals);
            await Task.WhenAll(closing, idle).WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(0, runtime.PendingTaskCount);
            Assert.Equal(1, vm.Disposals);
            Assert.Empty(host.Errors);
        });
    }

    [Fact]
    public async Task ViewModelConstructorFailureKeepsIdentityAndAllowsFactoryRetry()
    {
        await using var ui = new UIContext(new Host(), new Loader());
        var node = await Node(ui, "Shop");

        var error = Record.Exception(() => node.CreateViewModel<InventoryVm>("Inventory"));
        Assert.Same(InventoryVm.Failure, error);

        ui.GetMvvm().RegisterFactory(static () => new InventoryVm(7));
        Assert.Equal(7, node.CreateViewModel<InventoryVm>("Inventory").Count);
    }

    [Fact]
    public async Task ViewModelWithArgumentsRequiresAnExplicitFactory()
    {
        await using var ui = new UIContext(new Host(), new Loader());
        var node = await Node(ui, "Shop");
        var error = Assert.Throws<InvalidOperationException>(() => node.CreateViewModel<OrderVm>("Order"));
        Assert.Contains(nameof(OrderVm), error.Message);
        Assert.Contains("RegisterFactory", error.Message);

        ui.GetMvvm().RegisterFactory(static () => new OrderVm(42));
        Assert.Equal(42, node.CreateViewModel<OrderVm>("Order").Id);
    }

    [Fact]
    public async Task ViewModelCreationUsesTheDefiningAssemblyAndHonorsTemplatePriority()
    {
        await using var ui = Context(new MvvmRuntime(), assets: new Assets());
        var node = await Node(ui, "Shop");
        var wallet = node.CreateViewModel<ProviderFixture.WalletVm>("Wallet");
        Assert.NotSame(wallet, node.CreateViewModel<ProviderFixture.WalletVm>("OtherWallet"));

        ui.GetMvvm().RegisterFactory(static () => new OwnedVm { Gold = 1 });
        var template = new OwnedVm { Gold = 9 };
        var clone = node.CreateViewModel<OwnedVm>("Player", template);
        Assert.NotSame(template, clone);
        Assert.Equal(9, clone.Gold);
    }

    [Fact] public async Task ContextAutomaticallyInitializesAndReleasesMvvm()
    {
        var ui = new UIContext(new Host(), new Loader());
        var vm = new OwnedVm(); ui.GetMvvm().RegisterFactory(() => vm);
        var node = await Node(ui, "Window"); Assert.Same(vm, node.CreateViewModel<OwnedVm>("Player"));
        var runtime = ui.GetMvvm(); await ui.DisposeAsync(); Assert.Equal(1, vm.Disposals); Assert.True(runtime.IsDisposed);
    }
    [Fact] public async Task SharedRuntimeIsReleasedByLastContextWithoutManualDisposal()
    {
        var one = new UIContext(new Host(), new Loader()); var two = new UIContext(new Host(), new Loader());
        var retired = two.GetMvvm(); two.ShareMvvm(one); var runtime = one.GetMvvm();
        Assert.Same(runtime, two.GetMvvm()); Assert.True(retired.IsDisposed);
        await one.DisposeAsync(); Assert.False(runtime.IsDisposed);
        await two.DisposeAsync(); Assert.True(runtime.IsDisposed);
    }

}
