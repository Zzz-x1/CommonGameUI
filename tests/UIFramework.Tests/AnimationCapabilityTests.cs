using UIFramework;
using Xunit;

namespace UIFramework.Tests;

public class AnimationCapabilityTests
{
    private static UIContext Create() { var host = new TestHost(); return new(host, host, host); }
    private static async Task<T> Attach<T>(UINode parent) where T : UINode, new()
    { var n = new T(); await n.AttachAsync(parent, typeof(T).Name, new MemoryElement()); return n; }
    private sealed class Recipe : IUITransition
    {
        public Func<TransitionContext, CancellationToken, Task>? Play;
        public Exception? RestoreFailure;
        public int Restored;
        public TransitionContext? LastContext;
        public IUITransitionRun Create(TransitionContext context) { LastContext = context; return new Run(this, context); }
        private sealed class Run(Recipe owner, TransitionContext context) : IUITransitionRun
        {
            public Task PlayAsync(CancellationToken token) => owner.Play?.Invoke(context, token) ?? Task.CompletedTask;
            public void Restore() { owner.Restored++; if (owner.RestoreFailure != null) throw owner.RestoreFailure; }
        }
    }
    private sealed class Preparation : NodeLifecycle
    {
        public TaskCompletionSource<bool>? Gate;
        public Action? Enter;
        public override Task EnteringAsync(LifecycleContext context, CancellationToken token)
        { Enter?.Invoke(); return Gate == null ? Task.CompletedTask : Gate.Task.WaitAsync(token); }
    }
    private sealed class OrderedElement(List<OrderedElement> siblings) : MemoryElement, IUIElement
    {
        public int Captures, Fronts;
        public new void BringToFront() { Fronts++; siblings.Remove(this); siblings.Add(this); }
        public new object CaptureOrder()
        {
            Captures++;
            var index = siblings.IndexOf(this);
            if (index < 0) throw new ObjectDisposedException(nameof(OrderedElement));
            return index;
        }
        public new void RestoreOrder(object order) { siblings.Remove(this); siblings.Insert((int)order, this); }
        public new ValueTask DisposeAsync() { siblings.Remove(this); return base.DisposeAsync(); }
    }
    private sealed class Loader : IUIResourceLoader
    {
        public readonly List<OrderedElement> Siblings = new();
        public Task<IUIResource> LoadAsync(string resource, CancellationToken token)
        { token.ThrowIfCancellationRequested(); return Task.FromResult<IUIResource>(new Resource(Siblings)); }
        private sealed class Resource(List<OrderedElement> siblings) : IUIResource
        {
            public IUIElement Instantiate(IUIElement? mount)
            { var e = new OrderedElement(siblings); siblings.Add(e); return e; }
            public void Dispose() { }
        }
    }

    private static TransitionPhase? RunningPhase(IUINode node)
    {
        return node.TransitionState is { IsRunning: true } state ? state.Context.Phase : null;
    }

