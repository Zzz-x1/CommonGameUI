using EngineMvvm = global::UIFramework.Mvvm.Godot;
using EngineUI = global::UIFramework.Godot;
using Godot;
using UIFramework.Godot;
namespace UIFramework.Mvvm.Godot;

public sealed class BindingPreview : IAsyncDisposable
{
    private sealed class Configuration : IViewBindingConfiguration
    {
        public IReadOnlyList<ViewModelSource> Sources { get; set; } = Array.Empty<ViewModelSource>();
        public void Apply(UINode node)
        {
        }
    }

    private readonly UIContext _ui;
    private readonly MvvmRuntime _runtime = new();
    private readonly List<(IBindingTarget Target, object? Value)> _values = new();
    private readonly List<Action> _restoreLists = new();
    private Task? _dispose;

    public BindingPreview(MvvmBindings view)
    {
        _ui = EngineUI.UI.Create(view);
        _ui.ConfigureMvvm(_runtime, node => node.Name == "Preview"
            ? new Configuration { Sources = CloneSources(view.Sources) } : null, new EngineMvvm.ViewModelAssets());
        try
        {
            var node = new UINode(); var attached = node.AttachAsync(_ui.Root, "Preview", initiallyVisible: true); if (!attached.IsCompleted) throw new InvalidOperationException("Preview initialization must be immediate."); attached.GetAwaiter().GetResult();
            ViewBindingPlans.Apply(node, view, preview: true,
                captureProperty: target => _values.Add((target, target.Read())),
                captureCollection: target => CaptureList((ListView)target));
            _runtime.FlushBindings();
        }
        catch { EditorMvvmTasks.Observe(DisposeAsync().AsTask()); throw; }
    }
    private static IReadOnlyList<ViewModelSource> CloneSources(IReadOnlyList<ViewModelSource> sources)
    {
        return sources.Select(s => new ViewModelSource
        {
            Name = s.Name, Type = s.Type, Creation = ViewModelCreation.CreateInstance, Template = s.Template
        }).ToArray();
    }

    private void CaptureList(ListView list)
    {
        var content = list.Content;
        var size = content.CustomMinimumSize;
        var bar = list.Horizontal ? (ScrollBar)list.GetHScrollBar() : list.GetVScrollBar();
        var max = bar.MaxValue;
        var page = bar.Page;
        var offset = bar.Value;
        _restoreLists.Add(() =>
        {
            if (!GodotObject.IsInstanceValid(content) || !GodotObject.IsInstanceValid(bar)) return;
            content.CustomMinimumSize = size;
            bar.MaxValue = max;
            bar.Page = page;
            bar.Value = offset;
        });
    }

    public ValueTask DisposeAsync() { _dispose ??= Close(); return new ValueTask(_dispose); }
    private async Task Close()
    {
        Exception? first = null;
        try { await _ui.DisposeAsync(); } catch (Exception e) { first = e; }
        foreach (var value in _values.AsEnumerable().Reverse()) try { value.Target.Write(value.Value); } catch (Exception e) { Failure(ref first, e); }
        foreach (var restore in _restoreLists.AsEnumerable().Reverse())
            try { restore(); } catch (Exception e) { Failure(ref first, e); }
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }
    private static void Failure(ref Exception? first, Exception error)
    { if (first == null) first = error; else { if (first.Data[UIFailure.SecondaryExceptionsKey] is not List<Exception> errors) first.Data[UIFailure.SecondaryExceptionsKey] = errors = new(); errors.Add(error); } }
}
internal static class EditorMvvmTasks
{
    private static readonly List<Task> Tasks = new();
    private static bool _attached;
    internal static void Observe(Task task)
    {
        Tasks.Add(task);
        if (_attached) return; _attached = true;
        ((SceneTree)Engine.GetMainLoop()).ProcessFrame += () => { foreach (var pending in Tasks.ToArray()) if (pending.IsCompleted) { Tasks.Remove(pending); pending.GetAwaiter().GetResult(); } };
    }
}
