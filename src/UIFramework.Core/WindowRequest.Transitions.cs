namespace UIFramework;

internal sealed partial class WindowRequest
{
    private struct Segment
    {
        internal IUITransitionRun? Native;
        internal PlaybackHandle Progress;
    }

    private IUITransition? _recipe;
    private List<IPagePresentation>? _presentations;
    private WindowRef? _from;
    private PageView? _source;
    private bool _closing;
    private Segment _exit, _enter, _shared;
    private CancellationTokenSource? _playback;
    private int _writers;
    private CancellationToken _operationToken;
    internal bool PlaybackInvalid;
    internal bool PlaybackCancelled => PlaybackInvalid || Stopping || _operationToken.IsCancellationRequested;
    private Exception? _playbackFailure;
    private List<IUIElement>? _preview;
    internal bool Playing => _playback != null;
    internal bool Previewing => _preview != null;
    private bool LostSource => StackReturn && _source?.State != NodeState.Ready;
    internal bool Stopping => Revoked || LostSource || _playbackFailure != null || _playback!.IsCancellationRequested;

    private IUITransition? Choose(CancellationToken token)
    {
        if (Reason == LifecycleReason.Show || Action is WindowAction.Restore or WindowAction.Expire)
            return null;
        _source = Current as PageView;
        if (_source?.IsVisible != true) _source = null;
        if (_source == Next || LostSource) return null;
        _operationToken = token;
        _closing = Reason is LifecycleReason.Return or LifecycleReason.Close or LifecycleReason.Hide;
        // A hidden modal may still have a lower destination, but no visible exit to play.
        if (_closing && _source == null && Owner is ModalContainerNode) return null;
        if (!_closing) _from = ClosingAll ? null : (_source as WindowViewBase)?.Self;
        else if (_source is WindowViewBase source && Reason != LifecycleReason.Hide &&
            source.Self.From == (Next as WindowViewBase)?.Self)
            Transition ??= source.Self.ReturnTransition;
        if (Transition == null)
        {
            var view = Next ?? _source;
            var inherited = Context.DefaultEffect(Owner, view);
            // A configured None belongs to this opening and its direct return.
            // Leave an unconfigured opening free to inherit a later change.
            if (inherited == Transitions.None && view?.Transition == null && Owner.DefaultTransition == null)
                return inherited;
            Transition = inherited;
        }
        // Freeze the opening's choice before starting any presentation work.
        // Only segment selectors need the prepared rows and native layout.
        if (Transition is Transitions.SelectedTransition selector)
            Transition = Select(selector, token);
        if (Transition is not Transitions.Paired pair) return Transition;
        var direction = _closing ? pair.Close : pair.Open;
        if (direction is not Transitions.SelectedTransition branch) return direction;
        return Select(branch, token, direction: true);
    }

    private IUITransition Select(Transitions.SelectedTransition selector, CancellationToken token, bool direction = false)
    {
        var principal = Describe((_closing ? _source : Next)!, !_closing, token);
        IUITransition selected;
        try
        {
            selected = Transitions.Resolve(selector, principal);
            if (direction) Transitions.Paired.Direction(selected, _closing ? "close" : "open");
        }
        catch (Exception error)
        {
            ReportEffect(error);
            selected = Transitions.None;
        }
        Check(token);
        return selected;
    }

    private void Preview(IUIElement element)
    {
        (_preview ??= new()).Add(element);
        element.SetVisible(true);
    }

    private void Reveal(PageView page)
    {
        Preview(page.Element!);
        if (page.Groups == null) return;
        foreach (var group in page.Groups)
            if (Selection(group) is { } selected) Reveal(selected);
    }

