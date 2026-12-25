using Xunit;
using Xunit.Abstractions;

namespace UIFramework.Tests;

public sealed class ProgressSystemTests(ITestOutputHelper output)
{
    private sealed class BrokenFactory(Exception error) : IUITransition
    {
        public IUITransitionRun Create(TransitionContext context)
        {
            throw error;
        }
    }

    private sealed class Card : WindowView
    {
        internal readonly List<float> Samples = new();
        internal int Cleanups, Order;
        internal Exception? PrepareFailure, SampleFailure, CleanupFailure;
        internal Action? Sample;
        internal List<int>? Entries;

        protected override void OnEntered(LifecycleContext context)
        {
            Entries?.Add(Order);
        }
    }

    private readonly struct Timing(float seconds) : ITransitionTiming
    {
        public float DurationSeconds { get; } = seconds;
    }

    private struct State
    {
        internal Card? Card;
    }

    private sealed class Slide : TransitionSystem<State, Timing>
    {
        public override void Prepare(in TransitionContext context, ref State state, in Timing args)
        {
            state.Card = (Card)context.Node;
            if (state.Card.PrepareFailure != null) throw state.Card.PrepareFailure;
        }

        public override float Evaluate(float progress, in Timing args)
        {
            return progress * progress;
        }

        public override void Process(float progress, ref State state, in Timing args)
        {
            var card = state.Card!;
            card.Samples.Add(progress);
            card.Sample?.Invoke();
            if (card.SampleFailure != null) throw card.SampleFailure;
        }

        public override void Cleanup(ref State state, in Timing args)
        {
            var card = state.Card!;
            card.Cleanups++;
            if (card.CleanupFailure != null) throw card.CleanupFailure;
        }
    }

    private readonly ManualHost host = new();
    private readonly PanelContainerNode panel = new();
    private readonly Slide slide = new();

    private async Task<UIContext> Create()
    {
        var ui = new UIContext(host, new TestHost(), host);
        await panel.AttachAsync(ui.Root, "Cards");
        return ui;
    }

    private UIOperation<WindowRef<Card>> Open(Card card, IUITransition effect, CancellationToken token = default)
    {
        return panel.OpenAsync(new Window<Card>("Card", () => card, WindowInstanceMode.Multiple), token, transition: effect);
    }

    [Fact]
    public async Task GrowthMiddleCancellationAndCompletionSampleEverySurvivingRowOnceAndPublishInOrder()
    {
        await using var ui = await Create();
        var same = slide.WithArgs(new Timing(1));
        var entered = new List<int>();
        var cards = new Card[32];
        using var cancel = new CancellationTokenSource();
        UIOperation? cancelled = null;
        for (int i = 0; i < cards.Length; i++)
        {
            cards[i] = new Card { Order = i, Entries = entered };
            var play = Open(cards[i], same, i == 7 ? cancel.Token : default);
            if (i == 7) cancelled = play;
        }
        host.Tick(1);
        Assert.All(cards, card => Assert.Equal(new[] { 0f }, card.Samples));
        cancel.Cancel();
        host.Tick(0.5f);
        Assert.Throws<OperationCanceledException>(cancelled!.GetResult);
        Assert.Equal(1, cards[7].Cleanups);
        var replacement = new Card();
        var reopened = Open(replacement, same);
        host.Tick(0.5f);
        Assert.Equal(Enumerable.Range(0, 32).Except(new[] { 7 }), entered);
        Assert.Equal(new[] { 0f }, cards[7].Samples);
        Assert.All(cards.Where(c => c != cards[7]), card => Assert.Equal(new[] { 0f, 0.25f, 1f }, card.Samples));
        Assert.All(cards, card => Assert.Equal(1, card.Cleanups));
        Assert.False(reopened.IsCompleted);
        host.Tick(1);
        Assert.True(reopened.GetResult().View.IsInteractive);
        Assert.Equal(new[] { 0f, 1f }, replacement.Samples);
    }

    [Theory]
    [InlineData("prepare")]
    [InlineData("sample")]
    [InlineData("cleanup")]
    public async Task FailedRowIsReleasedAndTheNextPlaybackStartsFresh(string step)
    {
        await using var ui = await Create();
        var fault = new Exception(step);
        var card = new Card();
        var same = slide.WithArgs(new Timing(1));
        if (step == "prepare") card.PrepareFailure = fault;
        if (step == "cleanup") card.CleanupFailure = fault;
        var first = Open(card, same);
        host.Tick();
        if (step == "sample") card.SampleFailure = fault;
        host.Tick(1);
        Assert.True(first.GetResult().View.IsInteractive);
        Assert.Same(fault, Assert.Single(host.Errors));
        Assert.Equal(1, card.Cleanups);
        Assert.Equal(0, slide.Count);
        var another = new Card();
        var next = Open(another, same);
        host.Tick();
        host.Tick(1);
        Assert.Equal(new[] { 0f, 1f }, next.GetResult().View.Samples);
        Assert.Equal(1, another.Cleanups);
    }

