using System.Collections.Concurrent;
using UIFramework;

// Engine-free checks for the Manual's container/resource scenarios.
int checks = 0;
void Check(bool condition)
{
    if (!condition) throw new InvalidOperationException("Documentation scenario failed.");
    checks++;
}

var host = new MemoryHost();
SynchronizationContext.SetSynchronizationContext(host);
await using var ui = new UIContext(host, new MemoryLoader());

// Resources are ready and animations are off, so each request takes one frame.
// In a game the engine advances the clock once per frame while callers await.
T OnFrame<T>(T request) where T : Task
{
    host.Tick();
    if (!request.IsCompleted) throw new InvalidOperationException("Expected an in-memory request to finish in one frame.");
    return request;
}

ui.Register(() => new LobbyView(), "lobby");
ui.Register(() => new InventoryView(), "inventory");
ui.Register(() => new ItemDetailsView(), "details");
ui.Register(() => new CompareView(), "compare", windowMode: WindowInstanceMode.Multiple);
ui.Register(() => new ConfirmView(), "confirm");

var pages = new StackContainerNode();
var windows = new PanelContainerNode();
var tabs = new TabContainerNode();
var modals = new ModalContainerNode();
await pages.AttachAsync(ui.Root, "Pages", new MemoryElement());
await windows.AttachAsync(ui.Root, "Windows", new MemoryElement());
await tabs.AttachAsync(ui.Root, "Tabs", new MemoryElement());
await modals.AttachAsync(ui.Root, "Dialogs", new MemoryElement());
Check(ui.Root.GetChild("Pages") == pages);

var prepared = await ui.PreloadAsync<InventoryView>();
var opening = windows.OpenAsync<InventoryView>();
Check(!opening.IsCompleted);
var inventory = await OnFrame(opening);
prepared.Dispose();
await OnFrame(inventory.HideAsync().AsTask());
Check(!inventory.IsVisible && inventory.State == NodeState.Ready);
Check(await OnFrame(windows.OpenAsync<InventoryView>()) == inventory);
await OnFrame(inventory.HideAsync().AsTask());
await OnFrame(inventory.ShowAsync().AsTask());
Check(windows.TryGet<InventoryView>(out var existing) && existing == inventory);
await OnFrame(inventory.CloseAsync().AsTask());
Check(inventory.State == NodeState.Disposed);

var left = await OnFrame(windows.OpenAsync<CompareView>(new ItemArgs("sword")));
var right = await OnFrame(windows.OpenAsync<CompareView>(new ItemArgs("shield")));
Check(left != right && left.Parameters.ItemId == "sword");
await OnFrame(left.CloseAsync().AsTask());
await OnFrame(right.CloseAsync().AsTask());

var lobby = await OnFrame(pages.PushAsync<LobbyView>());
var backpack = await OnFrame(pages.PushAsync<InventoryView>());
var details = await OnFrame(pages.PushAsync<ItemDetailsView>(new ItemArgs("sword")));
Check(!backpack.IsVisible && details.Parameters.ItemId == "sword");
await OnFrame(pages.PopAsync(playAnimation: true));
Check(pages.Current == backpack && details.State == NodeState.Disposed);
await OnFrame(pages.PushAsync<ItemDetailsView>(new ItemArgs("shield")));
await OnFrame(pages.PopToAsync(lobby));
Check(pages.Current == lobby && pages.History.Count == 1 && backpack.State == NodeState.Disposed);

await tabs.BindAsync("Audio", new UINode(), new MemoryElement());
await tabs.BindAsync("Graphics", new UINode(), new MemoryElement());
await OnFrame(tabs.SwitchAsync("Audio", playAnimation: false));
var audio = tabs.Current;
await OnFrame(tabs.SwitchAsync("Graphics"));
await OnFrame(tabs.HideAsync());
Check(tabs.Current == null && tabs.Items.Count == 2);
await OnFrame(tabs.SwitchAsync("Audio"));
Check(tabs.Current == audio);

var settings = await OnFrame(modals.OpenAsync<InventoryView>());
var graphics = await OnFrame(modals.OpenAsync<ItemDetailsView>(new ItemArgs("quality")));
await OnFrame(graphics.CloseAsync().AsTask());
Check(modals.Current == settings && settings.IsInteractive);

var answer = modals.ShowDialogAsync<ConfirmView, bool>();
Check(!answer.IsCompleted && modals.Current == settings);
host.Tick();
var confirm = (ConfirmView)modals.Current!;
confirm.Complete(false);
Check(!answer.IsCompleted);
Check(!await OnFrame(answer) && confirm.State == NodeState.Disposed && modals.Current == settings);
await OnFrame(modals.OpenAsync<ItemDetailsView>(new ItemArgs("purchase")));
await OnFrame(modals.OpenAsync<CompareView>(new ItemArgs("ring")));
await OnFrame(modals.CloseToAsync(settings));
Check(modals.Current == settings);

pages.DefaultTransition = Transitions.None;
await OnFrame(pages.PushAsync<InventoryView>());
await OnFrame(pages.PopAsync(playAnimation: false));

await ui.DisposeAsync();
Check(ui.Root.State == NodeState.Disposed);
Console.WriteLine($"CORE DOCUMENTATION CHECKS PASSED: {checks}");

public sealed class LobbyView : UINode { }
public sealed class InventoryView : UINode { }
public sealed record ItemArgs(string ItemId);
public sealed class ItemDetailsView : UINode<ItemArgs> { }
public sealed class CompareView : UINode<ItemArgs> { }
public sealed class ConfirmView : DialogNode<bool> { }
sealed class MemoryHost : SynchronizationContext, IUIHost, IUIFrameHost
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly ConcurrentQueue<Action> _signals = new();
    public UIFrameClock Clock { get; } = new();

    public void VerifyAccess()
    {
        if (_thread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("UI access requires the host thread.");
    }

    public override void Post(SendOrPostCallback callback, object? state)
    {
        _signals.Enqueue(() => callback(state));
    }

    public void Observe(Task task, Action completed)
    {
        task.GetAwaiter().OnCompleted(completed);
    }

    public CancellationTokenRegistration RegisterCancellation(CancellationToken token, Action wake)
    {
        return token.Register(() => _signals.Enqueue(wake));
    }

    public void Tick()
    {
        VerifyAccess();
        while (_signals.TryDequeue(out var signal))
            signal();
        Clock.Advance(0);
    }

    public object? CaptureFocus() => null;
    public bool ContainsFocus(IUIElement scope, object target) => false;
    public bool TryFocus(IUIElement? scope, object? target) => false;
    public void ClearFocus() { }
}
sealed class MemoryLoader : IUIResourceLoader
{
    public Task<IUIResource> LoadAsync(string resource, CancellationToken cancellationToken)
    { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult<IUIResource>(new MemoryResource()); }
}
sealed class MemoryResource : IUIResource
{
    public IUIElement Instantiate(IUIElement? mount) => new MemoryElement();
    public void Dispose() { }
}
sealed class MemoryElement : IUIElement
{
    public void SetVisible(bool visible) { }
    public void SetInteractive(bool interactive) { }
    public void BringToFront() { }
    public object CaptureOrder() => 0;
    public void RestoreOrder(object order) { }
    public ValueTask DisposeAsync() => default;
}
