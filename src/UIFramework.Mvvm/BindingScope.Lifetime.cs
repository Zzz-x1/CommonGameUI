namespace UIFramework.Mvvm;

internal sealed partial class BindingScope
{
    internal interface ILifetimeBinding
    {
        void Show();
        void Sleep();
        void Wake();
    }

    private bool _deferCommands;

    private bool InWindow()
    {
        for (var node = Node; node != null; node = node.Parent)
            if (node is WindowViewBase) return true;
        return false;
    }

    internal bool Hidden { get; private set; }
    internal bool Dormant { get; private set; }

    internal void InitializePresentation()
    {
        // Warm pages and their children can exist for many frames before a selection commits.
        Hidden = Node is TabView || Node.Parent is { } parent &&
            MvvmExtensions.Scopes.TryGetValue(parent, out var owner) && owner.Hidden;
    }

    internal void Present(bool dormant, ref Exception? first)
    {
        if (_dispose != null) return;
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
