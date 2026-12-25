namespace UIFramework;

/// <summary>Holds a shared resource. Creating an inactive instance is opt-in.</summary>
public sealed class UIResourceLease : IDisposable
{
    private readonly UIContext _context;
    private Action? _release;
    internal UIResourceLease(UIContext context, IUIResource resource, Action release)
    { _context = context; Resource = resource; _release = release; }
    internal IUIResource Resource { get; }
    /// <summary>Prepare one inactive engine instance without attaching a node or starting its lifecycle.</summary>
    public void PrewarmInstance()
    {
        try
        {
            _context.Host.VerifyAccess();
            _context.VerifyMutation();
            if (_release == null || _context.Root.State != NodeState.Ready)
                throw new ObjectDisposedException(nameof(UIResourceLease));
            if (Resource is not IPrewarmableUIResource resource)
                throw new NotSupportedException($"Resource {Resource.GetType().FullName} does not support instance prewarming.");
            resource.PrewarmInstance();
        }
        catch (Exception ex)
        {
            _context.Report(ex, "Prewarm UI instance");
            throw;
        }
    }

    public void Dispose()
    {
        try
        {
            _context.Host.VerifyAccess(); _context.VerifyMutation();
            var release = _release; _release = null; release?.Invoke();
        }
        catch (Exception ex) { _context.Report(ex, "Release UI resource"); throw; }
    }
}