    [Theory]
    [InlineData("select")]
    [InlineData("create")]
    [InlineData("prepare")]
    [InlineData("initial")]
    [InlineData("progress")]
    [InlineData("throw")]
    [InlineData("async")]
    [InlineData("self-cancel")]
    public async Task OptionalFailureLeavesOtherWritersRunningUntilCleanup(string phase)
    {
        await using var ui = await Create();
        var card = new Card { Entries = new() };
        var error = new IOException(phase);
        var stopped = new TaskCompletionSource<bool>();
        var writer = new TaskCompletionSource<bool>();
        int starts = 0, otherCleanups = 0, failedCleanups = 0;
        CancellationToken token = default;
        if (phase == "prepare") card.PrepareFailure = error;
        if (phase == "initial") card.SampleFailure = error;
        var broken = phase switch
        {
            "select" => Transitions.Select(_ => throw error),
            "create" => new BrokenFactory(error),
            "throw" => Transitions.Async(_ => throw error, _ => failedCleanups++),
            "async" or "self-cancel" => Transitions.Async(_ => stopped.Task, _ => failedCleanups++),
            _ => slide.WithArgs(new Timing(1))
        };
        var other = Transitions.Async(context =>
        {
            starts++;
            token = context.CancellationToken;
            return writer.Task;
        }, _ => otherCleanups++);
        var open = Open(card, Transitions.Group(enter: broken, shared: other));
        try
        {
            host.Tick();
            if (phase == "async") stopped.SetException(error);
            if (phase == "self-cancel") stopped.SetCanceled();
            if (phase == "progress") card.SampleFailure = error;
            host.Tick(0.25f);
            Assert.Equal(1, starts);
            Assert.False(token.IsCancellationRequested || card.IsInteractive || open.IsCompleted);
            Assert.Equal((0, 0, 0), (otherCleanups, failedCleanups, card.Cleanups));
            Assert.Empty(card.Entries);
            Assert.Equal(0, slide.ActiveCount);
            if (phase == "self-cancel") Assert.IsType<TaskCanceledException>(Assert.Single(host.Errors));
            else Assert.Same(error, Assert.Single(host.Errors));
        }
        finally
        {
            stopped.TrySetResult(true);
            writer.TrySetResult(true);
            host.Tick(1);
        }
        Assert.True(open.GetResult().View.IsInteractive);
        Assert.Single(card.Entries);
        Assert.Equal(1, otherCleanups);
        Assert.Equal(phase is "throw" or "async" or "self-cancel" ? 1 : 0, failedCleanups);
        Assert.Equal(phase is "prepare" or "initial" or "progress" ? 1 : 0, card.Cleanups);
        Assert.Equal(0, slide.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TopSelectorFailureDoesNotReplayOnReturnOrLoseThePairedClose(bool paired)
    {
        await using var ui = await Create();
        var failure = new IOException("select");
        int calls = 0, closes = 0;
        var selector = Transitions.Select(_ =>
        {
            calls++;
            throw failure;
        });
        var effect = paired ? Transitions.Pair(selector, Transitions.Async(_ =>
        {
            closes++;
            return Task.CompletedTask;
        })) : selector;
        var open = Open(new Card(), effect);
        host.Tick();
        var close = panel.CloseAsync(open.GetResult());
        host.Tick();
        close.GetResult();
        Assert.Same(failure, Assert.Single(host.Errors));
        Assert.Equal(1, calls);
        Assert.Equal(paired ? 1 : 0, closes);
    }

    [Fact]
    public async Task CancellationFromErrorReportingStopsEveryWriterAndPreventsNewPlayback()
    {
        await using var ui = await Create();
        using var cancel = new CancellationTokenSource();
        var failure = new IOException("start");
        host.Reported = cancel.Cancel;
        int starts = 0, cleanups = 0;
        var effect = Transitions.Group(
            enter: Transitions.Async(_ => throw failure, _ => cleanups++),
            shared: Transitions.Async(_ =>
            {
                starts++;
                return Task.CompletedTask;
            }, _ => cleanups++));
        var open = Open(new Card(), effect, cancel.Token);
        host.Tick();
        Assert.ThrowsAny<OperationCanceledException>(() => open.GetResult());
        Assert.Same(failure, Assert.Single(host.Errors));
        Assert.Equal(0, starts);
        Assert.Equal(2, cleanups);
    }

    [Fact]
    public async Task AWithdrawnCloseReceivesNoFurtherProgressSamples()
    {
        await using var ui = await Create();
        var card = new Card();
        var open = panel.OpenAsync(new Window<Card>("Card", () => card));
        host.Tick();
        var window = open.GetResult();
        using var cancel = new CancellationTokenSource();
        var close = panel.CloseAsync(window, cancel.Token, slide.WithArgs(new Timing(1)));
        host.Tick();
        cancel.Cancel();
        host.Tick(0.5f);
        Assert.Throws<OperationCanceledException>(close.GetResult);
        Assert.Equal(new[] { 0f }, card.Samples);
        Assert.Equal(1, card.Cleanups);
        Assert.True(window.View.IsInteractive);
    }

    [Fact]
    public async Task StableFrameLoopDoesNotAllocate()
    {
        await using var ui = await Create();
        var card = new Card();
        var open = Open(card, slide.WithArgs(new Timing(1)));
        host.Tick();
        card.Samples.Capacity = 1024;
        for (int i = 0; i < 50; i++)
            host.Tick();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 512; i++)
            host.Tick();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"Stable scheduler including samples, 512 frames: {bytes} B");
        Assert.Equal(0, bytes);
        Assert.False(open.IsCompleted);
        host.Tick(1);
        open.GetResult();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MixedPlaybackCleansOnlyAfterBothSegmentsStop(bool nativeFirst)
    {
        await using var ui = await Create();
        var card = new Card();
        var end = new TaskCompletionSource<bool>();
        int starts = 0, cleanups = 0;
        var effect = Transitions.Group(
            enter: slide.WithArgs(new Timing(1)),
            shared: Transitions.Async(context =>
            {
                starts++;
                return end.Task;
            }, _ => cleanups++));
        var open = panel.OpenAsync(new Window<Card>("Card", () => card), transition: effect);
        host.Tick();
        if (nativeFirst) end.SetResult(true);
        host.Tick(nativeFirst ? 0.5f : 1);
        Assert.Equal(0, cleanups + card.Cleanups);
        Assert.False(open.IsCompleted);
        Assert.Equal(nativeFirst ? 1 : 0, slide.ActiveCount);
        Assert.Equal(1, slide.Count);
        if (!nativeFirst) end.SetResult(true);
        host.Tick(0.5f);
        Assert.Equal(1, starts);
        Assert.Equal(1, cleanups);
        Assert.Equal(1, card.Cleanups);
        Assert.Equal(0, slide.Count);
        Assert.Equal(nativeFirst ? new[] { 0f, 0.25f, 1f } : new[] { 0f, 1f }, card.Samples);
        Assert.True(open.GetResult().View.IsInteractive);
    }

    [Fact]
    public async Task ReentryAndStaleHandlesCannotMutateAnotherPlayback()
    {
        await using var ui = await Create();
        var effect = (ProgressEffect)slide.WithArgs(new Timing(1));
        var owner = new WindowRequest(panel);
        var stale = effect.Reserve(owner);
        Assert.True(stale.Release());
        var other = new Slide();
        var card = new Card();
        int attempts = 0;
        card.Sample = () =>
        {
            attempts++;
            Assert.Throws<InvalidOperationException>(() => effect.Reserve(owner));
            Assert.Throws<InvalidOperationException>(() => stale.Stop());
        };
        var open = Open(card, effect);
        var independent = Open(new Card(), other.WithArgs(new Timing(0.5f)));
        host.Tick();
        Assert.False(stale.Stop() || stale.Release());
        host.Tick(0.5f);
        Assert.True(independent.GetResult().View.IsInteractive);
        Assert.False(open.IsCompleted);
        host.Tick(0.5f);
        Assert.Equal(3, attempts);
        Assert.Empty(host.Errors);
        Assert.True(open.GetResult().View.IsInteractive);
    }

    [Fact]
    public async Task ReserveReleaseDoesNotAllocateAfterGrowth()
    {
        await using var ui = await Create();
        var owner = new WindowRequest(panel);
        var effect = (ProgressEffect)slide.WithArgs(new Timing(1));
        var handles = new PlaybackHandle[32];
        void Cycle()
        {
            for (int i = 0; i < handles.Length; i++)
                handles[i] = effect.Reserve(owner);
            for (int i = 0; i < handles.Length; i++)
                handles[i].Release();
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        Cycle();
        var growth = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
            Cycle();
        var steady = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"32 reservations with growth: {growth} B, 3200 warm reservations/releases: {steady} B");
        Assert.True(growth > 0);
        Assert.Equal(0, steady);
    }

    [Fact]
    public async Task DestroyedParticipantIsNotSampledAfterInvalidation()
    {
        await using var ui = await Create();
        var card = new Card();
        var open = Open(card, slide.WithArgs(new Timing(1)));
        host.Tick();
        var disposal = card.DisposeAsync();
        host.Tick(1);
        await disposal;
        Assert.Throws<ObjectDisposedException>(() => open.GetResult());
        Assert.Equal(new[] { 0f }, card.Samples);
        Assert.Equal(1, card.Cleanups);
        Assert.Equal(0, slide.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnotherContextCannotAdvanceAPlayingSystemButCanPlayItsOwnEffect(bool reenter)
    {
        await using var first = await Create();
        var secondHost = new ManualHost();
        await using var second = new UIContext(secondHost, new TestHost(), secondHost);
        var other = new PanelContainerNode();
        await other.AttachAsync(second.Root, "Other");
        var effect = slide.WithArgs(new Timing(1));
        var firstCard = new Card();
        var secondCard = new Card();
        int shared = 0;
        var otherOpen = other.OpenAsync(new Window<Card>("Other", () => secondCard),
            transition: Transitions.Group(enter: effect, shared: Transitions.Async(_ =>
            {
                shared++;
                return Task.CompletedTask;
            })));
        firstCard.Sample = () =>
        {
            firstCard.Sample = null;
            if (reenter) secondHost.Tick();
        };
        var open = Open(firstCard, effect);
        host.Tick();
        if (!reenter) secondHost.Tick();
        Assert.True(otherOpen.GetResult().View.IsInteractive);
        Assert.IsType<InvalidOperationException>(Assert.Single(secondHost.Errors));
        Assert.Equal(1, shared);
        Assert.Equal(0, secondCard.Cleanups);
        Assert.Equal(1, slide.ActiveCount);
        Assert.Empty(secondCard.Samples);
        host.Tick(1);
        Assert.True(open.GetResult().View.IsInteractive);
        Assert.Equal(1, firstCard.Cleanups);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task InlineCompletionDuringGroupStartupIsCollectedNextFrame()
    {
        var ui = await Create();
        var writer = new TaskCompletionSource<bool>();
        var effect = Transitions.Group(enter: Transitions.Async(_ => writer.Task),
            shared: Transitions.Async(_ =>
            {
                writer.SetResult(true);
                host.Pump();
                return Task.CompletedTask;
            }));
        var open = panel.OpenAsync(new Window<Card>("Card"), transition: effect);
        host.Tick();
        Assert.False(open.IsCompleted);
        host.Tick();
        Assert.True(open.IsCompleted);
        open.GetResult();
        await ui.DisposeAsync();
    }

    [Fact]
    public void CombinationsRejectPairsInDirectionsAndCompositesInSegments()
    {
        var pair = Transitions.Pair(Transitions.None, Transitions.None);
        var group = Transitions.Group(enter: Transitions.None);
        Assert.Throws<ArgumentException>(() => Transitions.Pair(pair, group));
        Assert.Throws<ArgumentException>(() => Transitions.Pair(group, pair));
        Assert.Throws<ArgumentException>(() => Transitions.Group(enter: pair));
        Assert.Throws<ArgumentException>(() => Transitions.Group(exit: group));
        Assert.Throws<ArgumentException>(() => Transitions.Group(shared: pair));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SelectorsCannotIntroduceAnInvalidNestedPair(bool inGroup)
    {
        await using var ui = await Create();
        var nested = Transitions.Select(_ => Transitions.Pair(Transitions.None, Transitions.None));
        var effect = inGroup ? Transitions.Group(enter: nested) : Transitions.Pair(nested, Transitions.None);
        var open = panel.OpenAsync(new Window<Card>("Card"), transition: effect);
        host.Tick();
        Assert.True(open.GetResult().View.IsInteractive);
        Assert.IsType<ArgumentException>(Assert.Single(host.Errors));
    }

    [Fact]
    public async Task SelectedPairPersistsForDirectReturn()
    {
        await using var ui = await Create();
        int selections = 0, closed = 0;
        var effect = Transitions.Select(_ =>
        {
            selections++;
            return Transitions.Pair(Transitions.None, Transitions.Async(_ =>
            {
                closed++;
                return Task.CompletedTask;
            }));
        });
        var open = panel.OpenAsync(new Window<Card>("Card"), transition: effect);
        host.Tick();
        var close = panel.CloseAsync(open.GetResult());
        host.Tick();
        close.GetResult();
        Assert.Equal(1, selections);
        Assert.Equal(1, closed);
    }
}
