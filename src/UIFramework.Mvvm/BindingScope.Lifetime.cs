namespace UIFramework.Mvvm;

internal sealed partial class BindingScope : IPagePresentation
{
    internal interface ILifetimeBinding
    {
        void Show();
        void Sleep();
        void Wake();
    }

    private bool _deferCommands;
    private WindowViewBase? _candidate;
    private bool _wasHidden;

    private bool InWindow()
    {
        for (var node = Node; node != null; node = node.Parent)
            if (node is WindowViewBase) return true;
        return false;
    }

    internal WindowViewBase? Candidate => _candidate ?? ListRow?.ParentScope.Candidate;
    internal bool Previewing
    {
        get => field || ListRow?.ParentScope.Previewing == true;
        private set;
    }
    internal bool Hidden { get; private set; }
    internal bool Dormant { get; private set; }

    internal void InitializePresentation()
    {
        // Keep tab bindings hidden while the selected subtree prepares.
        Hidden = Node is TabView || Node.Parent is { } parent &&
            MvvmExtensions.Scopes.TryGetValue(parent, out var owner) && owner.Hidden;
    }

    void IPagePresentation.Prepare(WindowViewBase? candidate)
    {
        _candidate = candidate;
        Previewing = true;
        _wasHidden = Hidden && !Dormant;
        PrepareBindings();
    }

    private void PrepareBindings()
    {
        bool waking = Dormant;
        Hidden = Dormant = false;
        foreach (var binding in _bindings.ToArray())
        {
            if (binding is TypedConnection typed) typed.PreparePresentation(waking);
            else if (binding is ILifetimeBinding connection)
            {
                if (waking) connection.Wake();
                else connection.Show();
            }
        }
    }

    public void RefreshPending()
    {
        foreach (var binding in _bindings.ToArray())
        {
            if (binding is not PropertyConnection { Disposed: false } connection) continue;
            if (connection.List is { } list)
                list.Visit(static (row, _) => MvvmExtensions.Scope(row.Node).RefreshPending());
            else if (connection.Pending >= 0) connection.RefreshNow();
        }
    }

    void IPagePresentation.Measure(WindowRequest request)
    {
        foreach (var binding in _bindings.ToArray())
            if (binding is TypedConnection { List: { } list } && list.PrepareVisible() is { } ready)
                request.WaitForRows(ready);
    }

    void IPagePresentation.Finish(bool published)
    {
        bool discard = !_wasHidden || _candidate != null;
        _candidate = null;
        Previewing = false;
        if (published || _dispose != null) return;
        // A canceled return keeps the hidden page and its rows subscribed.
        // Opening with new arguments must also drop the candidate's owners.
        Node.NotifyPresentation(dormant: discard, subtree: true);
        if (discard && _wasHidden) Node.NotifyPresentation(subtree: true);
    }

    internal void PrepareRow()
    {
        if (Dormant || Hidden) PrepareBindings();
    }

    internal void Present(bool dormant, ref Exception? first)
    {
        if (_dispose != null) return;
        if (ListRow is { IsSerialized: true, HasItem: false }) dormant = true;
        bool hidden = dormant || !Node.CommittedVisible;
        if (Dormant == dormant && Hidden == hidden) return;
        bool waking = Dormant && !dormant;
        Dormant = dormant;
        Hidden = hidden;
        if (!waking && hidden && !dormant) return;

        // A target can release itself or a sibling during reconnect.
        foreach (var binding in _bindings.ToArray())
        {
            if (binding is not ILifetimeBinding connection) continue;
            try
            {
                if (dormant) connection.Sleep();
                else if (waking) connection.Wake();
                else connection.Show();
            }
            catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        }
    }
}
