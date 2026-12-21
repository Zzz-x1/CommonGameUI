using Godot;
using UIFramework;
using UIFramework.Godot;
using UIFramework.Tests;

public partial class Main : Control, IUILog
{
    private sealed class ItemView : WindowView<int>
    {
        internal readonly TaskCompletionSource<string> Data = new();
        internal Label? Label;
        internal int Applied, Closed;

        protected override void OnCreate()
        {
            Label = this.GetControl<Label>("Label");
            BindClick("Close", CloseSelfAsync);
        }

        protected override void OnSetArgs(int args)
        {
            Prepare(ct => Data.Task, name =>
            {
                Applied++;
                Label!.Text = $"{args} {name}";
            });
        }

        protected override void OnClose()
        {
            Closed++;
        }
    }

    private Task? _test;
    private readonly List<Exception> _errors = new();

    public override void _Ready()
    {
        _test = Run();
    }

    public override void _Process(double delta)
    {
        if (_test is not { IsCompleted: true }) return;
        SetProcess(false);
        try
        {
            _test.GetAwaiter().GetResult();
            GD.Print("PASS typed Panel, prepared visibility, button, destruction, shutdown");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private async Task Run()
    {
        var loader = new TrackedLoader();
        var ui = UI.Create(this, loader, this);
        var host = (UIHost)ui.Host;
        loader.Backend = new UIResourceLoader(host);
        var windows = await ui.Root.CreateContainerAsync<PanelContainerNode>("Windows");
        var view = new ItemView();
        var item = new Window<ItemView, int>("res://Item.tscn", () => view);
        var open = windows.OpenAsync(item, 1001);
        while (view.Label == null && !open.IsCompleted)
            await host.NextFrameAsync();
        if (open.IsCompleted) open.GetResult();
        Check(!view.Label!.IsVisibleInTree(), "Visible before data");
        view.Data.SetResult("Shield");
        while (!open.IsCompleted)
        {
            Check(!view.Label.IsVisibleInTree() || view.Label.Text == "1001 Shield", "Stale first display");
            await host.NextFrameAsync();
        }
        var reference = await open;
        Check(reference.View == view && view.Label.IsVisibleInTree() && view.Label.Text == "1001 Shield", "Missing detail");
        var update = await windows.OpenAsync(item, 1002);
        Check(reference == update && view.Label.Text == "1002 Shield", "In-place update lost identity or data");
        Check(view.Closed == 0 && view.IsInteractive, "Update closed or locked the window");
        view.GetControl<Button>("Close").EmitSignal(BaseButton.SignalName.Pressed);
        Check(!view.IsInteractive, "Close button did not protect input before external close");
        await windows.CloseAsync(reference);
        Check(view.Closed == 1 && loader.Releases == 1, "Close did not release once");

        view = new ItemView();
        var removed = windows.OpenAsync(item, 1002);
        while (view.Label == null && !removed.IsCompleted)
            await host.NextFrameAsync();
        if (removed.IsCompleted) removed.GetResult();
        view.GetRoot().QueueFree();
        try
        {
            await removed;
            throw new InvalidOperationException("Destroyed page entered");
        }
        catch (ObjectDisposedException error)
        {
            Check(_errors.Count == 1 && _errors[0] == error, "Unexpected destruction errors");
            _errors.Clear();
        }
        view.Data.SetResult("Late");
        await host.NextFrameAsync();
        await host.NextFrameAsync();
        Check(view.Applied == 0 && view.Closed == 0 && loader.Releases == 2, "Late write or duplicate cleanup");

        view = new ItemView();
        var pending = windows.OpenAsync(item, 1003);
        while (view.Label == null && !pending.IsCompleted)
            await host.NextFrameAsync();
        var stopped = ui.DisposeAsync();
        Check(stopped.IsCompletedSuccessfully && pending.IsCompleted, "Shutdown needed another frame");
        await stopped;
        Check(loader.Releases == 3 && _errors.Count == 0, "Shutdown cleanup");
        try
        {
            await pending;
            throw new InvalidOperationException("Uncommitted page entered during shutdown");
        }
        catch (ObjectDisposedException)
        {
            view.Data.SetResult("After disposal");
        }
    }

    void IUILog.Error(string message)
    {
        throw new InvalidOperationException(message);
    }

    void IUILog.Exception(Exception exception, string context)
    {
        _errors.Add(exception);
    }
}
