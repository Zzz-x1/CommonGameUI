using Xunit;

namespace UIFramework.Tests;

public sealed class ModalKernelTests
{
    private sealed class Button : IWindowButtonGate
    {
        public event Action? Clicked;
        internal bool Blocked, Disabled;
        public void Protect(bool blocked)
        {
            Blocked = blocked;
        }

        internal void Click()
        {
            if (!Disabled) Clicked?.Invoke();
        }
    }

    private sealed class Settings : WindowView
    {
        internal readonly Button Close = new(), Back = new(), Other = new(), Save = new();
        internal Func<Task> Leave = () => Task.CompletedTask;
        internal TaskCompletionSource<bool> Saving = new();
        internal int Leaves, Inspected, Activations, Closes;
        internal bool Page;
        internal bool? ExitReuse;

        protected override void OnCreate()
        {
            var leave = CreateInputGroup();
            BindClick(Close, Ask, protect: leave);
            BindClick(Back, Ask, protect: leave);
            BindDismiss(source => source == DismissSource.Escape ? Ask() : Task.CompletedTask, protect: leave);
            var other = CreateInputGroup();
            BindClick(Other, () => Inspected++, protect: other);
            BindClick(Save, () => Saving.Task, protect: Page ? this : other);
        }

        internal async Task Exit()
        {
            await CloseSelfAsync();
        }

        private Task Ask()
        {
            Leaves++;
            return Leave();
        }

        protected override void OnActivated(StateChangeContext context)
        {
            Activations++;
        }

        protected override void OnExited(LifecycleContext operation)
        {
            ExitReuse = operation.IsCacheReuse;
        }

        protected override void OnClose()
        {
            Closes++;
        }
    }

    private sealed class Question : Dialog<string, bool>
    {
        internal int Activations, Closes, Dismissals;
        internal Action? Activated;
        internal readonly Button Yes = new(), No = new(), Quit = new();
        internal Task<int>? Load;
        internal int Applied;

        protected override void OnCreate()
        {
            BindClick(Yes, () => Complete(true));
            BindClick(No, () => Complete(false));
            BindClick(Quit, Cancel);
            BindDismiss(source =>
            {
                Dismissals++;
                if (source == DismissSource.Escape) Complete(false);
            });
        }

        protected override void OnOpen()
        {
            if (Load != null) Prepare(_ => Load, value => Applied = value);
        }

        protected override void OnActivated(StateChangeContext context)
        {
            Activations++;
            Activated?.Invoke();
        }

        protected override void OnClose()
        {
            Closes++;
        }
    }

    private sealed class Logout : Dialog<bool>
    {
        protected override void OnCreate()
        {
            BindDismiss(_ => Complete(true), protect: this);
        }
    }

    private sealed class Circular : WindowView
    {
        internal ModalContainerNode Modal = null!;
        internal Window<Question, string, bool> Question = null!;

        protected override void OnOpen()
        {
            Prepare(async token => await Modal.EnqueueDialogAsync(Question, "Circular", token), _ => { });
        }
    }

    private sealed class Prompt : Dialog<int, int>
    {
        protected override void OnCreate()
        {
            BindDismiss(_ => Complete(Parameters));
        }
    }

    private sealed class Backdrop(Func<Task> dismiss) : MemoryElement, IUIBackdrop
    {
        internal Task Dismiss()
        {
            return dismiss();
        }

        public Task ShowAsync(bool animate, CancellationToken token)
        {
            throw new NotSupportedException();
        }

        public Task HideAsync(bool animate, CancellationToken token)
        {
            throw new NotSupportedException();
        }

        public void Restore(bool visible)
        {
            SetVisible(visible);
        }
    }

    private sealed class Backdrops : IUIBackdropFactory
    {
        internal readonly List<Backdrop> Made = new();
        public Task<IUIBackdrop> CreateAsync(IUIElement? mount, Func<Task> dismiss, CancellationToken token)
        {
            Made.Add(new Backdrop(dismiss));
            return Task.FromResult<IUIBackdrop>(Made[^1]);
        }
    }

    private sealed class Delay : NodeLifecycle
    {
        internal TaskCompletionSource<bool> Gate = new();

        public override Task DisposeAsync(IUINode node)
        {
            return Gate.Task;
        }
    }

    private readonly ManualHost host = new();
    private readonly TestHost loader = new();
    private readonly ModalContainerNode modal = new();
    private readonly Backdrops masks = new();
    private readonly Window<Settings> settings = new("Settings", cacheMode: NodeCacheMode.KeepAlive);
    private readonly Window<Question, string, bool> question = new("Question");
    private readonly Window<Prompt, int, int> prompt = new("Prompt");
    private readonly UINode background = new();
    private Question Current => Assert.IsType<Question>(modal.Current);

    private async Task<UIContext> Create(ModalBackdropMode mode = ModalBackdropMode.Shared)
    {
        var ui = new UIContext(host, loader, host);
        await background.AttachAsync(ui.Root, "Lobby", new MemoryElement(), initiallyVisible: true);
        modal.ConfigureBackdrop(masks, mode);
        await modal.AttachAsync(ui.Root, "Modals", new MemoryElement());
        return ui;
    }

    private Settings Open()
    {
        var call = modal.OpenAsync(settings);
        host.Tick();
        return call.GetResult().View;
    }