    internal void RestorePreview()
    {
        if (_preview == null) return;
        // A destroyed destination owns teardown of its entire display tree.
        if (StackReturn && Next?.State != NodeState.Ready)
        {
            _preview = null;
            return;
        }
        Exception? first = null;
        for (int i = _preview.Count - 1; i >= 0; i--)
        {
            try { _preview[i].SetVisible(false); }
            catch (Exception error)
            {
                if (first == null) first = error;
                else UIFailure.AddSecondary(first, error);
            }
        }
        _preview = null;
        // Undo a shared mask move against the current top, never a saved sibling index.
        if (NewOpening && Opening is { Order: > 0, Backdrop: { } mask } &&
            Owner.Top is { Instance: { State: NodeState.Ready } prior } top && top.Backdrop == mask)
        {
            try { prior.Element!.BringToFront(); }
            catch (Exception error) when (first != null) { UIFailure.AddSecondary(first, error); }
        }
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }

    private TransitionContext Describe(PageView node, bool entering, CancellationToken token = default)
    {
        var direction = Owner is not StackContainerNode ? TransitionDirection.None :
            _closing ? TransitionDirection.Backward : TransitionDirection.Forward;
        return new TransitionContext(new LifecycleContext(node, Owner, Reason, _source, Next), entering, direction)
        {
            SourceIndex = (Owner as EmbeddedTabs)?.Selected?.Index,
            TargetIndex = _page?.Index,
            CancellationToken = _playback?.Token ?? token
        };
    }

    private void PreparePresentation(PageView page, WindowViewBase? candidate)
    {
        if (page.OpeningBindings is { } presentation)
        {
            (_presentations ??= new()).Add(presentation);
            presentation.Prepare(candidate);
        }
        if (page.Groups == null) return;
        foreach (var group in page.Groups)
            if (Selection(group) is { } selected) PreparePresentation(selected, candidate);
    }

    internal void WaitForRows(Task ready)
    {
        Observe(ready);
    }

    private void PrepareLayout(CancellationToken token)
    {
        Check(token);
        if (NewOpening)
        {
            if (Opening!.Backdrop is not { } mask) Context.Kernel.PreviewOpening(this);
            else if (mask != Owner.Top?.Backdrop) Preview(mask);
        }
        if (Next is { IsVisible: false } && Owner.IsVisible) Reveal(Next);
        (_source?.Element as ITransitionLayout)?.PrepareLayout();
        (Next?.Element as ITransitionLayout)?.PrepareLayout();
        Check(token);
    }

    private bool MeasurePresentation(CancellationToken token)
    {
        if (_presentations == null) return true;
        PrepareLayout(token);
        foreach (var presentation in _presentations)
            presentation.Measure(this);
        Check(token);
        return _pending == 0;
    }

    private void FinishPresentation(bool published)
    {
        if (_presentations == null) return;
        foreach (var presentation in _presentations)
        {
            try { presentation.Finish(published); }
            catch (Exception error) { Context.Report(error, "Window presentation"); }
        }
        _presentations = null;
    }

    internal void StartPlayback(UIKernel.Receipt wake, CancellationToken token)
    {
        var recipe = _recipe;
        if (recipe == null || recipe is InstantTransition || LostSource) return;
        _wake = wake;
        _playback = new CancellationTokenSource();
        _source?.BeginTransition();
        Next?.BeginTransition();
        try
        {
            if (_presentations == null) PrepareLayout(token);
            // Keep the shared backdrop below the current modal while waiting for rows.
            if (NewOpening && Opening!.Backdrop != null && Previewing) Context.Kernel.PreviewOpening(this);
            var principal = Describe((_closing ? _source : Next)!, !_closing);
            if (recipe is Transitions.Grouped group)
            {
                if (group.Exit != null && _source != null)
                    Prepare(ref _exit, group.Exit, _closing ? principal : Describe(_source, false), token);
                if (group.Enter != null && Next != null)
                    Prepare(ref _enter, group.Enter, _closing ? Describe(Next, true) : principal, token);
                if (group.Shared != null) Prepare(ref _shared, group.Shared, principal, token);
            }
            else Prepare(ref _enter, recipe, principal, token);
            Play(_exit, token);
            Play(_enter, token);
            Play(_shared, token);
        }
        catch (Exception error) { RecordFailure(error); }
    }

