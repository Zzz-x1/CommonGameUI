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
            BindClick("Close", () => Self.CloseAsync());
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

    private sealed class EquipmentView : TabView
    {
        internal int Sorts, Opens, Closes;

        protected override void OnCreate()
        {
            BindClick("Sort", () => Sorts++);
        }

        protected override void OnOpen()
        {
            Opens++;
        }

        protected override void OnClose()
        {
            Closes++;
        }
    }

    [UIFramework.Window("res://Inventory.tscn", CacheMode = NodeCacheMode.KeepAlive)]
    internal sealed class InventoryView : WindowView
    {
        internal EmbeddedTabs Tabs = null!;
        internal UIOperation Switch = null!;

        protected override void OnCreate()
        {
            Tabs = BindTabs("Body", initial: "Equipment");
            Tabs.BindView<EquipmentView>("Equipment");
            BindClick("MaterialsButton", SelectMaterials);
        }

        private UIOperation SelectMaterials()
        {
            Switch = Tabs.SwitchAsync("Materials");
            return Switch;
        }
    }

    [UIFramework.Window("res://Item.tscn", WindowMode = WindowInstanceMode.Multiple)]
    internal sealed class ComparisonView : WindowView<int>
    {
        protected override void OnCreate()
        {
            BindClick("Close", () => Self.CloseAsync());
        }

        protected override void OnSetArgs(int value)
        {
            this.GetControl<Label>("Label").Text = value.ToString();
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
            GD.Print("PASS typed Panel, Stack, embedded Tabs, buttons, cache, destruction, shutdown, Modal, InputGroup, queued dialog, grouped AnimationPlayer");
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
        await RunInventory();
        await RunDialogs();
        await RunTransitions();
        var loader = new TrackedLoader();
        var ui = UI.Create(this, loader, this);
        var host = (UIHost)ui.Host;
        loader.Backend = new UIResourceLoader(host);
        var windows = await ui.Root.CreateContainerAsync<PanelContainerNode>("Windows");
        var view = new ItemView();
        var item = new Window<ItemView, int>("res://Item.tscn", () => view);
        var open = windows.OpenAsync(item, 1001);
        Check(loader.Loads == 0 && !open.IsCompleted, "Open loaded before the frame");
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
        var close = view.GetControl<Button>("Close");
        var mouse = close.MouseFilter;
        using var cancel = new CancellationTokenSource();
        var stop = new TaskCompletionSource<bool>();
        bool playing = false;
        ui.DefaultTransition = UIFramework.Transitions.Async(_ =>
        {
            playing = true;
            return stop.Task;
        });
        var closing = reference.CloseAsync(cancel.Token);
        Check(!playing && !closing.IsCompleted && view.IsInteractive && close.MouseFilter == mouse, "Close changed input before scheduling");
        while (!playing && !closing.IsCompleted)
            await host.NextFrameAsync();
        Check(playing, "A typed close must inherit the context's default transition");
        Check(!view.IsInteractive && close.MouseFilter == MouseFilterEnum.Ignore, "Closing lost input protection");
        cancel.Cancel();
        stop.SetResult(true);
        try
        {
            await closing;
            throw new InvalidOperationException("Canceled close committed");
        }
        catch (OperationCanceledException)
        {
            Check(reference.View == view && view.Closed == 0 && loader.Releases == 0, "Canceled close lost its opening");
            Check(view.IsInteractive && close.MouseFilter == mouse, "Canceled close did not restore input");
        }
        ui.DefaultTransition = UIFramework.Transitions.None;
        close.EmitSignal(BaseButton.SignalName.Pressed);
        Check(view.IsInteractive && close.MouseFilter == MouseFilterEnum.Ignore, "Click binding must initially protect just the button");
        await reference.CloseAsync();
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

    private async Task RunInventory()
    {
        var loader = new TrackedLoader();
        await using var ui = UI.Create(this, loader, this);
        loader.Backend = new UIResourceLoader((UIHost)ui.Host);
        var pages = await ui.Root.CreateContainerAsync<StackContainerNode>("Pages");
        var cards = await ui.Root.CreateContainerAsync<PanelContainerNode>("Cards");
        var bag = Views.Inventory;
        var item = Views.Comparison;
        var opening = await pages.PushAsync(bag);
        var view = opening.View;
        var root = view.GetRoot();
        var equipment = (EquipmentView)view.Tabs.GetChild("Equipment");
        Check(equipment.GetRoot() == root.GetNode<Control>("Body/Equipment"), "Embedded display cloned");
        Check(!view.IsNested && view.Tabs.IsNested && equipment.IsNested, "Embedded ownership");
        var materials = root.GetNode<Control>("Body/Materials");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(view.Tabs.Children.Count == 1 && !materials.Visible, "Unselected page created or visible");
        equipment.GetControl<Button>("Sort").EmitSignal(BaseButton.SignalName.Pressed);
        Check(equipment.Sorts == 1, "Missing child binding");
        var button = view.GetControl<Button>("MaterialsButton");
        button.EmitSignal(BaseButton.SignalName.Pressed);
        Check(button.MouseFilter == MouseFilterEnum.Ignore, "Button was not protected");
        await view.Switch;
        var selected = view.Tabs.GetChild("Materials");
        Check(selected.GetRoot() == materials, "Lazy page cloned");
        Check(button.MouseFilter != MouseFilterEnum.Ignore && materials.IsVisibleInTree(), "Switch did not restore the button");
        Check(!equipment.GetRoot().IsVisibleInTree(), "Equipment still visible");
        await pages.PushAsync(item, 1001);
        Check(!root.IsVisibleInTree(), "Covered window visible");
        await pages.PopToAsync(opening);
        Check(view.Tabs.CurrentName == "Materials" && materials.IsVisibleInTree(), "Return lost selection");
        var a = cards.OpenAsync(item, 1001);
        var b = cards.OpenAsync(item, 1002);
        var left = await a;
        var right = await b;
        Check(left.View.GetRoot().GetIndex() < right.View.GetRoot().GetIndex(), "Card order");
        Check(right.View.GetControl<Label>("Label").Text == "1002", "Card parameters");
        await left.HideAsync();
        Check(!left.View.GetRoot().IsVisibleInTree() && right.View.IsInteractive, "Isolated input");
        await left.ShowAsync();
        right.View.GetControl<Button>("Close").EmitSignal(BaseButton.SignalName.Pressed);
        Check(right.View.IsInteractive, "Targeted close protected the window before scheduling");
        var closeRight = right.CloseAsync();
        Check(!closeRight.IsCompleted && right.View.IsInteractive, "Repeated close changed input before scheduling");
        await left.CloseAsync();
        await closeRight;
        await pages.PopAsync();
        Check(equipment.Closes == 1, "Page close count");
        Check(pages.Children.Count == 0 && root.GetParent().Name == "CacheRoot", "Cache retained the old parent");
        Check(!root.IsVisibleInTree() && !equipment.IsInteractive, "Cached window left active");
        await pages.DestroyAsync();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        pages = await ui.Root.CreateContainerAsync<StackContainerNode>("NewPages");
        var again = await pages.PushAsync(bag);
        Check(again != opening && again.View.Parent == pages && root.GetParent() == pages.GetRoot(), "Cache mount not refreshed");
        Check(again.View.Tabs.GetChild("Materials") == selected && !materials.Visible, "Cached page replaced or visible");
        Check(root == again.View.GetRoot() && equipment.Opens == 2, "Cached page lifetime");
        await pages.PopAsync();
        await ui.ClearCacheAsync<InventoryView>();
        Check(loader.Releases == 4 && _errors.Count == 0 && equipment.State == NodeState.Disposed, "Inventory cleanup");

        var instance = ResourceLoader.Load<PackedScene>("res://Inventory.tscn").Instantiate<Control>();
        AddChild(instance);
        var original = instance.GetNode<Control>("Body/Equipment");
        var owner = new UIFramework.UINode();
        var card = new UIFramework.UINode();
        await owner.AttachToAsync(ui.Root, "Room", instance);
        await card.AttachToAsync(owner, "Equipment", original);
        Check(card.IsNested, "Borrowed scene child marked independent");
        await owner.DestroyAsync();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(card.State == NodeState.Disposed && GodotObject.IsInstanceValid(original) &&
            original == instance.GetNode<Control>("Body/Equipment"), "Owner release destroyed a borrowed child");
        instance.QueueFree();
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
