using Xunit;

namespace UIFramework.Tests;

public sealed class MatchStartTests
{
    private sealed class Screen : WindowView
    {
        internal int Closes;

        protected override void OnClose()
        {
            Closes++;
        }
    }

    private sealed class Battle : WindowView
    {
        internal readonly TaskCompletionSource<bool> Initialized = new();
        internal bool Ready;

        protected override void OnOpen()
        {
            Prepare(_ => Initialized.Task, ready => Ready = ready);
        }
    }

    private sealed class SceneAssets : IUIResourceLoader
    {
        internal readonly TestHost Ready = new();
        internal readonly TaskCompletionSource<IUIResource> Inventory = new();
        internal readonly IOException MissingBattle = new("Battle asset unavailable.");
        internal CancellationToken InventoryToken;
        internal int Attempts;

        public Task<IUIResource> LoadAsync(string resource, CancellationToken token)
        {
            if (resource == "Inventory")
            {
                InventoryToken = token;
                return Inventory.Task;
            }
            if (resource == "Battle" && ++Attempts == 1)
                return Task.FromException<IUIResource>(MissingBattle);
            return Ready.LoadAsync(resource, token);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PersistentLoadingOwnsInputThroughBattleFailureAndRetry(bool changeScene)
    {
        var host = new ManualHost();
        var assets = new SceneAssets();
        await using var ui = new UIContext(host, assets, host);
        var screens = new PanelContainerNode();
        await screens.AttachAsync(ui.Root, "Screens", new MemoryElement());
        var overlays = new ModalContainerNode();
        await overlays.AttachAsync(ui.Root, "Persistent", new MemoryElement());
        var room = screens.OpenAsync(new Window<Screen>("Room", windowMode: WindowInstanceMode.Multiple));
        var inventory = screens.OpenAsync(new Window<Screen>("Inventory", windowMode: WindowInstanceMode.Multiple));
        host.Tick();
        var roomView = room.GetResult().View;
        Assert.True(roomView.IsInteractive);
        Assert.False(inventory.IsCompleted);
        var opening = overlays.OpenAsync(new Window<Screen>("Loading"));
        host.Tick();
        var loading = opening.GetResult();
        var overlay = loading.View;

        void AssertLoading()
        {
            Assert.Same(overlay, ui.InputOwner);
            Assert.True(overlay.IsVisible && overlay.IsInteractive);
            Assert.True(Assert.IsType<MemoryElement>(overlay.Element).Interactive);
            Assert.Equal(0, overlay.Closes);
        }

        AssertLoading();
        var close = screens.CloseAllAsync();
        host.Tick();
        Assert.ThrowsAny<OperationCanceledException>(() => inventory.GetResult());
        Assert.True(assets.InventoryToken.IsCancellationRequested);
        AssertLoading();
        host.Tick();
        close.GetResult();
        Assert.Equal(1, roomView.Closes);
        Assert.Empty(screens.Children);
        AssertLoading();
        if (changeScene)
        {
            var destroy = screens.DestroyAsync();
            Assert.Equal(NodeState.Ready, screens.State);
            host.Tick();
            destroy.GetResult();
            Assert.Equal(NodeState.Disposed, screens.State);
            AssertLoading();
            screens = new PanelContainerNode();
            await screens.AttachAsync(ui.Root, "BattleScene", new MemoryElement());
        }

        var battle = new Battle();
        var definition = new Window<Battle>("Battle", () => battle);
        var first = screens.OpenAsync(definition);
        host.Tick();
        Assert.Same(assets.MissingBattle, Assert.Throws<IOException>(() => first.GetResult()));
        Assert.Empty(screens.Children);
        AssertLoading();

        var retry = screens.OpenAsync(definition);
        host.Tick();
        Assert.False(retry.IsCompleted);
        AssertLoading();
        var late = new MemoryResource(assets.Ready);
        assets.Inventory.SetResult(late);
        host.Tick();
        Assert.Equal(1, late.Disposals);
        Assert.Same(battle, Assert.Single(screens.Children));
        Assert.False(retry.IsCompleted);
        AssertLoading();

        battle.Initialized.SetResult(true);
        host.Tick();
        Assert.Same(battle, retry.GetResult().View);
        Assert.True(battle.Ready && battle.IsVisible);
        Assert.False(battle.IsInteractive);
        AssertLoading();
        var finish = loading.CloseAsync();
        host.Tick();
        finish.GetResult();
        Assert.Null(ui.InputOwner);
        Assert.Equal(1, overlay.Closes);
        Assert.True(battle.IsInteractive);
        Assert.Same(battle, Assert.Single(screens.Children));
        Assert.Equal(2, assets.Attempts);
        Assert.Equal(1, late.Disposals);
    }
}
