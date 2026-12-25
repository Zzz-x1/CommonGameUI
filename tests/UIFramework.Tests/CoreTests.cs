using UIFramework;
using Xunit;

namespace UIFramework.Tests;

public class MemoryElement : IUIElement
{
    public bool Visible, Interactive;
    public int Disposals;
    public Exception? DisposeFailure;
    public Exception? EnableFailure, RestoreOrderFailure;
    public Action? Disabled;
    public void SetVisible(bool value) => Visible = value;
    public void SetInteractive(bool value)
    {
        if (value && EnableFailure != null) throw EnableFailure;
        Interactive = value;
        if (!value) Disabled?.Invoke();
    }
    public int Raises;
    public void BringToFront()
    {
        Raises++;
    }
    public object CaptureOrder() => 0;
    public void RestoreOrder(object order)
    {
        if (RestoreOrderFailure != null) throw RestoreOrderFailure;
    }
    internal void Release()
    {
        Disposals++;
        if (DisposeFailure != null) throw DisposeFailure;
    }
    public ValueTask DisposeAsync()
    {
        Release();
        return default;
    }
}

public sealed record MemoryFocus(IUIElement Scope);

public sealed class TestHost : IUIHost, ITestFrameHost, IUILog, IUIResourceLoader
{
    public readonly List<Exception> Errors = new();
    public readonly List<MemoryElement> Loaded = new();
    public readonly List<MemoryResource> Resources = new();
    public Exception? LoadFailure;
    public TaskCompletionSource<bool>? LoadGate;
    public TaskCompletionSource<bool>? ResourceCreated;
    public TaskCompletionSource<Exception>? ErrorReported;
    public object? Focus;
    public void VerifyAccess() { }
    public object? CaptureFocus() => Focus;
    public bool ContainsFocus(IUIElement scope, object target) =>
        ReferenceEquals(scope, target is MemoryFocus child ? child.Scope : target);
    public bool TryFocus(IUIElement? scope, object? target)
    {
        if (scope != null && target != null && !ContainsFocus(scope, target)) return false;
        var display = target is MemoryFocus child ? child.Scope : target ?? scope;
        if (display is MemoryElement { Interactive: false }) return false;
        Focus = target ?? scope;
        return Focus != null;
    }
    public void ClearFocus() => Focus = null;
    public void Error(string message) => new ConsoleUILog().Error(message);
    public void Exception(Exception exception, string context) { Errors.Add(exception); ErrorReported?.TrySetResult(exception); }
    public async Task<IUIResource> LoadAsync(string resource, CancellationToken token)
    {
        if (LoadGate != null) await LoadGate.Task.WaitAsync(token);
        if (LoadFailure != null) throw LoadFailure;
        token.ThrowIfCancellationRequested();
        var loaded = new MemoryResource(this); Resources.Add(loaded); ResourceCreated?.TrySetResult(true); return loaded;
    }
}

public sealed class MemoryResource(TestHost host) : IPrewarmableUIResource
{
    public int Disposals;
    public Action? OnDispose;
    public Exception? InstantiateFailure, DisposeFailure;
    private MemoryElement? _prepared;

    private MemoryElement Create()
    {
        if (InstantiateFailure != null) throw InstantiateFailure;
        var element = new MemoryElement();
        host.Loaded.Add(element);
        return element;
    }

    public void PrewarmInstance()
    {
        _prepared ??= Create();
    }

    public IUIElement Instantiate(IUIElement? mount)
    {
        var element = _prepared ?? Create();
        _prepared = null;
        return element;
    }

    public void Dispose()
    {
        Disposals++;
        _prepared?.Release();
        _prepared = null;
        OnDispose?.Invoke();
        if (DisposeFailure != null) throw DisposeFailure;
    }
}