    [Fact] public Task StateSeparatesPreparationPlaybackAndCompletionAndResetsForEachOperation() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var panels = await Attach<PanelContainerNode>(ui.Root);
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var playing = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reported = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var view = new CounterView(); view.AddLifecycle(new Preparation { Gate = gate });
        Assert.Null(RunningPhase(view));
        Assert.Equal(0, view.TransitionState?.Progress ?? 0);
        var states = new List<TransitionState>(); view.TransitionChanged += states.Add;
        var recipe = new Recipe { Play = async (c, ct) => { c.ReportProgress(.25f); reported.SetResult(true); await playing.Task.WaitAsync(ct); c.ReportProgress(.75f); } };
        view.Transition = recipe; ui.Register(() => view);
        var open = panels.OpenAsync<CounterView>();
        FrameTest.Tick();
        Assert.True(view.IsTransitioning); Assert.Equal(TransitionPhase.Enter, RunningPhase(view));
        Assert.Equal(TransitionStage.Preparing, view.TransitionState!.Stage); Assert.Equal(0, view.TransitionState?.Progress ?? 0);
        gate.SetResult(true);
        await reported.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(TransitionStage.Playing, view.TransitionState!.Stage);
        playing.SetResult(true); await open;
        Assert.False(view.IsTransitioning); Assert.Null(RunningPhase(view)); Assert.Equal(1, view.TransitionState?.Progress ?? 0);
        Assert.Equal(new[] { TransitionStage.Preparing, TransitionStage.Playing, TransitionStage.Playing,
            TransitionStage.Playing, TransitionStage.Completed }, states.Select(s => s.Stage));
        Assert.Equal(new[] { 0f, 0f, .25f, .75f, 1f }, states.Select(s => s.Progress));
        Assert.All(states, s => Assert.Same(view, s.Context.Node)); Assert.Equal(1, recipe.Restored);
        states.Clear(); await panels.HideAsync(view, playAnimation: false);
        Assert.Equal(new[] { TransitionStage.Preparing, TransitionStage.Completed }, states.Select(s => s.Stage));
        Assert.Equal(TransitionPhase.Exit, states[0].Context.Phase); Assert.Equal(1, recipe.Restored);
        Assert.Throws<InvalidOperationException>(() => recipe.LastContext!.ReportProgress(.8f));
    });

    [Theory] [InlineData(false)] [InlineData(true)]
    public Task FailureAndCancellationDoNotReportSuccess(bool cancel) => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var panels = await Attach<PanelContainerNode>(ui.Root);
        using var ct = new CancellationTokenSource(); var original = new IOException("animation failure");
        var view = new CounterView(); var states = new List<TransitionState>(); view.TransitionChanged += states.Add;
        var recipe = new Recipe { Play = (c, token) => { c.ReportProgress(.4f); if (!cancel) throw original; ct.Cancel(); return Task.Delay(Timeout.Infinite, token); } };
        view.Transition = recipe; ui.Register(() => view);
        var operation = panels.OpenAsync<CounterView>(cancellationToken: ct.Token);
        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
            Assert.Empty(panels.Children);
        }
        else
        {
            Assert.Same(view, await operation);
            Assert.True(view.IsInteractive);
            Assert.Same(original, Assert.Single(((TestHost)ui.Log).Errors));
        }
        Assert.Equal(cancel ? TransitionStage.Canceled : TransitionStage.Failed, view.TransitionState!.Stage);
        Assert.False(view.IsTransitioning); Assert.Equal(.4f, view.TransitionState?.Progress ?? 0);
        Assert.DoesNotContain(states, s => s.Stage == TransitionStage.Completed);
        Assert.Equal(1, recipe.Restored);
    });

    [Theory] [InlineData(-.1f)] [InlineData(1.1f)] [InlineData(float.NaN)] [InlineData(float.PositiveInfinity)]
    public Task InvalidProgressFailsAndRestores(float progress) => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var panels = await Attach<PanelContainerNode>(ui.Root); var recipe = new Recipe
        { Play = (c, _) => { c.ReportProgress(progress); return Task.CompletedTask; } };
        var node = new CounterView { Transition = recipe }; ui.Register(() => node);
        Assert.Same(node, await panels.OpenAsync<CounterView>());
        Assert.IsType<ArgumentOutOfRangeException>(Assert.Single(((TestHost)ui.Log).Errors));
        Assert.Equal(1, recipe.Restored);
        Assert.False(node.IsTransitioning); Assert.Equal(TransitionStage.Failed, node.TransitionState!.Stage);
    });

    [Fact] public Task BackwardsProgressAndProgressDuringPreparationAreErrors() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var panels = await Attach<PanelContainerNode>(ui.Root);
        var recipe = new Recipe { Play = (c, _) => { c.ReportProgress(.6f); c.ReportProgress(.5f); return Task.CompletedTask; } };
        ui.Register(() => new CounterView { Transition = recipe });
        Assert.True((await panels.OpenAsync<CounterView>()).IsInteractive);
        panels.DefaultTransition = Transitions.Select(c => { c.ReportProgress(.5f); return Transitions.None; });
        ui.Register<UINode>(() => new UINode());
        Assert.True((await panels.OpenAsync<UINode>()).IsInteractive);
        var errors = ((TestHost)ui.Log).Errors;
        Assert.Equal(2, errors.Count);
        Assert.All(errors, error => Assert.IsType<InvalidOperationException>(error));
    });

    [Theory] [InlineData("preparing")] [InlineData("progress")] [InlineData("completed")] [InlineData("mutation")]
    public Task ObserverFailureIsVisibleAndBothItemsFinish(string where) => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var stack = await Attach<StackContainerNode>(ui.Root); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var first = await stack.PushAsync<CounterView>(); var original = new IOException("observer failure");
        first.TransitionChanged += state =>
        {
            if (where == "mutation") ui.DefaultTransition = Transitions.None;
            if (where == "preparing" && state.Stage == TransitionStage.Preparing
                || where == "progress" && state.Stage == TransitionStage.Playing && state.Progress == .5f
                || where == "completed" && state.Stage == TransitionStage.Completed) throw original;
        };
        var recipe = new Recipe { Play = (c, _) => { c.ReportProgress(.5f); return Task.CompletedTask; } };
        stack.DefaultTransition = recipe;
        var next = await stack.PushAsync<CounterView>();
        var errors = ((TestHost)ui.Log).Errors;
        if (where == "mutation")
        {
            Assert.NotEmpty(errors);
            Assert.All(errors, error => Assert.IsType<InvalidOperationException>(error));
        }
        else Assert.Same(original, Assert.Single(errors));
        Assert.Same(next, stack.Current);
        Assert.True(next.IsInteractive);
        Assert.Equal(TransitionStage.Completed, next.TransitionState!.Stage);
        Assert.Equal(TransitionStage.Completed, first.TransitionState!.Stage);
        Assert.Equal(2, recipe.Restored);
    });

    [Fact] public Task FinishObserverFailureDoesNotHidePlaybackFailure() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var panels = await Attach<PanelContainerNode>(ui.Root); var original = new IOException("play");
        var cleanup = new ArgumentException("failed notification"); var view = new CounterView
        { Transition = new Recipe { Play = (_, _) => throw original } };
        view.TransitionChanged += s => { if (s.Stage == TransitionStage.Failed) throw cleanup; };
        ui.Register(() => view);
        Assert.Same(view, await panels.OpenAsync<CounterView>());
        Assert.Equal(new Exception[] { original, cleanup }, ((TestHost)ui.Log).Errors);
        Assert.False(view.IsTransitioning);
        Assert.True(view.IsInteractive);
    });

    [Fact] public Task CleanupFailureEndsEffectButWindowStillOpens() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var panels = await Attach<PanelContainerNode>(ui.Root);
        var original = new IOException("restore"); var recipe = new Recipe { RestoreFailure = original };
        var node = new CounterView { Transition = recipe }; var states = new List<TransitionState>(); node.TransitionChanged += states.Add;
        ui.Register(() => node);
        Assert.Same(node, await panels.OpenAsync<CounterView>());
        Assert.True(node.IsInteractive);
        Assert.Same(original, Assert.Single(((TestHost)ui.Log).Errors));
        Assert.DoesNotContain(states, s => s.Stage == TransitionStage.Completed);
        Assert.Equal(TransitionStage.Failed, node.TransitionState!.Stage); Assert.Equal(1, recipe.Restored);
    });

    [Theory] [InlineData(0, 0, false)] [InlineData(10, 0, true)] [InlineData(0, 10, false)]
    public Task DrawOrderOverridesPushAndPopAndRestoresSiblingOrder(int firstOrder, int secondOrder, bool firstOnTop) => FrameTest.Run(async () =>
    {
        var host = new TestHost(); var loader = new Loader(); await using var ui = new UIContext(host, loader, host);
        var stack = await Attach<StackContainerNode>(ui.Root); var count = 0;
        ui.Register(() => new CounterView { TransitionOrder = count++ == 0 ? firstOrder : secondOrder }, "page", windowMode: WindowInstanceMode.Multiple);
        var first = await stack.PushAsync<CounterView>(playAnimation: false);
        var recipe = new Recipe { Play = (c, _) =>
        {
            Assert.Same(firstOnTop ? first.Element : c.Direction == TransitionDirection.Forward ? c.Target!.Element : c.Source!.Element,
                loader.Siblings[^1]); return Task.CompletedTask;
        } };
        stack.DefaultTransition = recipe; var second = await stack.PushAsync<CounterView>();
        Assert.Equal(new[] { first.Element, second.Element }, loader.Siblings.Cast<IUIElement>());
        await stack.PopAsync(playAnimation: true); Assert.Single(loader.Siblings); Assert.Same(first.Element, loader.Siblings[0]);
        Assert.Empty(host.Errors);
    });

    [Theory]
    [InlineData(false, false, "success")]
    [InlineData(false, true, "cancel")]
    [InlineData(true, true, "cancel")]
    [InlineData(false, true, "target")]
    [InlineData(true, true, "target")]
    [InlineData(false, false, "nativeTarget")]
    [InlineData(false, true, "nativeTarget")]
    [InlineData(true, true, "nativeTarget")]
    public Task PopToRestoresTheRaisedSiblingAmongSurvivingPages(bool raiseTarget, bool overlay, string outcome)
    {
        return FrameTest.Run(async () =>
        {
            var host = new TestHost();
            var loader = new Loader();
            await using var ui = new UIContext(host, loader, host);
            var stack = await Attach<StackContainerNode>(ui.Root);
            ui.Register(() => new CounterView(), "page", windowMode: WindowInstanceMode.Multiple);
            var target = await stack.PushAsync<CounterView>();
            var middle = await stack.PushAsync<CounterView>();
            var top = await stack.PushAsync<CounterView>();
            if (raiseTarget) target.TransitionOrder = 1;
            if (overlay) loader.Siblings.Add(new OrderedElement(loader.Siblings));
            var expected = loader.Siblings.ToList();
            var end = new TaskCompletionSource<bool>();
            top.Transition = Transitions.Async(context => end.Task.WaitAsync(context.CancellationToken));
            using var cancel = new CancellationTokenSource();
            var returning = stack.PopToAsync(target, cancellationToken: cancel.Token);
            FrameTest.Tick();
            Assert.Same(raiseTarget ? target.Element : top.Element, loader.Siblings[^1]);
            var lost = outcome is "target" or "nativeTarget" ? target : middle;
            var display = (OrderedElement)lost.Element!;
            expected.Remove(display);
            if (outcome == "nativeTarget") loader.Siblings.Remove(display);
            await lost.DisposeAsync();
            if (outcome == "cancel") cancel.Cancel();
            if (outcome == "success")
            {
                end.SetResult(true);
                await returning;
                expected.Remove((OrderedElement)top.Element!);
            }
            else
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => returning);
            }
            Assert.Equal(expected, loader.Siblings);
            Assert.All(host.Errors, error => Assert.IsAssignableFrom<OperationCanceledException>(error));
            if (outcome != "success") await stack.PopAsync(playAnimation: false);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TemporaryTabOrderPreservesTheUnrelatedOverlay(bool cancel) => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var tabs = await Attach<TabContainerNode>(ui.Root);
        var siblings = new List<OrderedElement>();
        var b = new OrderedElement(siblings);
        var a = new OrderedElement(siblings);
        var overlay = new OrderedElement(siblings);
        siblings.AddRange(new[] { b, a, overlay });
        await tabs.BindAsync("A", new UINode(), a);
        await tabs.BindAsync("B", new UINode(), b);
        await tabs.SwitchAsync("A", false);

        using var stop = new CancellationTokenSource();
        var failure = new IOException("enter");
        OrderedElement[]? playing = null;
        tabs.DefaultTransition = Transitions.Async(context =>
        {
            if (!context.Entering) return Task.CompletedTask;
            playing = siblings.ToArray();
            if (!cancel) return Task.FromException(failure);
            stop.Cancel();
            return Task.Delay(Timeout.Infinite, context.CancellationToken);
        });
        var change = tabs.SwitchAsync("B", cancellationToken: stop.Token);
        if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => change);
        else
        {
            await change;
            Assert.Same(failure, Assert.Single(((TestHost)ui.Log).Errors));
        }
        Assert.Equal(new[] { a, overlay, b }, playing);
        Assert.Equal(new[] { b, a, overlay }, siblings);
        Assert.Equal(cancel ? "A" : "B", tabs.CurrentName);
        Assert.True(tabs.Current!.IsInteractive);
    });

    [Fact] public Task InstantSwitchDoesNotCaptureOrChangeTemporaryDrawingOrder() => FrameTest.Run(async () =>
    {
        var host = new TestHost(); await using var ui = new UIContext(host, host, host);
        var tabs = await Attach<TabContainerNode>(ui.Root); var siblings = new List<OrderedElement>();
        var a = new OrderedElement(siblings); var b = new OrderedElement(siblings); siblings.Add(a); siblings.Add(b);
        await tabs.BindAsync("A", new UINode { TransitionOrder = 10 }, a);
        await tabs.BindAsync("B", new UINode(), b);
        await tabs.SwitchAsync("A", false); await tabs.SwitchAsync("B", false);
        Assert.Equal(0, a.Captures + b.Captures + a.Fronts + b.Fronts); Assert.Equal(new[] { a, b }, siblings);
        Assert.Equal(TransitionStage.Completed, tabs.Current!.TransitionState!.Stage);
    });

    [Fact] public Task DrawingOrderIsFrozenBeforeLifecyclePreparation() => FrameTest.Run(async () =>
    {
        var host = new TestHost(); var loader = new Loader(); await using var ui = new UIContext(host, loader, host);
        var stack = await Attach<StackContainerNode>(ui.Root); ui.Register<CounterView>(() => new CounterView(), "first"); var first = await stack.PushAsync<CounterView>(playAnimation: false);
        first.TransitionOrder = 10; var second = new ArgumentView();
        second.AddLifecycle(new Preparation { Enter = () => first.TransitionOrder = -10 }); ui.Register(() => second, "second");
        stack.DefaultTransition = new Recipe { Play = (_, _) => { Assert.Same(first.Element, loader.Siblings[^1]); return Task.CompletedTask; } };
        await stack.PushAsync<ArgumentView>("item"); Assert.Equal(-10, first.TransitionOrder);
        Assert.Empty(host.Errors);
    });
}
