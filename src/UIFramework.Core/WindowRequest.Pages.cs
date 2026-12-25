namespace UIFramework;

internal sealed partial class WindowRequest
{
    private readonly EmbeddedTabs.Page? _page;
    private readonly WindowRef? _parent;
    private List<EmbeddedTabs.Page>? _pages;
    private int _prepared;
    internal readonly bool Warm;
    internal bool Demanded, Revoked, BudgetPaused;

    internal WindowRequest(EmbeddedTabs group, EmbeddedTabs.Page? page, bool warm)
    {
        Owner = group;
        _page = page;
        Warm = warm;
        _parent = group.ParentView.Window.Self;
    }

    private bool AdvanceTab(EmbeddedTabs group, CancellationToken token)
    {
        if (_page == null)
        {
            Reason = LifecycleReason.Hide;
            return true;
        }
        if (!Warm && _page.Warming is { } warm)
        {
            warm.Demanded = true;
            var pending = _page.Result!;
            pending.OnCompleted(() =>
            {
                if (_ended) return;
                try { pending.GetResult(); }
                catch (Exception error) { _failure = error; }
                _wake.Complete(_failure);
            });
            return false;
        }
        if (_page.View?.Opened != true)
        {
            _pages ??= new() { _page };
            if (!FinishPreparation(token)) return false;
        }
        if (!Warm)
        {
            Next = _page.View;
            Reason = _page == group.Selected ? LifecycleReason.Show : LifecycleReason.Switch;
        }
        return true;
    }

    private void IncludeChildren(PageView parent)
    {
        if (parent.Groups == null) return;
        foreach (var group in parent.Groups)
            (_pages ??= new()).Add(group.Initial);
    }

    // The list grows only along selected branches. A delayed attachment resumes
    // at the same page before OnOpen. Data application waits for all declarations.
    private bool FinishPreparation(CancellationToken token)
    {
        Check(token);
        var budget = Warm && !Demanded ? ((IUIFrameHost)Context.Host).Clock : null;
        BudgetPaused = false;
        while (_pages != null && _prepared < _pages.Count)
        {
            if (budget != null && !budget.HasTime())
            {
                BudgetPaused = true;
                return false;
            }
            var page = _pages[_prepared];
            try
            {
                if (page.View == null)
                {
                    var view = page.Create?.Invoke() ?? new TabView();
                    view.RootWindow = page.Group.ParentView.Window;
                    page.View = view;
                    Observe(view.AttachAsync(page.Group, page.Name, page.Display, LoadToken, initiallyVisible: false));
                    Check(token);
                }
                if (page.View.State == NodeState.Initializing) return false;
                if (page.View.State != NodeState.Ready) throw new ObjectDisposedException(page.Name);
                page.View.Preparing = this;
                try { page.View.Open(); }
                finally { page.View.Preparing = null; }
                IncludeChildren(page.View);
                _prepared++;
                Check(token);
            }
            finally { budget?.EndStep(); }
        }
        if (_pending != 0) return false;
        if (_apply != null)
        {
            foreach (var apply in _apply)
            {
                Check(token);
                apply();
            }
        }
        return true;
    }

    internal TabView? Selection(EmbeddedTabs group)
    {
        return group.Selected?.View ?? (_pages?.Contains(group.Initial) == true ? group.Initial.View : null);
    }

    private PageView? _exiting;

    internal bool IsExiting(PageView page)
    {
        if (_exiting == page || page.Window.Self.Dialog?.Expired == true) return true;
        // Covered modals remain visible during a multi-level return.
        return Owner is ModalContainerNode && Action == WindowAction.PopTo &&
            _exiting != null && page.Window.Self.Order > Opening!.Order;
    }

    private UIOperation? Revoke(PageView page)
    {
        _exiting ??= page;
        return Context.Kernel.CancelPages(page);
    }

    internal UIOperation? RevokeChildren()
    {
        if (Owner is EmbeddedTabs tabs)
            return !Warm && tabs.Selected != _page && tabs.Selected?.View is { } current ? Revoke(current) : null;
        if (Action is WindowAction.Show or WindowAction.Restore) return null;
        if (Owner is StackContainerNode or ModalContainerNode && Owner.Top is { } top)
        {
            if (Owner is ModalContainerNode && Action is WindowAction.Open or WindowAction.Expire) return null;
            if (Action == WindowAction.Close && Opening != top) return null;
            var target = Action == WindowAction.PopTo ? Opening : Action == WindowAction.Open ? _channel!.Current : null;
            if (Action == WindowAction.Open && target == null)
            {
                return Revoke(top.Instance!);
            }
            if (Action == WindowAction.Open && _withArgs) return null;
            if (target != null && !Owner.Openings.Contains(target)) return null;
            UIOperation? pending = null;
            for (int i = Owner.Openings.Count - 1; i >= 0 && Owner.Openings[i] != target; i--)
            {
                pending = Revoke(Owner.Openings[i].Instance!) ?? pending;
                if (target == null) break;
            }
            return pending;
        }
        if (Action is WindowAction.Close or WindowAction.Hide && View != null) return Revoke(View);
        return null;
    }

    internal bool Uses(UINode node)
    {
        if (View == node || Owner == node || _source == node || Next == node || _page?.View == node) return true;
        if (_removed != null)
        {
            foreach (var entry in _removed)
                if (entry.Instance == node) return true;
        }
        if (_pages != null)
        {
            foreach (var page in _pages)
                if (page.View == node) return true;
        }
        return false;
    }

    internal bool BelongsTo(PageView parent)
    {
        if (_parent == null) return false;
        if (parent is WindowViewBase) return _parent.Instance == parent;
        for (UINode? node = Owner; node != null; node = node.Parent)
            if (node == parent) return true;
        return false;
    }
}