public class CounterView : UINode
{
    public int Initialized, Entered, Exited, Activated;
    public Exception? InitializeFailure, EnterFailure, DisposeFailure;
    public Task? ExitPreparation;
    protected override Task OnInitializeAsync(CancellationToken token)
    { Initialized++; if (InitializeFailure != null) throw InitializeFailure; return Task.CompletedTask; }
    protected override Task OnEnteringAsync(LifecycleContext context, CancellationToken token)
    { Entered++; if (EnterFailure != null) throw EnterFailure; return Task.CompletedTask; }
    protected override Task OnExitingAsync(LifecycleContext context, CancellationToken token)
    {
        Exited++;
        return ExitPreparation ?? Task.CompletedTask;
    }
    protected override void OnActivated(StateChangeContext context) => Activated++;
    protected override Task OnDisposeAsync() { if (DisposeFailure != null) throw DisposeFailure; return Task.CompletedTask; }
}

public sealed class ArgumentView : UINode<string> { }
public sealed class BoolDialog : DialogNode<bool>
{
    public Exception? ExitFailure;
    protected override Task OnExitingAsync(LifecycleContext context, CancellationToken token)
    {
        return ExitFailure == null ? Task.CompletedTask : Task.FromException(ExitFailure);
    }
}
public sealed class ReentrantView : UINode
{
    protected override async Task OnEnteringAsync(LifecycleContext context, CancellationToken token) => await Context.DisposeAsync();
}
public sealed class SlowView : UINode
{
    protected override Task OnEnteringAsync(LifecycleContext context, CancellationToken token) => Task.Delay(Timeout.Infinite, token);
}
public sealed class FailureTransition(Exception failure) : IUITransition, IUITransitionRun
{
        public IUITransitionRun Create(TransitionContext context) => this; public void Restore() { }
    public Task PlayAsync(CancellationToken token) => throw failure;
}

public class CoreTests
{
    private sealed class FailingPage : CounterView
    {
    }

    private static (UIContext UI, TestHost Host) Create()
    {
        var host = new TestHost(); return (new UIContext(host, host, host), host);
    }
    private static async Task<T> Attach<T>(UIContext ui) where T : UINode, new()
    {
        var node = new T(); await node.AttachAsync(ui.Root, typeof(T).Name); return node;
    }

    [Fact] public async Task RootIsStableAndHasNoProjectChildren()
    {
        var (ui, _) = Create(); Assert.Same(ui.Root, ui.Root); Assert.Empty(ui.Root.Children);
        Assert.True(ui.Root.IsVisible); await ui.DisposeAsync(); Assert.Equal(NodeState.Disposed, ui.Root.State);
    }

    [Fact] public Task EmbeddedTabsDoNotLoadOrCloneAndKeepInstances() => FrameTest.Run(async () =>
    {
        var (ui, host) = Create(); var tabs = await Attach<TabContainerNode>(ui);
        var a = new CounterView(); var b = new CounterView();
        var displayA = new MemoryElement { Visible = true }; var displayB = new MemoryElement { Visible = true };
        await tabs.BindAsync("A", a, displayA); await tabs.BindAsync("B", b, displayB);
        Assert.False(displayA.Visible); Assert.False(displayB.Visible);
        await tabs.SwitchAsync("A"); await tabs.SwitchAsync("B"); await tabs.SwitchAsync("A");
        Assert.Same(a, tabs.Current); Assert.True(displayA.Visible); Assert.False(displayB.Visible);
        Assert.Equal(1, a.Initialized); Assert.Equal(2, a.Entered); Assert.Empty(host.Loaded);
        await ui.DisposeAsync(); Assert.Equal(1, displayA.Disposals); Assert.Equal(1, displayB.Disposals);
    });

    [Fact] public Task TabsAcceptSeveralBaseNodesAndRejectUnknownOrDuplicateNames() => FrameTest.Run(async () =>
    {
        var (ui, host) = Create(); var tabs = await Attach<TabContainerNode>(ui);
        await tabs.BindAsync("Graphics", new UINode()); await tabs.BindAsync("Audio", new UINode());
        await tabs.SwitchAsync("Graphics");
        await Assert.ThrowsAsync<KeyNotFoundException>(() => tabs.SwitchAsync("missing"));
        Assert.Equal("Graphics", tabs.CurrentName);
        await Assert.ThrowsAsync<InvalidOperationException>(() => tabs.BindAsync("Audio", new UINode()));
        await tabs.SwitchAsync("Audio");
        Assert.Same(tabs.Items["Audio"], tabs.Current);
        Assert.Equal(2, host.Errors.Count); await ui.DisposeAsync();
    });

