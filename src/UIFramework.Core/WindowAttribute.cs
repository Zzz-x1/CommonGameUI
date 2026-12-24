namespace UIFramework;

/// <summary>Generate a typed definition in the view's namespace with the optional window generator.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class WindowAttribute : Attribute
{
    public WindowAttribute(string resource)
    {
        Resource = resource;
    }

    public string Resource { get; }
    public WindowInstanceMode WindowMode { get; set; } = WindowInstanceMode.Single;
    public NodeCacheMode CacheMode { get; set; } = NodeCacheMode.None;
}