    private async Task<(PanelContainerNode Panels, WindowRef<Settings> Shop)> AttachShopDialogs(UIContext ui)
    {
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels");
        var open = panels.OpenAsync(settings);
        host.Tick();
        var shop = open.GetResult();
        modal.ConfigureBackdrop(masks);
        await modal.AttachAsync(shop.View, "ShopDialogs");
        return (panels, shop);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HiddenPanelRejectsNewModalsBeforeLoading(bool questionDialog)
    {
        await using var ui = new UIContext(host, loader, host);
        var (panels, shop) = await AttachShopDialogs(ui);
        var hide = panels.HideAsync(shop);
        host.Tick();
        hide.GetResult();
        Assert.False(modal.IsActive);

        UIOperation rejected = questionDialog ? modal.ShowDialogAsync(question, "Leave?") : modal.OpenAsync(settings);
        Assert.Null(ui.PendingModal);
        host.Tick();
        Assert.True(rejected.IsCompleted);
        var failure = Assert.Throws<InvalidOperationException>(rejected.GetResult);
        Assert.Same(failure, Assert.Single(host.Errors));
        Assert.Single(loader.Loaded);
        Assert.Empty(masks.Made);
        Assert.Null(modal.Current);
        Assert.Null(ui.InputOwner);

        var show = panels.ShowAsync(shop);
        host.Tick();
        show.GetResult();
        var answer = modal.ShowDialogAsync(question, "Leave?");
        host.Tick();
        Assert.Same(Current, ui.InputOwner);
        Current.Yes.Click();
        host.Tick();
        Assert.True(answer.GetResult());
    }

    [Fact]
    public async Task HiddenPanelAllowsDialogCancellationButRejectsQueuedOpening()
    {
        await using var ui = new UIContext(host, loader, host);
        var (panels, shop) = await AttachShopDialogs(ui);
        using var cancel = new CancellationTokenSource();
        var active = modal.ShowDialogAsync(question, "First", cancel.Token);
        host.Tick();
        var next = modal.EnqueueDialogAsync(question, "Second");
        var hide = panels.HideAsync(shop);
        host.Tick();
        hide.GetResult();
        cancel.Cancel();
        host.Tick();
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => active.GetResult());
        Assert.True(next.IsCompleted);
        Assert.Throws<InvalidOperationException>(() => next.GetResult());
        Assert.Equal(2, loader.Loaded.Count);
        Assert.Single(masks.Made);
        Assert.Null(modal.Current);
        Assert.Null(ui.InputOwner);
    }

    private async Task<(ModalContainerNode System, Question Reconnect, UIOperation<bool> Result, MemoryFocus Focus)>
        ShowReconnect(UIContext ui, PanelContainerNode panels, WindowRef<Settings> shop, bool showShop)
    {
        var hide = panels.HideAsync(shop);
        host.Tick();
        hide.GetResult();
        Assert.Null(ui.InputOwner);
        var system = new ModalContainerNode();
        system.ConfigureBackdrop(masks);
        await system.AttachAsync(ui.Root, "SystemDialogs");
        var result = system.ShowDialogAsync(question, "Reconnect?");
        host.Tick();
        var reconnect = Assert.IsType<Question>(system.Current);
        host.FocusHost = loader;
        var focus = new MemoryFocus(reconnect.Element!);
        Assert.True(host.TryFocus(reconnect.Element, focus));
        if (showShop)
        {
            var show = panels.ShowAsync(shop);
            host.Tick();
            show.GetResult();
        }
        AssertReconnectOwnsInput(ui, reconnect, focus);
        return (system, reconnect, result, focus);
    }