    private void Prepare(ref Segment segment, IUITransition effect, TransitionContext context, CancellationToken token)
    {
        Check(token);
        if (effect is Transitions.SelectedTransition)
        {
            try
            {
                effect = Transitions.Resolve(effect, context);
                Transitions.Grouped.ValidateSegment(effect, nameof(effect));
            }
            catch (Exception error)
            {
                ReportEffect(error);
                return;
            }
            Check(token);
        }
        if (effect is InstantTransition) return;
        if (effect is ProgressEffect progress)
        {
            try
            {
                // Keep the handle even when project preparation only partially succeeds.
                segment.Progress = progress.Reserve(this);
                if (!segment.Progress.Owner!.Activate(segment.Progress, in context)) return;
            }
            catch (Exception error)
            {
                ReportEffect(error);
                return;
            }
            _writers++;
            Context.Kernel.Track(segment.Progress.Owner!);
            return;
        }
        try { segment.Native = effect.Create(context) ?? throw new InvalidOperationException("Missing transition run."); }
        catch (Exception error) { ReportEffect(error); }
    }

    private void Play(Segment segment, CancellationToken token)
    {
        if (segment.Native == null) return;
        Check(token);
        Task task;
        try
        {
            task = segment.Native.PlayAsync(_playback!.Token)
                ?? throw new InvalidOperationException("Transition returned no task.");
            if (task.IsCompleted)
            {
                task.GetAwaiter().GetResult();
                return;
            }
        }
        catch (Exception error)
        {
            ReportEffect(error);
            return;
        }
        _writers++;
        ObservePlayback(task, _wake);
    }

    private void ObservePlayback(Task task, UIKernel.Receipt wake)
    {
        bool settled = false;
        ((IUIFrameHost)Context.Host).Observe(task, () =>
        {
            Context.Host.VerifyAccess();
            if (settled) return;
            settled = true;
            Exception? failure = null;
            try { task.GetAwaiter().GetResult(); }
            catch (Exception error) { failure = error; }
            wake.Complete(failure);
        });
    }

    private void ReportEffect(Exception error)
    {
        if (error is OperationCanceledException && (_playback?.IsCancellationRequested == true ||
            _operationToken.IsCancellationRequested || Revoked || PlaybackInvalid)) return;
        Context.Report(error, "Window transition effect");
    }

    private void RecordFailure(Exception error)
    {
        if (_playbackFailure == null) _playbackFailure = error;
        else UIFailure.AddSecondary(_playbackFailure, error);
        if (error is not OperationCanceledException) Context.Report(error, "Window transition");
    }

    internal bool StoppedWriting(Exception? error, bool abandoned = false)
    {
        if (error != null)
        {
            if (abandoned && error is not OperationCanceledException) RecordFailure(error);
            else ReportEffect(error);
        }
        return --_writers == 0;
    }

    internal void ProgressEnded(Exception? error)
    {
        if (StoppedWriting(error)) _wake.ProgressReady();
    }

    internal void CancelPlayback()
    {
        if (_playback == null || _playback.IsCancellationRequested) return;
        FinishPresentation(false);
        try { _playback.Cancel(); }
        catch (Exception error) { ReportEffect(error); }
    }

    internal bool TryFinishPlayback(CancellationToken token, bool abort, out Exception? failure)
    {
        if (!Stopping && !abort)
        {
            try { Check(token); }
            catch (Exception error) { RecordFailure(error); }
        }
        if (Stopping || abort)
        {
            CancelPlayback();
            Stop(_exit.Progress);
            Stop(_enter.Progress);
            Stop(_shared.Progress);
        }
        failure = null;
        if (_writers != 0) return false;
        Release(_exit);
        Release(_enter);
        Release(_shared);
        _playback!.Dispose();
        _playback = null;
        _source?.EndTransition();
        Next?.EndTransition();
        failure = _playbackFailure;
        return true;
    }

    private void Stop(PlaybackHandle handle)
    {
        if (!handle.Stop()) return;
        _writers--;
        if (handle.Owner!.ActiveCount == 0) Context.Kernel.Untrack(handle.Owner);
    }

    private void Release(Segment segment)
    {
        try
        {
            if (segment.Native != null) segment.Native.Restore();
            else segment.Progress.Release();
        }
        catch (Exception error) { ReportEffect(error); }
    }
}