    [Fact] public Task StackReturnsSameInstanceAndDisposesOnlyPoppedPage() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple); var stack = await Attach<StackContainerNode>(ui);
        var first = await stack.PushAsync<CounterView>(); var second = await stack.PushAsync<CounterView>();
        Assert.False(first.IsVisible); Assert.True(second.IsVisible);
        await stack.PopAsync(playAnimation: true); Assert.Same(first, stack.Current); Assert.True(first.IsVisible);
        Assert.Equal(NodeState.Disposed, second.State); Assert.Equal(1, first.Initialized);
        await stack.PopAsync(playAnimation: true); Assert.Empty(stack.History);
        await stack.PopAsync(playAnimation: true); await ui.DisposeAsync();
    });

    [Fact] public Task IndependentCloseTargetsExactInstance() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple); var panels = await Attach<PanelContainerNode>(ui);
        var first = await panels.OpenAsync<CounterView>(); var second = await panels.OpenAsync<CounterView>();
        await panels.CloseAsync(first); Assert.True(second.IsVisible); Assert.Equal(NodeState.Ready, second.State);
        Assert.Single(panels.Children); await ui.DisposeAsync();
    });

    [Fact] public Task FailedLoadPreservesOriginalExceptionAndCurrentPage() => FrameTest.Run(async () =>
    {
        var (ui, host) = Create(); ui.Register<CounterView>(() => new CounterView(), "page"); var stack = await Attach<StackContainerNode>(ui);
        var first = await stack.PushAsync<CounterView>(); var error = new IOException("raw load error"); host.LoadFailure = error;
        ui.Register<ArgumentView>(() => new ArgumentView(), "other-page");
        var received = await Assert.ThrowsAsync<IOException>(() => stack.PushAsync<ArgumentView>("args"));
        Assert.Same(error, received); Assert.Same(first, stack.Current); Assert.True(first.IsVisible);
        Assert.Single(host.Errors); Assert.Contains("LoadAsync", received.StackTrace); await ui.DisposeAsync();
    });

    [Fact] public Task FailedEnterCleansNewNodeWithoutCommittingHistory() => FrameTest.Run(async () =>
    {
        var (ui, host) = Create(); var stack = await Attach<StackContainerNode>(ui);
        ui.Register<CounterView>(() => new CounterView()); var first = await stack.PushAsync<CounterView>();
        var error = new InvalidOperationException("enter failed");
        ui.Register(() => new FailingPage { EnterFailure = error }, "page");
        Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() => stack.PushAsync<FailingPage>()));
        Assert.Single(stack.History); Assert.Single(stack.Children); Assert.True(first.IsVisible);
        Assert.Equal(1, host.Loaded.Single().Disposals); await ui.DisposeAsync();
    });

    [Fact] public Task CleanupFailureIsAttachedToOriginalRatherThanReplacingIt() => FrameTest.Run(async () =>
    {
        var (ui, host) = Create(); var panels = await Attach<PanelContainerNode>(ui);
        var primary = new IOException("enter"); var cleanup = new InvalidOperationException("dispose");
        ui.Register<CounterView>(() => new CounterView { EnterFailure = primary, DisposeFailure = cleanup }, "page");
        var received = await Assert.ThrowsAsync<IOException>(() => panels.OpenAsync<CounterView>());
        Assert.Same(primary, received); Assert.Contains(cleanup, UIFailure.GetSecondaryExceptions(received));
        Assert.Contains(primary, host.Errors); Assert.Contains(cleanup, host.Errors); Assert.Empty(panels.Children);
        await ui.DisposeAsync();
    });

    [Fact] public Task ConcurrentOperationsExecuteInOrder() => FrameTest.Run(async () =>
    {
        var (ui, host) = Create(); ui.Register<CounterView>(() => new CounterView(), "page", windowMode: WindowInstanceMode.Multiple); var stack = await Attach<StackContainerNode>(ui);
        host.LoadGate = new TaskCompletionSource<bool>(); var pending = stack.PushAsync<CounterView>();
        var next = stack.PushAsync<CounterView>(); Assert.False(next.IsCompleted);
        host.LoadGate.SetResult(true); await Task.WhenAll(pending, next); Assert.Equal(2, stack.History.Count); await ui.DisposeAsync();
    });

    [Fact] public Task DisposingScopeCancelsLoadAndWaitsForCleanup() => FrameTest.Run(async () =>
    {
        var (ui, host) = Create(); ui.Register<CounterView>(() => new CounterView(), "page"); var stack = await Attach<StackContainerNode>(ui);
        host.LoadGate = new TaskCompletionSource<bool>(); var pending = stack.PushAsync<CounterView>();
        await ui.DisposeAsync(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Empty(host.Loaded); Assert.Empty(ui.Root.Children); Assert.Equal(NodeState.Disposed, stack.State);
    });

    [Fact] public Task NestedModalBlocksAllOtherInputAndRestoresFocus() => FrameTest.Run(async () =>
    {
        var (ui, host) = Create(); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var panels = await Attach<PanelContainerNode>(ui); var page = await panels.OpenAsync<CounterView>();
        var modals = await Attach<ModalContainerNode>(ui); var initial = new object(); host.Focus = initial;
        var a = await modals.OpenAsync<CounterView>(); Assert.False(page.IsInteractive);
        var b = await modals.OpenAsync<CounterView>(); Assert.False(a.IsInteractive); Assert.True(b.IsInteractive);
        await modals.CloseAsync(b); Assert.True(a.IsInteractive); Assert.False(page.IsInteractive);
        await modals.CloseAsync(a); Assert.True(page.IsInteractive); Assert.Same(initial, host.Focus);
        await ui.DisposeAsync();
    });

    [Fact] public Task DialogResultReturnsOnlyAfterClosingInstance() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); ui.Register<BoolDialog>(() => new BoolDialog()); var modals = await Attach<ModalContainerNode>(ui);
        var pending = modals.ShowDialogAsync<BoolDialog, bool>();
        FrameTest.Tick();
        var dialog = Assert.IsType<BoolDialog>(modals.Current);
        dialog.Complete(false); Assert.False(await pending); Assert.Null(modals.Current);
        Assert.Equal(NodeState.Disposed, dialog.State); await ui.DisposeAsync();
    });

    [Fact] public Task CallerCancellationClosesWaitingDialogAndPropagatesCancellation() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); ui.Register<BoolDialog>(() => new BoolDialog()); var modals = await Attach<ModalContainerNode>(ui);
        using var cancel = new CancellationTokenSource(); var pending = modals.ShowDialogAsync<BoolDialog, bool>(cancellationToken: cancel.Token);
        cancel.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Null(modals.Current); Assert.Null(ui.InputOwner); await ui.DisposeAsync();
    });

    [Fact] public Task FailedInitializeDestroysDisplayAndDoesNotLeaveChild() => FrameTest.Run(async () =>
    {
        var (ui, host) = Create(); var panels = await Attach<PanelContainerNode>(ui);
        var error = new IOException("initialize"); ui.Register<CounterView>(() => new CounterView { InitializeFailure = error }, "page");
        Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => panels.OpenAsync<CounterView>()));
        Assert.Empty(panels.Children); Assert.Equal(1, host.Loaded.Single().Disposals); await ui.DisposeAsync();
    });

    [Fact] public async Task ReattachDoesNotDestroyExistingNodeOrChangeContext()
    {
        var (ui, _) = Create(); var (other, _) = Create(); var node = await Attach<PanelContainerNode>(ui);
        await Assert.ThrowsAsync<InvalidOperationException>(() => node.AttachAsync(other.Root, "bad"));
        Assert.Same(ui, node.Context); Assert.Same(ui.Root, node.Parent); Assert.Equal(NodeState.Ready, node.State);
        await ui.DisposeAsync(); await other.DisposeAsync();
    }

    [Fact] public void ContainerCapabilitiesAreSeparatedByType()
    {
        Assert.Null(typeof(StackContainerNode).GetMethod("SwitchAsync"));
        Assert.DoesNotContain(typeof(TabContainerNode).GetMethods(), method => method.Name == "PushAsync");
        Assert.DoesNotContain(typeof(UINode).GetMethods(), method => method.Name is "PushAsync" or "SwitchAsync" or "OpenAsync");
    }

    [Fact] public Task LifecycleCannotDisposeItsOwnerAndDeadlock() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); ui.Register<ReentrantView>(() => new ReentrantView()); var stack = await Attach<StackContainerNode>(ui);
        await Assert.ThrowsAsync<InvalidOperationException>(() => stack.PushAsync<ReentrantView>().WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Empty(stack.History); Assert.Empty(stack.Children); await ui.DisposeAsync();
    });

    [Fact] public Task CancelingAnEnterCleansItsInstanceAndLeavesNoHistory() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); ui.Register<SlowView>(() => new SlowView()); var stack = await Attach<StackContainerNode>(ui);
        using var cancel = new CancellationTokenSource(); var pending = stack.PushAsync<SlowView>(cancellationToken: cancel.Token);
        cancel.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Empty(stack.History); Assert.Empty(stack.Children); await ui.DisposeAsync();
    });

    [Fact] public Task ScopeDisposalEndsWaitingDialogWithoutLeavingInputOwner() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); ui.Register<BoolDialog>(() => new BoolDialog()); var modals = await Attach<ModalContainerNode>(ui);
        var pending = modals.ShowDialogAsync<BoolDialog, bool>();
        await ui.DisposeAsync(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Null(ui.InputOwner); Assert.Empty(ui.Root.Children);
    });

    [Fact] public Task AllChildrenAreCleanedEvenWhenSeveralDisposalsFail() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple); var panels = await Attach<PanelContainerNode>(ui);
        var a = await panels.OpenAsync<CounterView>(); var b = await panels.OpenAsync<CounterView>();
        var first = new IOException("B dispose"); var second = new InvalidOperationException("A dispose");
        a.DisposeFailure = second; b.DisposeFailure = first;
        Assert.Same(first, await Assert.ThrowsAsync<IOException>(async () => await ui.DisposeAsync()));
        Assert.Contains(second, UIFailure.GetSecondaryExceptions(first)); Assert.Empty(ui.Root.Children);
        Assert.Equal(NodeState.Disposed, a.State); Assert.Equal(NodeState.Disposed, b.State);
    });

    [Fact] public async Task InvalidDetachedParentThrowsExplicitErrorRatherThanNullReference()
    {
        var child = new UINode();
        await Assert.ThrowsAsync<InvalidOperationException>(() => child.AttachAsync(new UINode(), "child"));
        Assert.Equal(NodeState.Detached, child.State);
    }

    [Fact] public Task InteractionRestoreFailureCannotReplaceOriginalLoadException() => FrameTest.Run(async () =>
    {
        var (ui, host) = Create(); ui.Register<CounterView>(() => new CounterView(), "page");
        var element = new MemoryElement(); var stack = new StackContainerNode();
        await stack.AttachAsync(ui.Root, "Stack", element);
        var primary = new IOException("load"); var secondary = new InvalidOperationException("restore input");
        host.LoadFailure = primary; element.EnableFailure = secondary;
        Assert.Same(primary, await Assert.ThrowsAsync<IOException>(() => stack.PushAsync<CounterView>()));
        Assert.Contains(secondary, UIFailure.GetSecondaryExceptions(primary));
        element.EnableFailure = null; await ui.DisposeAsync();
    });
}