    private void AssertReconnectOwnsInput(UIContext ui, Question reconnect, MemoryFocus focus)
    {
        Assert.Same(reconnect, ui.InputOwner);
        Assert.Same(focus, host.CaptureFocus());
        Assert.True(reconnect.IsInteractive);
        Assert.True(Assert.IsType<MemoryElement>(reconnect.Element).Interactive);
        Assert.True(masks.Made[^1].Interactive);
        Assert.Equal(1, reconnect.Activations);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData("cancel", false)]
    [InlineData("cancel", true)]
    [InlineData("close", false)]
    [InlineData("close", true)]
    [InlineData("dispose", false)]
    [InlineData("dispose", true)]
    public async Task RetainedQuestionCanEndWhileReconnectOwnsInput(string action, bool showShop)
    {
        await using var ui = new UIContext(host, loader, host);
        var (panels, shop) = await AttachShopDialogs(ui);
        var lower = action == "cancel" ? null : Open();
        using var token = new CancellationTokenSource();
        var answer = modal.ShowDialogAsync(question, "Buy?", token.Token);
        host.Tick();
        var confirm = Current;
        var (system, reconnect, result, focus) = await ShowReconnect(ui, panels, shop, showShop);
        var exits = 0;
        var close = action == "close" ? modal.CloseAsync(confirm.Self, transition: Transitions.Async(_ =>
        {
            exits++;
            return Task.CompletedTask;
        })) : null;
        if (action == "cancel") token.Cancel();
        if (action == "dispose") await confirm.DisposeAsync();
        host.Tick();
        host.Tick();
        close?.GetResult();
        Assert.Equal(action == "close" && showShop ? 1 : 0, exits);
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        Assert.Same(lower, modal.Current);
        Assert.Equal(1, confirm.Closes);
        Assert.Equal(1, confirm.Activations);
        Assert.Equal(1, Assert.IsType<MemoryElement>(confirm.Element).Disposals);
        if (lower != null)
        {
            Assert.False(lower.IsInteractive);
            Assert.Equal(1, lower.Activations);
        }
        AssertReconnectOwnsInput(ui, reconnect, focus);
        Assert.False(result.IsCompleted);
        Assert.True(system.RequestDismiss(DismissSource.Escape));
        host.Tick();
        Assert.False(result.GetResult());
        Assert.Same(showShop ? lower : null, ui.InputOwner);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetainedCoveredQuestionExpiresWithoutReactivatingItsCover(bool showShop)
    {
        await using var ui = new UIContext(host, loader, host);
        var (panels, shop) = await AttachShopDialogs(ui);
        using var token = new CancellationTokenSource();
        var answer = modal.ShowDialogAsync(question, "Buy?", token.Token);
        host.Tick();
        var confirm = Current;
        var cover = Open();
        var mask = Assert.Single(masks.Made);
        var (_, reconnect, _, focus) = await ShowReconnect(ui, panels, shop, showShop);
        token.Cancel();
        host.Tick();
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        Assert.Equal(1, confirm.Closes);
        Assert.Equal(1, confirm.Activations);
        Assert.Same(cover, modal.Current);
        Assert.Equal(1, cover.Activations);
        Assert.False(cover.IsInteractive);
        Assert.Same(mask, modal.CurrentBackdrop);
        Assert.False(mask.Interactive);
        Assert.Equal(0, mask.Disposals);
        AssertReconnectOwnsInput(ui, reconnect, focus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheInputOwnerConsumesEscapeAndBackdrop(bool showShop)
    {
        await using var ui = new UIContext(host, loader, host);
        var (panels, shop) = await AttachShopDialogs(ui);
        var answer = modal.ShowDialogAsync(question, "Buy?");
        host.Tick();
        var confirm = Current;
        var shopMask = Assert.Single(masks.Made);
        var (system, reconnect, result, focus) = await ShowReconnect(ui, panels, shop, showShop);
        await shopMask.Dismiss();
        Assert.False(modal.RequestDismiss(DismissSource.Escape));
        Assert.Equal(0, confirm.Dismissals);
        Assert.False(answer.IsCompleted);
        await masks.Made[^1].Dismiss();
        Assert.Equal(1, reconnect.Dismissals);
        AssertReconnectOwnsInput(ui, reconnect, focus);
        Assert.True(system.RequestDismiss(DismissSource.Escape));
        host.Tick();
        Assert.False(result.GetResult());
        Assert.Equal(2, reconnect.Dismissals);
        if (!showShop)
        {
            Assert.Null(ui.InputOwner);
            var show = panels.ShowAsync(shop);
            host.Tick();
            show.GetResult();
        }
        Assert.Same(confirm, ui.InputOwner);
        Assert.True(shopMask.Interactive);
        confirm.Yes.Click();
        host.Tick();
        Assert.True(answer.GetResult());
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RetainedAndOwningDialogsCanCloseInTheSameFrame(bool ownerFirst, bool hasLower)
    {
        await using var ui = new UIContext(host, loader, host);
        var (panels, shop) = await AttachShopDialogs(ui);
        var lower = hasLower ? Open() : null;
        var answer = modal.ShowDialogAsync(question, "Buy?");
        host.Tick();
        var confirm = Current;
        var (system, reconnect, result, _) = await ShowReconnect(ui, panels, shop, showShop: true);
        var closeOwner = ownerFirst ? system.CloseAsync(reconnect.Self) : null;
        var closeShop = modal.CloseAsync(confirm.Self);
        closeOwner ??= system.CloseAsync(reconnect.Self);
        host.Tick();
        closeShop.GetResult();
        closeOwner.GetResult();
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        Assert.Throws<OperationCanceledException>(() => result.GetResult());
        Assert.Same(lower, ui.InputOwner);
        Assert.Null(system.Current);
        Assert.Same(lower, modal.Current);
        Assert.True(lower?.IsInteractive ?? shop.View.IsInteractive);
        Assert.Equal(1, confirm.Activations);
        Assert.Equal(1, confirm.Closes);
        Assert.Equal(1, reconnect.Closes);
        Assert.Equal(1, masks.Made[1].Disposals);
        Assert.Equal(hasLower ? 0 : 1, masks.Made[0].Disposals);
        Assert.Equal(hasLower, masks.Made[0].Interactive);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HidingTypedPanelReleasesNestedDialogInput(bool anotherDialog)
    {
        await using var ui = new UIContext(host, loader, host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels");
        var window = new Window<Settings>("Window", windowMode: WindowInstanceMode.Multiple);
        var open = panels.OpenAsync(window);
        var other = panels.OpenAsync(window);
        host.Tick();
        var shop = open.GetResult();
        var lobby = other.GetResult().View;
        modal.ConfigureBackdrop(masks);
        await modal.AttachAsync(shop.View, "ShopDialogs", new MemoryElement());
        var answer = modal.ShowDialogAsync(question, "Leave?");
        host.Tick();
        var confirm = Current;
        Assert.Same(confirm, ui.InputOwner);
        Assert.True(confirm.IsInteractive);
        Assert.False(lobby.IsInteractive);

        var hide = panels.HideAsync(shop);
        host.Tick();
        hide.GetResult();
        host.Tick();
        Assert.False(shop.View.IsVisible);
        Assert.False(confirm.IsVisible);
        Assert.False(confirm.IsInteractive);
        Assert.Same(confirm, modal.Current);
        Assert.False(answer.IsCompleted);
        lobby.Other.Click();
        var mask = Assert.Single(masks.Made);
        var nativeLobby = Assert.IsType<MemoryElement>(lobby.Element);
        Assert.Null(ui.InputOwner);
        Assert.True(lobby.IsInteractive);
        Assert.True(nativeLobby.Interactive);
        Assert.Equal(1, lobby.Inspected);
        Assert.False(mask.Interactive);

        if (anotherDialog)
        {
            var otherDialogs = new ModalContainerNode();
            otherDialogs.DisableBackdrop();
            await otherDialogs.AttachAsync(ui.Root, "SystemDialogs");
            var otherOpen = otherDialogs.OpenAsync(settings);
            host.Tick();
            var system = otherOpen.GetResult();
            var show = panels.ShowAsync(shop);
            host.Tick();
            show.GetResult();
            Assert.Same(system.View, ui.InputOwner);
            Assert.False(confirm.IsInteractive);
            Assert.False(mask.Interactive);
            var close = otherDialogs.CloseAsync(system);
            host.Tick();
            close.GetResult();
        }
        else
        {
            var display = Assert.IsType<MemoryElement>(confirm.Element);
            var failure = display.EnableFailure = new IOException("restore confirmation");
            var failed = panels.ShowAsync(shop);
            host.Tick();
            Assert.Same(failure, Assert.Throws<IOException>(failed.GetResult));
            Assert.Null(ui.InputOwner);
            Assert.False(shop.View.IsVisible);
            Assert.False(mask.Interactive);
            Assert.True(nativeLobby.Interactive);
            Assert.Same(failure, Assert.Single(host.Errors));
            display.EnableFailure = null;
            var retry = panels.ShowAsync(shop);
            host.Tick();
            retry.GetResult();
        }
        Assert.Same(confirm, ui.InputOwner);
        Assert.True(confirm.IsInteractive);
        Assert.True(mask.Interactive);
        Assert.False(lobby.IsInteractive);
        confirm.Yes.Click();
        host.Tick();
        Assert.True(answer.GetResult());
        Assert.Equal(anotherDialog ? 0 : 1, host.Errors.Count);
    }

    [Fact]
    public async Task NestedDialogRoutesThroughPanelButRejectsPanelClicks()
    {
        await using var ui = new UIContext(host, loader, host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels");
        var window = new Window<Settings>("Settings", windowMode: WindowInstanceMode.Multiple);
        var open = panels.OpenAsync(window);
        var other = panels.OpenAsync(window);
        host.Tick();
        var panel = open.GetResult().View;
        var sibling = other.GetResult().View;
        modal.ConfigureBackdrop(masks);
        await modal.AttachAsync(panel, "Dialogs", new MemoryElement());
        var answer = modal.ShowDialogAsync(question, "Leave?");
        Assert.True(panel.IsInteractive);
        host.Tick();

        Assert.Same(Current, ui.InputOwner);
        Assert.True(panel.IsActive);
        Assert.False(panel.IsInteractive);
        Assert.False(modal.IsInteractive);
        Assert.True(Assert.IsType<MemoryElement>(panel.Element).Interactive);
        Assert.True(Current.IsInteractive);
        panel.Other.Click();
        sibling.Other.Click();
        Assert.Equal(0, panel.Inspected);
        Assert.Equal(0, sibling.Inspected);
        var mask = Assert.Single(masks.Made);
        Assert.True(mask.Interactive);
        await mask.Dismiss();
        Assert.Equal(1, Current.Dismissals);
        Current.Yes.Click();
        host.Tick();
        Assert.True(answer.GetResult());
        panel.Other.Click();
        sibling.Other.Click();
        Assert.Equal(1, panel.Inspected);
        Assert.Equal(1, sibling.Inspected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettingsSharesLeaveAcrossButtonsAndEscapeThenRetries(bool escapeFirst)
    {
        await using var ui = await Create();
        Assert.False(modal.RequestDismiss(DismissSource.Escape));
        var view = Open();
        view.Leave = async () =>
        {
            view.Back.Click();
            Assert.True(modal.RequestDismiss(DismissSource.Escape));
            if (await modal.ShowDialogAsync(question, "Discard?", view.OpenLifetime)) await view.Exit();
        };
        if (escapeFirst) Assert.True(modal.RequestDismiss(DismissSource.Escape));
        else view.Close.Click();
        view.Back.Click();
        view.Close.Click();
        Assert.True(modal.RequestDismiss(DismissSource.Escape));
        Assert.True(view.Close.Blocked && view.Back.Blocked);
        Assert.Equal(1, view.Leaves);
        host.Tick();
        Assert.True(view.IsVisible && !view.IsActive);
        Assert.Same(Current, ui.InputOwner);
        await Assert.Single(masks.Made).Dismiss();
        Assert.Equal(1, Current.Dismissals);
        Assert.True(modal.RequestDismiss(DismissSource.Escape));
        Assert.True(modal.RequestDismiss(DismissSource.Escape));
        Assert.Equal(2, Current.Dismissals);
        host.Tick();
        host.Tick();
        Assert.True(view.IsInteractive && !view.Back.Blocked);
        Assert.Equal(2, view.Activations);
        view.Back.Click();
        host.Tick();
        Current.Yes.Click();
        host.Tick();
        Assert.True(view.IsInteractive);
        Assert.True(view.Close.Blocked);
        host.Tick();
        Assert.Equal(2, view.Leaves);
        Assert.Equal(1, view.Closes);
        Assert.Null(modal.Current);
        Assert.True(background.IsInteractive);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task GatesReleaseOnFailureAndCancellationWithoutChangingOtherGroupsOrBusinessState()
    {
        await using var ui = await Create();
        var view = Open();
        var gate = new TaskCompletionSource<bool>();
        view.Leave = () => gate.Task;
        view.Close.Click();
        view.Other.Click();
        view.Save.Click();
        view.Other.Click();
        Assert.Equal(1, view.Inspected);
        view.Back.Disabled = true;
        var error = new Exception();
        gate.SetException(error);
        host.Tick();
        Assert.Same(error, Assert.Single(host.Errors));
        Assert.True(view.Back.Disabled && !view.Back.Blocked && view.Other.Blocked);
        view.Leave = () => Task.FromCanceled(new CancellationToken(true));
        Assert.True(modal.RequestDismiss(DismissSource.Escape));
        Assert.False(view.Close.Blocked);
        view.Leave = () => throw new InvalidOperationException();
        view.Close.Click();
        Assert.Equal(2, host.Errors.Count);
        Assert.False(view.Close.Blocked);
        view.Saving.SetResult(true);
        host.Tick();
        Assert.False(view.Other.Blocked);
    }

    [Fact]
    public async Task OldCallbackCannotUnlockNewOpeningOrWholePage()
    {
        await using var ui = await Create();
        var old = Open();
        var gate = new TaskCompletionSource<bool>();
        old.Leave = () => gate.Task;
        old.Close.Click();
        var close = modal.CloseAsync(old.Self);
        host.Tick();
        close.GetResult();
        var reopen = modal.OpenAsync(new Window<Settings>("Settings", () => new Settings { Page = true },
            cacheMode: NodeCacheMode.KeepAlive));
        host.Tick();
        var fresh = reopen.GetResult().View;
        Assert.NotSame(old, fresh);
        fresh.Save.Click();
        gate.SetResult(true);
        host.Tick();
        Assert.False(fresh.IsInteractive);
        Assert.True(modal.RequestDismiss(DismissSource.Escape));
        Assert.Equal(0, fresh.Leaves);
        fresh.Saving.SetResult(true);
        host.Tick();
        Assert.True(fresh.IsInteractive);
    }

    [Fact]
    public async Task ResultLockedBeforeCancellationAndDeliveredOnlyAfterCleanup()
    {
        await using var ui = await Create();
        using var token = new CancellationTokenSource();
        var delay = new Delay();
        var view = new Question();
        view.AddLifecycle(delay);
        var answer = modal.ShowDialogAsync(new Window<Question, string, bool>("Q", () => view), "Buy?", token.Token);
        Assert.True(background.IsInteractive);
        Assert.False(modal.RequestDismiss(DismissSource.Escape));
        host.Tick();
        Assert.False(background.IsInteractive);
        var queued = modal.EnqueueDialogAsync(question, "Invite");
        int resumes = 0;
        answer.OnCompleted(() => resumes++);
        answer.OnCompleted(() => resumes++);
        view.Yes.Click();
        view.No.Click();
        token.Cancel();
        host.Tick();
        Assert.Null(modal.Current);
        Assert.False(answer.IsCompleted);
        Assert.Single(loader.Loaded);
        delay.Gate.SetResult(true);
        host.Tick();
        Assert.True(answer.GetResult());
        Assert.True(answer.GetResult());
        Assert.Equal(2, resumes);
        Assert.Equal(1, view.Closes);
        Assert.Null(modal.Current);
        host.Tick();
        Assert.Equal("Invite", Current.Parameters);
        Current.Quit.Click();
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => queued.GetResult());
    }

    [Theory]
    [InlineData(ModalBackdropMode.Shared)]
    [InlineData(ModalBackdropMode.PerModal)]
    public async Task CoveredCancellationRemovesOnlyExpiredDialog(ModalBackdropMode mode)
    {
        await using var ui = await Create(mode);
        using var token = new CancellationTokenSource();
        var invite = modal.ShowDialogAsync(question, "Invite", token.Token);
        host.Tick();
        var first = Current;
        var alert = Open();
        var backdrop = modal.CurrentBackdrop;
        var pending = modal.EnqueueDialogAsync(question, "Later");
        var worker = new Thread(token.Cancel);
        worker.Start();
        worker.Join();
        Assert.False(invite.IsCompleted);
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => invite.GetResult());
        Assert.Same(alert, ui.InputOwner);
        Assert.Same(backdrop, modal.CurrentBackdrop);
        Assert.True(alert.IsInteractive);
        Assert.Equal(1, alert.Activations);
        Assert.Equal(1, first.Closes);
        Assert.Equal(1, first.Activations);
        Assert.False(pending.IsCompleted);
        var close = modal.CloseCurrentAsync();
        host.Tick();
        close.GetResult();
        Assert.Null(modal.Current);
        Assert.All(masks.Made, mask => Assert.Equal(1, mask.Disposals));
        host.Tick();
        Assert.Equal("Later", Current.Parameters);
    }

    [Fact]
    public async Task CachedOpeningFinishesReuseWhenItAlsoRemovesAnExpiredInvitation()
    {
        await using var ui = await Create();
        var cached = Open();
        var close = modal.CloseCurrentAsync();
        host.Tick();
        close.GetResult();
        Assert.True(cached.IsCached);

        using var expiry = new CancellationTokenSource();
        var invite = modal.ShowDialogAsync(question, "Invite", expiry.Token);
        host.Tick();
        var covered = Current;
        var other = modal.ShowDialogAsync(prompt, 1);
        host.Tick();
        var reopen = modal.OpenAsync(settings, transition: Transitions.Async(_ =>
        {
            expiry.Cancel();
            return Task.CompletedTask;
        }));
        host.Tick();
        Assert.Same(cached, reopen.GetResult().View);
        Assert.Throws<OperationCanceledException>(() => invite.GetResult());
        Assert.Equal(1, covered.Closes);
        Assert.False(other.IsCompleted);
        Assert.True(cached.IsInteractive);
        var leave = modal.CloseCurrentAsync();
        host.Tick();
        leave.GetResult();
        Assert.Equal(2, cached.Closes);
        Assert.False(cached.ExitReuse);
    }

    [Fact]
    public async Task CoveredExpiryLeavesSimultaneouslyCancelledTopToItsOwnClose()
    {
        await using var ui = await Create(ModalBackdropMode.PerModal);
        var survivor = Open();
        var backdrop = Assert.Single(masks.Made);
        using var covered = new CancellationTokenSource();
        using var top = new CancellationTokenSource();
        var first = modal.ShowDialogAsync(question, "Invite", covered.Token);
        host.Tick();
        var last = modal.ShowDialogAsync(prompt, 1, top.Token);
        host.Tick();
        var topDisplay = (MemoryElement)modal.Current!.Element!;
        covered.Cancel();
        top.Cancel();
        host.Tick();
        Assert.False(topDisplay.Interactive);
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => first.GetResult());
        Assert.Throws<OperationCanceledException>(() => last.GetResult());
        Assert.Same(survivor, ui.InputOwner);
        Assert.True(survivor.IsInteractive && backdrop.Interactive);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task SimultaneousReturnNeverReactivatesExpiredTarget()
    {
        await using var ui = await Create();
        using var token = new CancellationTokenSource();
        var settingsView = Open();
        var answer = modal.ShowDialogAsync(question, "Expired", token.Token);
        host.Tick();
        var old = Current;
        int expiredReturns = 0;
        var top = modal.ShowDialogAsync(prompt, 42,
            transition: Transitions.Pair(Transitions.None, Transitions.Group(shared: Transitions.Async(_ =>
            {
                expiredReturns++;
                return Task.CompletedTask;
            }))));
        host.Tick();
        modal.RequestDismiss(DismissSource.Backdrop);
        token.Cancel();
        host.Tick();
        Assert.Equal(42, top.GetResult());
        Assert.Equal(0, expiredReturns);
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        Assert.Equal(1, old.Activations);
        Assert.Equal(1, old.Closes);
        Assert.Same(settingsView, modal.Current);
        Assert.True(settingsView.IsInteractive);
        host.Tick();
        Assert.Equal(1, old.Closes);
    }

    [Fact]
    public async Task QueueIsIndependentAndYieldsToContinuationBeforePromotion()
    {
        await using var ui = await Create();
        using var token = new CancellationTokenSource();
        Func<Window<Question, string, bool>, string, CancellationToken, IUITransition?, UIOperation<bool>> enqueue =
            modal.EnqueueDialogAsync;
        var first = enqueue(question, "Invite A", default, null);
        var drop = modal.EnqueueDialogAsync(question, "Expired", token.Token);
        var second = modal.EnqueueDialogAsync(prompt, 8);
        token.Cancel();
        host.Tick();
        Assert.Single(loader.Loaded);
        Assert.Throws<OperationCanceledException>(() => drop.GetResult());
        UIOperation<WindowRef<Settings>>? reward = null;
        first.OnCompleted(() => reward = modal.OpenAsync(settings));
        Current.No.Click();
        host.Tick();
        Assert.False(first.GetResult());
        host.Tick();
        Assert.Same(reward!.GetResult().View, modal.Current);
        Assert.False(second.IsCompleted);
        _ = modal.CloseCurrentAsync();
        host.Tick();
        host.Tick();
        modal.RequestDismiss(DismissSource.Escape);
        host.Tick();
        Assert.Equal(8, second.GetResult());
    }

    [Fact]
    public async Task DuplicateAndCoveredSingleAreRejectedWithoutReplacingAnswer()
    {
        await using var ui = await Create();
        var view = Open();
        var same = modal.OpenAsync(settings);
        host.Tick();
        Assert.Same(view.Self, same.GetResult());
        var answer = modal.ShowDialogAsync(question, "One");
        host.Tick();
        var duplicate = modal.ShowDialogAsync(question, "Two");
        host.Tick();
        Assert.Throws<InvalidOperationException>(() => duplicate.GetResult());
        var covered = modal.OpenAsync(settings);
        host.Tick();
        Assert.Throws<InvalidOperationException>(() => covered.GetResult());
        var bad = modal.CloseAsync(view.Self);
        host.Tick();
        Assert.Throws<InvalidOperationException>(bad.GetResult);
        Assert.Equal("One", Current.Parameters);
        Assert.True(Current.IsInteractive);
        var close = modal.CloseToAsync(view.Self);
        host.Tick();
        close.GetResult();
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        Assert.True(view.IsInteractive);
    }

    [Fact]
    public async Task SuspendedPreparationCancellationAndLateCompletionDoNotAffectNextQuestion()
    {
        await using var ui = await Create();
        var load = new TaskCompletionSource<int>();
        using var token = new CancellationTokenSource();
        var view = new Question { Load = load.Task };
        var old = modal.ShowDialogAsync(new Window<Question, string, bool>("Question", () => view), "Old", token.Token);
        host.Tick();
        Assert.False(background.IsInteractive);
        token.Cancel();
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => old.GetResult());
        Assert.True(background.IsInteractive);
        var next = modal.ShowDialogAsync(question, "New");
        load.SetResult(3);
        host.Tick();
        Assert.Equal(0, view.Applied);
        Assert.Equal("New", Current.Parameters);
        Assert.False(next.IsCompleted);
    }

    [Fact]
    public async Task FailuresAreDeliveredAfterRemovalAndBeforeTheNextInvitation()
    {
        await using var ui = await Create();
        var answer = modal.ShowDialogAsync(question, "A");
        host.Tick();
        var failure = new Exception();
        ((MemoryElement)Current.Element!).DisposeFailure = failure;
        var secondary = new Exception("mask cleanup");
        Assert.Single(masks.Made).DisposeFailure = secondary;
        var next = modal.EnqueueDialogAsync(question, "B");
        Current.Yes.Click();
        host.Tick();
        Assert.Same(failure, Assert.Throws<Exception>(() => answer.GetResult()));
        Assert.Contains(failure, host.Errors);
        Assert.Same(secondary, Assert.Single(UIFailure.GetSecondaryExceptions(failure)));
        host.Tick();
        Assert.Equal("B", Current.Parameters);
        Assert.False(next.IsCompleted);
    }

    [Fact]
    public async Task ContextShutdownSettlesActiveAndQueuedResultsWithoutAFrame()
    {
        var ui = await Create();
        var active = modal.ShowDialogAsync(question, "A");
        var queued = modal.EnqueueDialogAsync(question, "B");
        host.Tick();
        await ui.DisposeAsync();
        Assert.ThrowsAny<OperationCanceledException>(() => active.GetResult());
        Assert.Throws<ObjectDisposedException>(() => queued.GetResult());
        Assert.Equal(1, Assert.Single(masks.Made).Disposals);
    }

    [Fact]
    public async Task NativeReturnFailurePreservesOriginalAndRetiresAnsweredDialog()
    {
        await using var ui = await Create();
        var answer = modal.ShowDialogAsync(question, "A");
        host.Tick();
        var view = Current;
        var failure = new Exception("restore background");
        ((MemoryElement)background.Element!).EnableFailure = failure;
        view.Yes.Click();
        host.Tick();
        Assert.Same(failure, Assert.Throws<Exception>(() => answer.GetResult()));
        Assert.Contains(failure, host.Errors);
        Assert.Equal(1, view.Closes);
        Assert.Null(modal.Current);
        Assert.Null(ui.InputOwner);
        ((MemoryElement)background.Element!).EnableFailure = null;
    }

    [Fact]
    public async Task PendingCancellationBeatsAnAnswerAndCannotCancelTheNextInstance()
    {
        await using var ui = await Create();
        using var token = new CancellationTokenSource();
        var cached = new Window<Question, string, bool>("Question", cacheMode: NodeCacheMode.KeepAlive);
        var answer = modal.ShowDialogAsync(cached, "Old", token.Token);
        host.Tick();
        var view = Current;
        var reference = view.Self;
        token.Cancel();
        view.Yes.Click();
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        var another = modal.ShowDialogAsync(cached, "New");
        host.Tick();
        Assert.Same(view, Current);
        Assert.NotSame(reference, Current.Self);
        var stale = modal.CloseAsync(reference);
        Assert.False(stale.IsCompleted);
        Assert.False(another.IsCompleted);
        Current.Yes.Click();
        host.Tick();
        Assert.True(another.GetResult());
        stale.GetResult();
    }

    [Fact]
    public async Task FailureCancelsDependentReturnAndTheQueueContinuesAfterCleanup()
    {
        await using var ui = await Create();
        var failure = new Exception();
        loader.LoadFailure = failure;
        var first = modal.EnqueueDialogAsync(question, "One");
        var back = modal.CloseCurrentAsync();
        var second = modal.EnqueueDialogAsync(question, "Two");
        host.Tick();
        Assert.Same(failure, Assert.Throws<Exception>(() => first.GetResult()));
        Assert.Throws<OperationCanceledException>(back.GetResult);
        loader.LoadFailure = null;
        host.Tick();
        Assert.Equal("Two", Current.Parameters);
        Assert.False(second.IsCompleted);
    }

    [Fact]
    public async Task ConcurrentPanelAndDialogUseTheFinalInputOwner()
    {
        await using var ui = await Create();
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Cards", new MemoryElement());
        var card = panel.OpenAsync(settings);
        var first = modal.ShowDialogAsync(question, "Question");
        host.Tick();
        var view = card.GetResult().View;
        Assert.False(view.IsInteractive);
        Assert.False(((MemoryElement)view.Element!).Interactive);
        Current.Yes.Click();
        var other = panel.OpenAsync(settings);
        host.Tick();
        Assert.True(first.GetResult());
        Assert.Same(view, other.GetResult().View);
        Assert.True(view.IsInteractive);
        Assert.True(((MemoryElement)view.Element!).Interactive);
    }

    [Fact]
    public async Task NativeLossCancelsOnlyTheTopQuestion()
    {
        await using var ui = await Create();
        var view = Open();
        var first = modal.ShowDialogAsync(question, "Question");
        host.Tick();
        await Current.DisposeAsync();
        Assert.Throws<OperationCanceledException>(() => first.GetResult());
        Assert.Same(view, ui.InputOwner);
        Assert.True(view.IsInteractive);
        Assert.Equal(0, Assert.Single(masks.Made).Disposals);
    }

    [Fact]
    public async Task SingleQuestionIsReservedOnTickButWaitingInvitationsAreNot()
    {
        await using var ui = await Create();
        var view = Open();
        var logout = new Window<Logout, ValueTuple, bool>("Logout");
        var later = modal.EnqueueDialogAsync(logout);
        var nested = modal.ShowDialogAsync(logout);
        var duplicate = modal.ShowDialogAsync(logout);
        Assert.False(duplicate.IsCompleted);
        host.Tick();
        Assert.True(duplicate.IsCompleted);
        Assert.Throws<InvalidOperationException>(() => duplicate.GetResult());
        Assert.True(modal.Current!.IsInteractive);
        Assert.True(modal.RequestDismiss(DismissSource.Escape));
        host.Tick();
        Assert.True(nested.GetResult());
        Assert.False(later.IsCompleted);
        Assert.True(view.IsInteractive);
        Assert.Equal(2, loader.Loaded.Count);
        _ = modal.CloseAsync(view.Self);
        host.Tick();
        host.Tick();
        Assert.True(modal.RequestDismiss(DismissSource.Escape));
        host.Tick();
        Assert.True(later.GetResult());
        Assert.Equal(3, loader.Loaded.Count);
    }

    [Fact]
    public async Task ExpiredInvitationWaitsForItsOwnCleanupWithoutBlockingTheAlert()
    {
        await using var ui = await Create(ModalBackdropMode.PerModal);
        using var token = new CancellationTokenSource();
        var delay = new Delay();
        var view = new Question();
        view.AddLifecycle(delay);
        var result = modal.ShowDialogAsync(new Window<Question, string, bool>("Q", () => view), "Invite", token.Token);
        host.Tick();
        var oldMask = Assert.Single(masks.Made);
        var alert = Open();
        token.Cancel();
        host.Tick();
        Assert.False(result.IsCompleted);
        Assert.True(alert.IsInteractive);
        delay.Gate.SetResult(true);
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => result.GetResult());
        await oldMask.Dismiss();
        Assert.Equal(0, alert.Leaves);
        Assert.Equal(1, view.Closes);
        Assert.True(alert.IsInteractive);
    }

    [Fact]
    public async Task CancellingBatchReturnDoesNotCancelIndependentCoveredExpiry()
    {
        await using var ui = await Create();
        var view = Open();
        using var expiry = new CancellationTokenSource();
        using var back = new CancellationTokenSource();
        var invitation = modal.ShowDialogAsync(question, "Invite", expiry.Token);
        host.Tick();
        var alert = modal.ShowDialogAsync(prompt, 5);
        host.Tick();
        var close = modal.CloseToAsync(view.Self, back.Token);
        back.Cancel();
        expiry.Cancel();
        host.Tick();
        Assert.Throws<OperationCanceledException>(close.GetResult);
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => invitation.GetResult());
        Assert.True(modal.Current!.IsInteractive && ((MemoryElement)modal.Current.Element!).Interactive);
        Assert.False(alert.IsCompleted);
        modal.RequestDismiss(DismissSource.Escape);
        host.Tick();
        Assert.Equal(5, alert.GetResult());
        Assert.True(view.IsInteractive);
    }

    [Fact]
    public async Task OldResultAndNewOpeningHaveIndependentLifetimes()
    {
        await using var ui = await Create();
        var first = new Question();
        var delay = new Delay();
        first.AddLifecycle(delay);
        var old = modal.ShowDialogAsync(new Window<Question, string, bool>("Q", () => first), "Old");
        host.Tick();
        first.Yes.Click();
        host.Tick();
        var next = modal.ShowDialogAsync(question, "New");
        host.Tick();
        Assert.Equal("New", Current.Parameters);
        Assert.False(old.IsCompleted);
        delay.Gate.SetResult(true);
        host.Tick();
        Assert.True(old.GetResult());
        Assert.True(Current.IsInteractive);
        Assert.False(next.IsCompleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectCloseContinuationRunsBeforeIdleCheck(bool delayClose)
    {
        await using var ui = await Create();
        var view = new Settings();
        var delay = new Delay();
        if (delayClose) view.AddLifecycle(delay);
        var details = modal.OpenAsync(new Window<Settings>("Details", () => view));
        host.Tick();
        var invitation = modal.EnqueueDialogAsync(question, "Invitation");
        async Task Claim()
        {
            await modal.CloseAsync(details.GetResult());
            await modal.OpenAsync(new Window<Settings>("Reward"));
        }
        var claim = Claim();
        host.Tick();
        if (delayClose)
        {
            Assert.Single(loader.Loaded);
            delay.Gate.SetResult(true);
            host.Tick();
        }
        Assert.Null(modal.Current);
        Assert.Single(loader.Loaded);
        host.Tick();
        Assert.True(claim.IsCompletedSuccessfully);
        Assert.IsType<Settings>(modal.Current);
        Assert.False(invitation.IsCompleted);
        Assert.Equal(2, loader.Loaded.Count);
        _ = modal.CloseCurrentAsync();
        host.Tick();
        Assert.Null(modal.Current);
        host.Tick();
        Assert.Equal("Invitation", Current.Parameters);
    }

    [Fact]
    public async Task QueuedIdleFramesDoNotAllocateOrStartMoreWork()
    {
        await using var ui = await Create();
        _ = Open();
        for (int i = 0; i < 64; i++)
            _ = modal.EnqueueDialogAsync(question, "Invite");
        for (int i = 0; i < 128; i++)
            host.Tick();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++)
            host.Tick();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, bytes);
        Assert.Single(loader.Loaded);
    }

    [Fact]
    public async Task ExpiryAfterPublicationUsesTheFollowingCommit()
    {
        await using var ui = await Create();
        using var token = new CancellationTokenSource();
        var answer = modal.ShowDialogAsync(question, "Invite", token.Token);
        host.Tick();
        var invite = Current;
        var top = Open();
        invite.Activated = token.Cancel;
        _ = modal.CloseAsync(top.Self);
        host.Tick();
        Assert.Same(invite, modal.Current);
        Assert.False(answer.IsCompleted);
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        Assert.Null(modal.Current);
        Assert.Equal(1, invite.Closes);
    }

    [Fact]
    public async Task DialogInputAndQueueRejectWorkerAccessBeforeMutation()
    {
        await using var ui = await Create();
        var view = Open();
        int rejected = 0;
        var thread = new Thread(() =>
        {
            try { modal.RequestDismiss(DismissSource.Escape); }
            catch (InvalidOperationException) { rejected++; }
            try { modal.EnqueueDialogAsync(question, "Worker"); }
            catch (InvalidOperationException) { rejected++; }
            try { view.Close.Click(); }
            catch (InvalidOperationException) { rejected++; }
        });
        thread.Start();
        thread.Join();
        Assert.Equal(3, rejected);
        Assert.Equal(0, view.Leaves);
        Assert.True(view.IsInteractive);
        _ = modal.CloseAsync(view.Self);
        host.Tick();
        host.Tick();
        Assert.Null(modal.Current);
    }

    [Fact]
    public async Task DelayedPurchaseClosesOnceAndCommitsOnlyAfterAnswerCleanup()
    {
        await using var ui = await Create();
        var shop = Open();
        var confirmation = new Question();
        var delay = new Delay();
        confirmation.AddLifecycle(delay);
        var buy = new Window<Question, string, bool>("Buy", () => confirmation);
        int gold = 100, owned = 0, quantity = 2;
        var rewardFailure = new Exception("Reward unavailable");
        shop.Leave = async () =>
        {
            int ordered = quantity;
            if (!await modal.ShowDialogAsync(buy, $"Buy {ordered}?")) return;
            owned += ordered;
            gold -= 20 * ordered;
            await modal.ShowDialogAsync(prompt, ordered);
        };
        shop.Close.Click();
        host.Tick();
        confirmation.Yes.Click();
        confirmation.Yes.Click();
        shop.Back.Click();
        host.Tick();
        Assert.True(shop.IsInteractive);
        Assert.Equal(100, gold);
        quantity = 3;
        shop.Close.Click();
        modal.RequestDismiss(DismissSource.Escape);
        Assert.Equal(1, shop.Leaves);
        delay.Gate.SetResult(true);
        host.Tick();
        Assert.Equal(2, owned);
        Assert.Equal(60, gold);
        loader.LoadFailure = rewardFailure;
        host.Tick();
        host.Tick();
        Assert.Same(rewardFailure, Assert.Single(host.Errors));
        Assert.Equal(1, confirmation.Closes);
        Assert.True(shop.IsInteractive && !shop.Close.Blocked);
        Assert.Equal(2, owned);
    }

    [Fact]
    public async Task PreparationCannotWaitForTheSameModalToBecomeIdle()
    {
        await using var ui = await Create();
        var open = modal.OpenAsync(new Window<Circular>("Circular",
            () => new Circular { Modal = modal, Question = question }));
        host.Tick();
        Assert.Contains("Circular", Assert.Throws<InvalidOperationException>(() => open.GetResult()).Message);
        host.Tick();
        Assert.Single(loader.Loaded);
        Assert.Null(modal.Current);
        Assert.True(background.IsInteractive);
    }

    [Fact]
    public async Task OptionalModalFailureKeepsTheMaskAndWaitsForTheOtherWriter()
    {
        await using var ui = await Create();
        var native = new TaskCompletionSource<bool>();
        var bad = new Exception("failed");
        var request = modal.OpenAsync(settings, transition: Transitions.Group(
            enter: Transitions.Async(_ => native.Task),
            shared: Transitions.Async(_ => throw bad)));
        host.Tick();
        Backdrop mask;
        try
        {
            mask = Assert.Single(masks.Made);
            Assert.True(mask.Visible);
            Assert.Equal(1, Assert.Single(loader.Loaded).Raises);
            Assert.Equal(0, mask.Disposals);
            Assert.False(request.IsCompleted || background.IsInteractive || mask.Interactive);
        }
        finally
        {
            native.SetResult(true);
            host.Tick();
        }
        var opening = request.GetResult();
        Assert.Same(bad, Assert.Single(host.Errors));
        var view = opening.View;
        Assert.True(view.IsInteractive && mask.Interactive);
        Assert.False(background.IsInteractive);
        var close = modal.CloseAsync(opening);
        host.Tick();
        close.GetResult();
        Assert.True(background.IsInteractive);
        Assert.Equal(1, mask.Disposals);
        Assert.Equal(0, Assert.Single(loader.Loaded).Disposals);
        Assert.Null(modal.Current);
        Assert.True(view.IsCached);
        Assert.Same(view, Open());
    }
}
