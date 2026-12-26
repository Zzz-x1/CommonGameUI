using System.Collections.ObjectModel;
using UIFramework.Tests;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class CollectionItemTests
{
    private class Host : IUIHost
    {
        public void VerifyAccess() { }
        public object? CaptureFocus() => null;
        public bool ContainsFocus(IUIElement scope, object target) => false;
        public bool TryFocus(IUIElement? scope, object? target) => false;
        public void ClearFocus() { }
    }

    private sealed class FrameHost : Host, ITestFrameHost { }

    private sealed class Loader : IUIResourceLoader
    {
        public Task<IUIResource> LoadAsync(string path, CancellationToken token)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class Window : UINode
    {
        public Action<Window> Initialize = _ => { };
        public bool EnterStarted;

        protected override Task OnInitializeAsync(CancellationToken token)
        {
            Initialize(this);
            return Task.CompletedTask;
        }

        protected override Task OnEnteringAsync(LifecycleContext context, CancellationToken token)
        {
            EnterStarted = true;
            return Task.CompletedTask;
        }
    }

    private sealed class Configuration(Action<UINode> apply) : IViewBindingConfiguration
    {
        public IReadOnlyList<ViewModelSource> Sources => Array.Empty<ViewModelSource>();

        public void Apply(UINode node)
        {
            apply(node);
        }
    }

    private sealed class LifecycleProbe : NodeLifecycle
    {
        internal int Initialized, Disposed;

        public override Task InitializeAsync(IUINode node, CancellationToken token)
        {
            Initialized++;
            return Task.CompletedTask;
        }

        public override Task DisposeAsync(IUINode node)
        {
            Disposed++;
            return Task.CompletedTask;
        }
    }

    private static async Task<PanelContainerNode> Panel(UIContext ui)
    {
        var container = new PanelContainerNode();
        await container.AttachAsync(ui.Root, "Windows");
        return container;
    }

    private static async Task<UINode> Owner(UIContext ui, object model)
    {
        var owner = new UINode();
        await owner.AttachAsync(ui.Root, "Inventory", initiallyVisible: true);
        owner.SetViewModel("Player", model);
        return owner;
    }

    [Fact]
    public Task DormantCollectionRebuildsOnWakeAndKeepsItsVm()
    {
        return FrameTest.Run(async () =>
        {
            await using var ui = new UIContext(new FrameHost(), new Loader());
            var panels = await Panel(ui);
            var vm = new CollectionVm { Items = { new() } };
            var list = new SerializedListView();
            var view = new Window { Initialize = node =>
            {
                node.SetViewModel("Player", vm);
                list.Bind(node);
            } };
            ui.Register(() => view, cacheMode: NodeCacheMode.KeepAlive);
            await panels.OpenAsync<Window>();
            var first = Assert.Single(list.Ordered);
            await view.CloseAsync();
            vm.Items.Add(new ParameterVm { Id = 1 });
            ui.GetMvvm().FlushBindings();
            Assert.Empty(list.Ordered);
            Assert.True(first.IsCached);
            Assert.Throws<KeyNotFoundException>(() => first.GetViewModel<object>("Item"));
            Assert.Same(view, await panels.OpenAsync<Window>());
            ui.GetMvvm().FlushBindings();
            Assert.Same(vm, view.GetViewModel<CollectionVm>("Player"));
            Assert.Equal(vm.Items, list.Items);
            Assert.Same(first, list.Ordered[0]);
            await view.CloseAsync();
            await ui.ClearCacheAsync();
            Assert.All(list.Rows, row => Assert.Equal(NodeState.Disposed, row.State));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task InitialCollectionsDelayWindowDisplayForCodeAndConfigurationBindings(bool configured)
    {
        return FrameTest.Run(async () =>
        {
            await using var ui = new UIContext(new FrameHost(), new Loader());
            var vm = new CollectionVm { Items = { new(), new() { Id = 1 } } };
            var list = new SerializedListView();
            var prepared = new TaskCompletionSource();
            var background = new TaskCompletionSource();
            var added = new TaskCompletionSource();
            list.Gates.Enqueue(prepared.Task);
            var view = new Window { Initialize = node =>
            {
                node.SetViewModel("Player", vm);
                node.ObserveMvvmTask(background.Task);
                if (!configured)
                    node.GetBinder().Items(list, vm.AsSource().Items, item => item.Id, (_, _) => { });
            } };
            if (configured)
                ui.ConfigureMvvm(configuration: node => node == view ? new Configuration(owner => list.Bind(owner)) : null);
            var panels = await Panel(ui);
            ui.Register(() => view);
            var opening = panels.OpenAsync<Window>();
            FrameTest.Tick();
            try
            {
                Assert.False(opening.IsCompleted);
                Assert.False(view.IsVisible);
                Assert.False(view.EnterStarted);
                prepared.SetResult();
                Assert.Same(view, await opening);
                Assert.Equal(2, list.Ordered.Count);
                Assert.True(view.EnterStarted);
                Assert.False(background.Task.IsCompleted);
                list.Gates.Enqueue(added.Task);
                vm.Items.Add(new ParameterVm { Id = 2 });
                ui.GetMvvm().FlushBindings();
                Assert.True(view.IsInteractive);
                Assert.Equal(2, list.Ordered.Count);
                added.SetResult();
                background.SetResult();
                await ui.WhenMvvmIdleAsync();
                Assert.Equal(3, list.Ordered.Count);
            }
            finally
            {
                prepared.TrySetResult();
                added.TrySetResult();
                background.TrySetResult();
            }
        });
    }

    [Fact]
    public Task NestedInitialCollectionCompletesBeforeItsParentWindowDisplays()
    {
        return FrameTest.Run(async () =>
        {
            await using var ui = new UIContext(new FrameHost(), new Loader());
            var panels = await Panel(ui);
            var vm = new OwnedVm { Items = { new() { Items = { new() } } } };
            var ready = new TaskCompletionSource();
            var nested = new SerializedListView();
            nested.Gates.Enqueue(ready.Task);
            var rule = new BindingRule(ViewBindingKind.Collection, "Item.Items", itemKey: "Gold");
            var outer = new SerializedListView { Template = _ => new TestSlots((rule, nested)) };
            var view = new Window { Initialize = node =>
            {
                node.SetViewModel("Player", vm);
                outer.Bind(node, key: "Gold");
            } };
            ui.Register(() => view);
            var opening = panels.OpenAsync<Window>();
            FrameTest.Tick();
            try
            {
                Assert.False(opening.IsCompleted);
                Assert.False(view.EnterStarted);
                ready.SetResult();
                await opening;
                Assert.Single(outer.Ordered);
                Assert.Single(nested.Ordered);
            }
            finally { ready.TrySetResult(); }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CancelingInitialCollectionDrainsLateRowAndNeverDisplaysWindow(bool disposeContainer)
    {
        return FrameTest.Run(async () =>
        {
            await using var ui = new UIContext(new FrameHost(), new Loader());
            var panels = await Panel(ui);
            var list = new SerializedListView();
            var gate = new TaskCompletionSource();
            list.Gates.Enqueue(gate.Task);
            var view = new Window { Initialize = node =>
            {
                node.SetViewModel("Player", new CollectionVm { Items = { new() } });
                list.Bind(node);
            } };
            ui.Register(() => view);
            using var cancellation = new CancellationTokenSource();
            var opening = panels.OpenAsync<Window>(cancellationToken: cancellation.Token);
            FrameTest.Tick();
            var disposing = disposeContainer ? panels.DisposeAsync().AsTask() : Task.CompletedTask;
            if (!disposeContainer) cancellation.Cancel();
            gate.SetResult();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
            await disposing;
            Assert.False(view.EnterStarted);
            Assert.Equal(NodeState.Disposed, view.State);
            Assert.Empty(list.Ordered);
            Assert.Equal(NodeState.Disposed, Assert.Single(list.Rows).State);
        });
    }

    [Fact]
    public Task InitialCollectionFailureKeepsOriginalErrorAndDisposesRows()
    {
        return FrameTest.Run(async () =>
        {
            var ui = new UIContext(new FrameHost(), new Loader());
            var panels = await Panel(ui);
            var list = new SerializedListView();
            var gate = new TaskCompletionSource();
            list.Gates.Enqueue(gate.Task);
            var view = new Window { Initialize = node =>
            {
                node.SetViewModel("Player", new CollectionVm { Items = { new(), new() { Id = 1 } } });
                list.Bind(node);
            } };
            ui.Register(() => view);
            var opening = panels.OpenAsync<Window>();
            FrameTest.Tick();
            var error = new IOException("initial row");
            gate.SetException(error);
            Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => opening));
            Assert.False(view.EnterStarted);
            Assert.Equal(NodeState.Disposed, view.State);
            Assert.Empty(panels.Children);
            Assert.All(list.Rows, row => Assert.Equal(NodeState.Disposed, row.State));
            Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => ui.DisposeAsync().AsTask()));
        });
    }

    [Fact]
    public async Task ClearingRecyclesRowsAndOwnerDisposalReleasesThemOnce()
    {
        await using var ui = new UIContext(new Host(), new Loader());
        var vm = new CollectionVm();
        var owner = await Owner(ui, vm);
        var lifecycle = new LifecycleProbe();
        var list = new SerializedListView { Configure = row => row.AddLifecycle(lifecycle) };
        list.Bind(owner);
        for (int id = 0; id < 100; id++)
            vm.Items.Add(new ParameterVm { Id = id });
        ui.GetMvvm().FlushBindings();
        Assert.Equal(vm.Items, list.Items);
        Assert.Equal(100, list.Placements);
        Assert.Equal(100, lifecycle.Initialized);
        var last = list.Ordered[99];
        Assert.Throws<InvalidOperationException>(() => last.Node.AddLifecycle(new LifecycleProbe()));
        vm.Items.Move(99, 0);
        ui.GetMvvm().FlushBindings();
        Assert.Same(last, list.Ordered[0]);
        int before = list.LayoutChanges;
        vm.Items.Clear();
        ui.GetMvvm().FlushBindings();
        Assert.Equal(before + 1, list.LayoutChanges);
        Assert.Empty(list.Ordered);
        Assert.Equal(0, lifecycle.Disposed);
        await owner.DisposeAsync();
        Assert.Equal(100, lifecycle.Disposed);
    }
}

[ViewModel]
public class CollectionVm
{
    [FieldNotify] public ObservableCollection<ParameterVm> Items { get; set; } = new();
}
