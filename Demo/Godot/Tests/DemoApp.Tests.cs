using Transitions = global::UIFramework.Transitions;
using UINode = global::UIFramework.UINode;
using EngineUI = global::UIFramework.Godot;
using Godot;
using UIFramework;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Godot;
using UIFramework.Godot;

namespace HierarchyDemo;
public partial class DemoApp
{
    private sealed class AnimatedCatalog : WindowView<ClientInventoryVm>
    {
        internal Task<int>? Pending;

        protected override void OnCreate()
        {
            this.GetBinder().Items(this.GetControl<ListView>("Pages/装备"), this.ArgsSource().Equipment,
                static item => item.Id, ClientPage.SetupCard);
        }

        protected override void OnSetArgs(ClientInventoryVm args)
        {
            if (Pending != null) Prepare(_ => Pending, _ => { });
        }
    }

    private static void Check(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException("Client test: " + description);
    }

    private static void Throws<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }

        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    private async Task WaitForUIFrameAsync()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree().CreateTimer(0), SceneTreeTimer.SignalName.Timeout);
    }

    private async Task<Button> FirstCardAsync(InventoryView inventory, string tab = "装备")
    {
        // A cached window reconnects its lists at the next pre-draw boundary.
        await WaitForUIFrameAsync();
        var list = inventory.GetControl<ListView>("Pages/" + tab);
        Button? first = null;
        list.ForEachVisibleItem((row, _) => first ??= (Button)row.GetRoot());
        return first ?? throw new InvalidOperationException($"No ready card in {tab}.");
    }

    private async Task VerifyAnimatedCatalogAsync(Action<bool, string> pass)
    {
        await using var ui = new UIContext(_ui.Host, _ui.Loader);
        var panels = await ui.Root.CreateContainerAsync<PanelContainerNode>("AnimatedCatalog");
        var definition = new Window<AnimatedCatalog, ClientInventoryVm>("res://Scenes/Client/Inventory.tscn",
            cacheMode: NodeCacheMode.KeepAlive);
        int clicks = 0;
        Task Select()
        {
            clicks++;
            return Task.CompletedTask;
        }

        int samples = 0;
        string? sampledText = null;
        bool visible = false, locked = false;
        IUITransition Enter(int id)
        {
            return Transitions.Async(context =>
            {
                var view = (AnimatedCatalog)context.Node;
                var list = view.GetControl<ListView>("Pages/装备");
                if (!list.TryGetItemView(id, out var row))
                    return Task.CompletedTask;
                var title = row.GetControl<Label>("Title");
                var card = (Button)row.GetRoot();
                sampledText = title.Text;
                visible = title.IsVisibleInTree() && title.Size.X > 0;
                locked = !view.IsInteractive && card.MouseFilter == MouseFilterEnum.Ignore && card.FocusMode == FocusModeEnum.None;
                card.EmitSignal(BaseButton.SignalName.Pressed);
                samples++;
                return Task.CompletedTask;
            });
        }

        void CheckSample(int count, string expected)
        {
            Check(samples == count, "entry sampled the expected card");
            pass(visible && sampledText == expected, $"first animation sample shows {expected} in the native list");
            Check(locked, "entry still blocks pointer and keyboard input");
            Check(clicks == 0, "a synthetic press cannot bypass the entry lock");
        }

        var initial = new ClientInventoryVm();
        initial.Equipment.Add(new ClientInventoryItemVm { Id = 1, Title = "Shield", Open = Select });
        initial.Equipment.Add(new ClientInventoryItemVm { Id = 2, Title = "Boots", Open = Select });
        var first = await panels.OpenAsync(definition, initial, transition: Enter(1));
        var catalog = first.View;
        CheckSample(1, "Shield");
        await first.CloseAsync(transition: Transitions.None);
        var gate = new TaskCompletionSource<int>();
        catalog.Pending = gate.Task;
        var next = new ClientInventoryVm();
        var reopen = panels.OpenAsync(definition, next, transition: Enter(3));
        await WaitForUIFrameAsync();
        bool waitedForPreparation = samples == 1;
        next.Equipment.Add(new ClientInventoryItemVm { Id = 3, Title = "Sword", Open = Select });
        gate.SetResult(0);
        var second = await reopen;
        Check(waitedForPreparation, "entry waits for async preparation");
        Check(ReferenceEquals(second.View, catalog), "reopened the cached catalog");
        CheckSample(2, "Sword");
        var list = catalog.GetControl<ListView>("Pages/装备");
        Check(list.TryGetItemView(3, out var row), "committed card still present");
        var button = (Button)row.GetRoot();
        Check(button.GetParent().GetChildren().OfType<Button>().Count(b => b.IsVisibleInTree()) == 1,
            "spare pooled rows remain hidden");
        button.EmitSignal(BaseButton.SignalName.Pressed);
        pass(button.MouseFilter != MouseFilterEnum.Ignore && clicks == 1, "committed catalog accepts one press");
    }

    private async Task VerifyShopListAsync(ShopView shop, Action<bool, string> pass)
    {
        var equipment = shop.GetControl<ListView>("Pages/装备");
        // Limit the viewport to one row so scrolling reuses cards even on a large screen.
        var size = equipment.Size;
        var buffer = equipment.Buffer;
        equipment.Buffer = 0;
        equipment.Size = new Vector2(size.X, equipment.CellSize.Y + equipment.Padding.Y + equipment.Padding.W);
        await WaitForUIFrameAsync();
        equipment.ScrollToBottom();
        await WaitForUIFrameAsync();
        pass(equipment.TryGetItemView(11, out var card) && !equipment.TryGetItemView(0, out _),
            "shop scrolls to the last equipment row");
        var wallet = PlayerVm.Gold;
        PlayerVm.Gold = Catalog.Items[11].Price - 1;
        await WaitForUIFrameAsync();
        pass(card.GetRoot().SelfModulate != Colors.White, "unaffordable product is dimmed");
        PlayerVm.Gold++;
        await WaitForUIFrameAsync();
        pass(card.GetRoot().SelfModulate == Colors.White, "live balance refreshes the recycled product");
        PlayerVm.Gold = wallet;

        await PressAsync((Button)card.GetRoot());
        pass(((ClientModalView)Modals.Current!).Parameters is { Id: 11, Text: "" }, "scrolled card opens its product");
        await BackAsync();
        equipment.Buffer = buffer;
        equipment.Size = size;
        foreach (var (tab, id) in new[] { ("材料", 12), ("礼包", 1) })
        {
            await shop.SelectTabAsync(tab);
            await WaitForUIFrameAsync();
            var list = shop.GetControl<ListView>("Pages/" + tab);
            pass(list.TryGetItemView(id, out var product), "shop tab displays its product");
            await PressAsync((Button)product.GetRoot());
            var args = ((ClientModalView)Modals.Current!).Parameters;
            pass(args.Id == id && (args.Text.Length > 0) == (tab == "礼包"), "shop tab selects the matching product and offer");
            await BackAsync();
        }
    }

    private async Task VerifyListViewAsync(Action<bool, string> pass)
    {
        var list = new ListView
        {
            RowTemplate = GD.Load<PackedScene>("res://Scenes/Client/InventoryCard.tscn"),
            Position = new Vector2(560, 260), Size = new Vector2(320, 128),
            CellSize = new Vector2(288, 128), Buffer = 0
        };
        var mount = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        AddChild(mount);
        mount.AddChild(list);
        await using var owner = new UINode();
        await owner.AttachAsync(_ui.Root, "Cards", new EngineUI.UIElement(mount, owned: true), initiallyVisible: true);
        var inventory = new ClientInventoryVm();
        var picks = new List<int>();
        var icon = GD.Load<Texture2D>("res://Assets/Items/hood.svg");
        for (int id = 0; id < 1000; id++)
        {
            var item = new ClientInventoryItemVm { Id = id, Title = $"Item {id}", Icon = icon };
            item.Open = () =>
            {
                picks.Add(item.Id);
                return Task.CompletedTask;
            };
            inventory.Equipment.Add(item);
        }
        int setups = 0;
        using var binding = owner.GetBinder().Items(list, inventory.AsSource().Equipment, key: static item => item.Id,
            setup: (row, source) =>
            {
                setups++;
                ClientPage.SetupCard(row, source);
            });
        await WaitForUIFrameAsync();
        pass(list.TryGetItemView(0, out var original, out var version) && !list.TryGetItemView(999, out _),
            "initial item ready and offscreen lookup leaves the viewport alone");
        var button = (Button)original.GetRoot();
        var load = new TaskCompletionSource<Texture2D>();
        async Task DeliverIconAsync()
        {
            var texture = await load.Task;
            if (!list.TryGetItemView(0, out var live, out var stamp)
                || !ReferenceEquals(original, live) || version != stamp) return;
            live.GetControl<TextureRect>("Icon").Texture = texture;
            live.GetRoot().SelfModulate = Colors.Red;
        }

        var late = DeliverIconAsync();
        button.EmitSignal(BaseButton.SignalName.ButtonDown);
        list.ScrollVertical = 128;
        await WaitForUIFrameAsync();
        pass(list.TryGetItemView(1, out var next) && ReferenceEquals(original, next)
            && next.GetControl<Label>("Title").Text == "Item 1", "native scroll recycles and redraws the card");
        list.ScrollToTop();
        await WaitForUIFrameAsync();
        pass(list.TryGetItemView(0, out var current, out var generation) && ReferenceEquals(original, current)
            && version != generation && setups == 1, "A to B to A invalidates earlier deliveries without rebuilding");
        load.SetResult(GD.Load<Texture2D>("res://Assets/Items/boots.svg"));
        await late;
        pass(ReferenceEquals(button.GetNode<TextureRect>("Icon").Texture, icon) && button.SelfModulate != Colors.Red,
            "an earlier icon completion and highlight cannot write into a later binding");
        button.EmitSignal(BaseButton.SignalName.Pressed);
        button.EmitSignal(BaseButton.SignalName.ButtonUp);
        pass(picks.Count == 0, "release after recycle cannot invoke the new command");
        PushMouseClick(button);
        await WaitForUIFrameAsync();
        pass(picks.SequenceEqual(new[] { 0 }), "a fresh native click invokes the current action once");
        list.ScrollToBottom();
        await WaitForUIFrameAsync();
        pass(list.ScrollVertical == 999 * 128 && list.TryGetItemView(999, out _), "bottom reaches the last native row");
        pass(await list.ScrollToAsync(500), "locate a distant item and wait for its ready row");
        var visible = new List<int>();
        list.ForEachVisibleItem((row, index) => visible.Add(index));
        pass(visible.SequenceEqual(new[] { 500 }) && setups == 1, "visible traversal excludes offscreen items");
        inventory.Equipment.RemoveAt(500);
        await WaitForUIFrameAsync();
        pass(!await list.ScrollToAsync(500) && list.TryGetItemView(501, out _), "removed item is a normal miss");
        list.Free();
        Check(original.State == NodeState.Disposed && owner.Children.Count == 0,
            "deleting a native list releases its rows while the owner is still live");
    }

    private async Task VerifyFavoriteReturnAsync(InventoryView inventory, Action<bool, string> pass)
    {
        var list = inventory.GetControl<ListView>("Pages/装备");
        var filter = inventory.GetControl<Button>("FavoriteFilter");
        Store.Favorite("eq0");
        await PressAsync(filter);
        await WaitForUIFrameAsync();
        pass(list.TryGetItemView(0, out var card), "favorite filter keeps the selected item");
        await PressAsync((Button)card.GetRoot());
        var details = (ItemDetailsView)Shell.Pages.Current!;
        await PressAsync(details.GetControl<Button>("Favorite"));
        pass(!await PopWithPartnerAsync(), "unfavorite skips the filtered return destination");
        await WaitForUIFrameAsync();
        pass(Shell.Pages.Current == inventory && !list.TryGetItemView(0, out _),
            "unfavorite in details removes the card on return");
        await PressAsync(filter);
        await WaitForUIFrameAsync();
        pass(await list.ScrollToAsync(0), "clearing the filter restores the item");
        list.ScrollToTop();
        await WaitForUIFrameAsync();
    }

    private async Task RunClientTestsAsync()
    {
        int checks = 0;
        void Pass(bool b, string s)
        {
            Check(b, s);
            checks++;
            GD.Print("PASS " + s);
        }

        var directory = ProjectSettings.GlobalizePath("user://client-test");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "model.json");
        if (File.Exists(path))
            File.Delete(path);
        var model = new ClientStore(path);
        int gold = model.State.Gold;
        model.Buy("eq0", 2);
        Pass(model.State.Gold == gold - Catalog.Item("eq0").Price * 2 && model.State.Inventory["eq0"] == 4, "purchase state");
        var previous = model.State;
        Throws<ArgumentOutOfRangeException>(() => model.Buy("eq11", 100));
        Pass(ReferenceEquals(previous, model.State), "invalid purchase unchanged");
        model.Train(0);
        model.Equip(0, "eq2");
        model.SetTeam(2, 2);
        Pass(model.State.Levels[0] == 13 && model.State.Equipment[0] == "eq2" && model.State.Team[2] == 2, "train equip team");
        var equipped = model.State;
        Throws<InvalidOperationException>(() => model.Equip(0, "eq2"));
        Pass(ReferenceEquals(equipped, model.State), "same equipment cannot advance goals");
        model.Equip(0, "");
        Pass(model.State.Equipment[0] == "", "unequip persists");
        model.Equip(0, "eq2");
        Throws<InvalidOperationException>(() => model.SetTeam(3, 2));
        checks++;
        model.Count("login");
        model.ClaimGoal(false, 0);
        Throws<InvalidOperationException>(() => model.ClaimGoal(false, 0));
        checks++;
        model.ClaimMail(new[] { 0, 1, 1 });
        Pass(model.State.Counts["mail"] == 2, "mail deduplication");
        Throws<InvalidOperationException>(() => model.ClaimMail(new[] { 0, 1 }));
        checks++;
        model.ClaimEvent(1);
        Throws<InvalidOperationException>(() => model.ClaimEvent(1));
        checks++;
        var loaded = new ClientStore(path);
        Pass(loaded.State.Gold == model.State.Gold && loaded.State.Equipment[0] == "eq2" && loaded.State.Claimed.SetEquals(model.State.Claimed), "reload state");
        File.WriteAllText(Path.Combine(directory, "broken.json"), "{bad");
        Throws<System.Text.Json.JsonException>(() => new ClientStore(Path.Combine(directory, "broken.json")));
        checks++;
        File.WriteAllText(Path.Combine(directory, "incomplete.json"), "{}");
        Throws<System.Text.Json.JsonException>(() => new ClientStore(Path.Combine(directory, "incomplete.json")));
        checks++;
        var corrupt = System.Text.Json.JsonSerializer.SerializeToNode(model.State)!;
        corrupt["Inventory"]!["unknown"] = 1;
        File.WriteAllText(Path.Combine(directory, "unknown-item.json"), corrupt.ToJsonString());
        Throws<InvalidDataException>(() => new ClientStore(Path.Combine(directory, "unknown-item.json")));
        checks++;
        var failurePath = Path.Combine(directory, "write-failure");
        var failed = new ClientStore(failurePath);
        Directory.CreateDirectory(failurePath);
        var old = failed.State;
        // Replacing a directory with a file reports EISDIR on Unix and access denied on Windows.
        if (OperatingSystem.IsWindows()) Throws<UnauthorizedAccessException>(() => failed.Count("login"));
        else Throws<IOException>(() => failed.Count("login"));
        Pass(ReferenceEquals(old, failed.State), "failed save not published");
        var balance = model.State.Gold;
        model.Change(s => s.Gold = 0);
        var broke = model.State;
        Throws<InvalidOperationException>(() => model.Buy("eq0", 1));
        Pass(ReferenceEquals(broke, model.State), "insufficient balance changes nothing");
        model.Change(s => s.Gold = balance);
        var purchases = model.State.Counts["purchase"];
        var materials = model.State.Inventory["mat6"];
        model.Buy("mat0", 2, true);
        Pass(model.State.Counts["purchase"] == purchases + 1 && model.State.Inventory["mat6"] == materials + 6, "bundle is one committed purchase");
        Store.Change(s => s.FullMotion = false);
        await MouseClickAsync(_login!.GetControl<Button>("LoginCard/Enter"));
        Pass(Shell.Pages.Current == Shell.Home && Shell.Home.IsInteractive, "client entry");
        await VerifyAnimatedCatalogAsync(Pass);
        await VerifyListViewAsync(Pass);
        await MouseClickAsync(Shell.GetControl<Button>("Bottom/Shop"));
        Pass(Shell.Pages.Current is ShopView, "mouse reaches lobby navigation through empty mounts");
        await VerifyShopListAsync((ShopView)Shell.Pages.Current!, Pass);
        await MouseClickAsync(Shell.GetControl<Button>("Bottom/Home"));
        foreach (var module in new[]
        {
            "Characters",
            "Inventory",
            "Team",
            "Stages",
            "Shop",
            "Tasks",
            "Achievements",
            "Mail",
            "Friends",
            "Events"
        })
        {
            await OpenAsync(module);
            Pass(Shell.Pages.Current!.IsInteractive, "module " + module);
            await OpenAsync("Home");
            Pass(Shell.Pages.Current == Shell.Home, "return " + module);
        }

        await OpenAsync("Inventory");
        var inventory = (InventoryView)Shell.Pages.Current!;
        await inventory.SelectTabAsync("材料");
        await BackAsync();
        var reusedInventory = await Shell.Pages.PushAsync<InventoryView>();
        Pass(ReferenceEquals(inventory, reusedInventory) && inventory.Tabs.CurrentName == "材料", "closed inventory preserves embedded tab");
        await OpenAsync("Home");
        await OpenAsync("Inventory");
        inventory = (InventoryView)Shell.Pages.Current!;
        await inventory.SelectTabAsync("装备");
        await VerifyFavoriteReturnAsync(inventory, Pass);
        await PressAsync(await FirstCardAsync(inventory));
        var item = (ItemDetailsView)Shell.Pages.Current!;
        Pass(!inventory.IsInteractive && item.IsInteractive, "partner activation");
        Pass(!ClientView.Descendants(GetNode<Control>("ShellMount")).Any(n => n.Name == "FlyingItemPortrait"), "partner cleanup");
        await item.CompareAsync();
        await item.CompareAsync();
        await ((ClientModalView)Modals.Current!).PickAsync(3);
        Pass(Floating.Children.Count == 2, "multi instance comparison");
        var left = (CompareView)Floating.Children[0];
        var right = (CompareView)Floating.Children[1];
        await left.Self.CloseAsync();
        await item.CompareAsync();
        await ((ClientModalView)Modals.Current!).PickAsync(0);
        var reopened = Floating.Children.Cast<CompareView>().Single(card => card != right);
        Pass(reopened.GetControl<Control>("Card").AnchorLeft < right.GetControl<Control>("Card").AnchorLeft,
            "replacement comparison reuses the free left slot");
        await BackAsync();
        Pass(Floating.Children.Count == 0, "comparison back priority");
        await Shell.Pages.PopAsync(playAnimation: true);
        Pass(ReferenceEquals(Shell.Pages.Current, inventory), "original inventory returned");
        Pass(item.IsCached, "closed item leaves history and enters cache");
        var reusedItem = await Shell.Pages.PushAsync<ItemDetailsView>("eq1");
        Pass(ReferenceEquals(item, reusedItem) && reusedItem.GetViewModel<ClientItemVm>("Item").Name == Catalog.Item("eq1").Name, "cached item applies new parameters and refreshes VM");
        await Shell.Pages.PopAsync(playAnimation: true);
        await OpenAsync("Shop");
        await ModalAsync(new ModalArgs("Shop", 0, 3));
        var detail = (ClientModalView)Modals.Current!;
        var input = new LineEdit();
        try
        {
            var draft = new ClientInventoryItemVm { Title = "Potion" };
            using (detail.GetBinder().TwoWay(input, draft.AsSource().Title))
            {
                Pass(input.Text == "Potion", "text field reads initial value");
                input.EmitSignal(LineEdit.SignalName.TextChanged, "Stone");
                Pass(draft.Title == "Stone", "text field edits typed member");
            }
            input.EmitSignal(LineEdit.SignalName.TextChanged, "Detached");
            Pass(draft.Title == "Stone", "text field disconnects");
        }
        finally { input.Free(); }
        var quantityPicker = detail.GetControl<SpinBox>("Center/Pages/Shop/Quantity");
        int wallet = Store.State.Gold;
        int total = Catalog.Items[0].Price * 2;
        Pass(quantityPicker.Value == 3, "order supplies initial quantity");
        var quote = detail.GetControl<Label>("Center/Pages/Shop/Price");
        string initialQuote = quote.Text;
        quantityPicker.Value = 2;
        Pass(detail.GetViewModel<ClientOrderVm>("Order").Quantity == 2 && quote.Text == initialQuote,
            "quantity commits before the quote refresh");
        Store.Change(state => state.Gold = total - 1);
        var orderButton = detail.GetControl<Button>("Center/Confirm");
        Pass(orderButton.Disabled && orderButton.Text == "还差 1 金币", "wallet disables confirmation immediately");
        await WaitForUIFrameAsync();
        Pass(quote.Text == $"可用 {total - 1} 金币\n总计 {total} 金币", "frame quote reads final balance and quantity");
        Store.Change(state => state.Gold = wallet);
        await detail.ConfirmAsync();
        var confirmation = (ClientModalView)Modals.Current!;
        Pass(confirmation.GetControl<Label>("Center/Pages/Text/Body").Text.Contains($"共计 {total} 金币"), "confirmation uses committed quantity");
        int owned = Store.State.Inventory["eq0"];
        await PressAsync(confirmation.GetControl<Button>("Center/Confirm"));
        Pass(Store.State.Inventory["eq0"] == owned + 2 && Store.State.Gold == wallet - total && Modals.Current is RewardView, "purchase reward");
        Pass(confirmation.State == NodeState.Disposed && detail.State == NodeState.Ready && !detail.IsInteractive, "close to target");
        await BackAsync();
        Pass(ReferenceEquals(Modals.Current, detail) && detail.IsInteractive && quantityPicker.Value == 2, "detail restored with its quantity");
        await BackAsync();
        await ModalAsync(new ModalArgs("Shop", 1));
        Pass(((ClientModalView)Modals.Current!).GetControl<SpinBox>("Center/Pages/Shop/Quantity").Value == 1, "next order has its own quantity");
        await ((ClientModalView)Modals.Current!).ConfirmAsync();
        owned = Store.State.Inventory["eq1"];
        await BackAsync();
        Pass(Store.State.Inventory["eq1"] == owned, "cancel purchase");
        await BackAsync();
        await OpenAsync("Characters");
        var equippedHero = await Shell.Pages.PushAsync<HeroDetailsView>(2);
        await ModalAsync(new ModalArgs("Equip", 2));
        await ((ClientModalView)Modals.Current!).PickAsync(0);
        await WaitForUIFrameAsync();
        Pass(Store.State.Equipment[2] == "eq0" && equippedHero.GetControl<Label>("Stats").Text.Contains("280"), "purchased equipment updates visible attributes");
        await ModalAsync(new ModalArgs("Equip", 3));
        await ((ClientModalView)Modals.Current!).PickAsync(0);
        await OpenAsync("Tasks");
        await ModalAsync(new ModalArgs("Tasks", 2));
        var invitation = Modals.EnqueueDialogAsync(ClientQuestion.Definition,
            new QuestionArgs("组队邀请", "莉娅邀请你加入队伍。", "接受", "拒绝"));
        var details = (GoalDetails)Modals.Current!;
        Pass(GetViewport().GuiGetFocusOwner() == details.GetControl<Button>("Center/Confirm"),
            "claimable goal selects its claim button");
        var quit = RequestQuitAsync();
        while (Modals.Current is not ClientQuestion)
            await WaitForUIFrameAsync();
        await BackAsync();
        await quit;
        Pass(Modals.Current == details && details.IsInteractive && !invitation.IsCompleted,
            "direct quit confirmation returns to goal details before the queued invitation");
        details.GetControl<Button>("Center/Confirm").EmitSignal(BaseButton.SignalName.Pressed);
        while (Modals.Current is not GoalReward && Modals.Current is not ClientQuestion)
            await WaitForUIFrameAsync();
        Pass(Store.State.Claimed.Contains("t2") && Modals.Current is GoalReward && !invitation.IsCompleted,
            "task reward precedes the queued team invitation");
        await BackAsync();
        while (Modals.Current is not ClientQuestion)
            await WaitForUIFrameAsync();
        Pass(GetViewport().GuiGetFocusOwner() == ((ClientQuestion)Modals.Current).GetControl<Button>("Center/Cancel"),
            "invitation selects its decline button");
        await BackAsync();
        Pass(!await invitation, "Escape declines the queued invitation");
        await OpenAsync("Achievements");
        await ModalAsync(new ModalArgs("Achievements", 2));
        ((GoalDetails)Modals.Current!).GetControl<Button>("Center/Confirm").EmitSignal(BaseButton.SignalName.Pressed);
        while (Modals.Current is not GoalReward)
            await WaitForUIFrameAsync();
        Pass(Store.State.Claimed.Contains("a2"), "equipment achievement reward closes loop");
        var goalReward = (GoalReward)Modals.Current;
        goalReward.GetControl<Button>("Center/Close").EmitSignal(BaseButton.SignalName.Pressed);
        await goalReward.Self.CloseAsync();
        await ModalAsync(new ModalArgs("Settings"));
        Pass(!Shell.Pages.Current!.IsInteractive && Modals.Current!.IsInteractive, "modal input ownership");
        var settingsView = (ClientModalView)Modals.Current;
        settingsView.GetControl<HSlider>("Center/Pages/Settings/SettingPages/声音/Volume").Value = 15;
        await PressAsync(settingsView.GetControl<Button>("Center/Pages/Settings/Tab1"));
        var quality = settingsView.GetControl<OptionButton>("Center/Pages/Settings/SettingPages/画面/Quality");
        quality.Select(1);
        quality.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
        settingsView.GetControl<CheckButton>("Center/Pages/Settings/SettingPages/画面/Fullscreen").ButtonPressed = true;
        await PressAsync(settingsView.GetControl<Button>("Center/Pages/Settings/Tab2"));
        settingsView.GetControl<CheckButton>("Center/Pages/Settings/SettingPages/演出/FullMotion").ButtonPressed = false;
        Pass(Store.State.Volume == 15 && Store.State.Quality == 1 && Store.State.Fullscreen && !Store.State.FullMotion, "settings controls commit state");
        var reset = settingsView.ConfirmAsync();
        while (Modals.Current is not ConfirmView || !Modals.Current.IsInteractive)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        ((ConfirmView)Modals.Current).Complete(true);
        await reset;
        Pass(Store.State.Volume == 70 && Store.State.Quality == 2 && !Store.State.Fullscreen && Store.State.FullMotion, "settings restore defaults");
        await BackAsync();
        Store.Change(s => s.FullMotion = false);
        Pass(Shell.Pages.Current.IsInteractive, "modal input restored");
        await OpenAsync("Mail");
        Store.Change(s => s.FullMotion = true);
        await ModalAsync(new ModalArgs("Mail", 0));
        var mailDetail = Modals.Current;
        var claimSingle = ((ClientModalView)mailDetail!).ConfirmAsync();
        await ToSignal(GetTree().CreateTimer(.15), SceneTreeTimer.SignalName.Timeout);
        Pass(Modals.Children.OfType<RewardView>().Single().GetControl<Control>("Center").Material is ShaderMaterial && SkipCinematic == null,
            "actual mail claim uses source-dependent reward reveal");
        await claimSingle;
        await BackAsync();
        Pass(ReferenceEquals(Modals.Current, mailDetail) && Store.State.Claimed.Contains("m0"), "mail reward returns to retained claimed letter");
        await BackAsync();
        Store.Change(s => s.FullMotion = false);
        await PressAsync(Shell.Pages.Current!.GetControl<Button>("ClaimAll"));
        Pass(Store.State.Counts["mail"] == 8 && Modals.Current is RewardView, "batch mail grants all once");
        await BackAsync();
        Pass(Shell.Pages.Current!.GetControl<Button>("ClaimAll").Disabled, "batch mail cannot repeat");
        await OpenAsync("Events");
        var events = (EventsView)Shell.Pages.Current!;
        await events.Tabs.HideAsync();
        Pass(events.Tabs.Current == null, "embedded hide");
        await events.SelectAsync("签到");
        await events.ClaimAsync(1);
        Pass(Store.State.Claimed.Contains("e1"), "event reward persisted");
        await BackAsync();
        await OpenAsync("Home");
        await OpenAsync("Characters");
        var hero = await Shell.Pages.PushAsync<HeroDetailsView>(0);
        int level = Store.State.Levels[0];
        await hero.TrainAsync();
        Pass(Store.State.Levels[0] == level + 1 && Modals.Current is TrainingView, "training timeline");
        Pass(hero.GetControl<Label>("Stats").Text.EndsWith("战力 " + Store.State.Power(0)), "training counter resumes latest VM value");
        await BackAsync();
        var question = AskAsync("测试确认");
        while (Modals.Current is not ConfirmView || !Modals.Current.IsInteractive)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        ((ConfirmView)Modals.Current).Complete(true);
        Pass(await question, "dialog result");
        // Actual AnimationPlayer skip must finish the framework wait and leave no gate.
        Store.Change(s => s.FullMotion = true);
        var reward = RewardAsync("跳过时间轴");
        while (SkipCinematic == null)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        int modalCount = Modals.Children.Count;
        _Notification((int)NotificationWMCloseRequest);
        Pass(Modals.Children.Count == modalCount, "cinematic admits only skip");
        SkipCinematic();
        await reward;
        Pass(SkipCinematic == null && Modals.Current!.IsInteractive, "animation skip");
        await BackAsync();
        var saved = new ClientStore(ProjectSettings.GlobalizePath("user://client-test/save.json"));
        Pass(saved.State.Gold == Store.State.Gold && saved.State.Levels[0] == Store.State.Levels[0], "client persisted");
        await RunAnimationBoundaryTestsAsync(Pass);
        await RunInputAnimationTestsAsync(Pass);
        await RunTabInputTestsAsync(Pass);
        await RunRevealTestsAsync(Pass);
        await RunSourceBranchTestsAsync(Pass);
        await RunAdapterSelfTestAsync();
        await RunLifetimeTestsAsync(Pass);
        Pass(true, "retained native adapter and transition coverage");
        await RunResourceSelfTestAsync();
        Pass(true, "retained native resource ownership coverage");
        await RunRetainedPartnerTestsAsync(Pass);
        await OpenAsync("Home");
        int showcase = Store.State.Showcase;
        var switchHero = Shell.Home.SwitchHeroAsync();
        Pass(Busy && Shell.Home.GetControl<Button>("Welcome/NextHero").Disabled
            && Shell.Home.GetControl<Button>("Quest/Tasks").MouseFilter == Control.MouseFilterEnum.Ignore,
            "portrait switch disables repeated input and other lobby actions");
        await switchHero;
        Pass(Store.State.Showcase == (showcase + 1) % 6 && !Busy && !Shell.Home.GetControl<Button>("Welcome/NextHero").Disabled, "portrait switch restores input");
        GD.Print($"CLIENT TESTS PASSED: {checks}");
        await _ui.DisposeAsync();
        GetTree().Quit();
    }

    private async Task VerifyClientSaveAsync()
    {
        // Separate process, same isolated file; never recreates a preset archive.
        const int expectedGold = 14340;
        Check(Store.State.Gold == expectedGold && Store.State.Gems == 650 && Store.State.Inventory["eq0"] == 4, "restart currencies and inventory");
        Check(Store.State.Levels[0] == 13 && Store.State.Equipment[2] == "eq0" && Store.State.Showcase == 1, "restart heroes and profile");
        Check(Store.State.Counts["mail"] == 8 && Store.State.Claimed.Contains("t2") && Store.State.Claimed.Contains("a2") && Store.State.Claimed.Contains("e1"), "restart rewards cannot repeat");
        await EnterAsync();
        Check(Shell.GetControl<Label>("Top/Wallet").Text.Contains(expectedGold.ToString("N0")), "restart visible wallet");
        GD.Print("CLIENT RESTART TESTS PASSED: 4");
        await _ui.DisposeAsync();
        GetTree().Quit();
    }

    private async Task MouseClickAsync(Button button)
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var position = button.GetGlobalTransformWithCanvas() * (button.Size / 2);
        int before = _tasks.Count;
        foreach (bool pressed in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton
            {
                Position = position,
                GlobalPosition = position,
                ButtonIndex = MouseButton.Left,
                Pressed = pressed
            }, true);
        Check(_tasks.Count > before, $"鼠标点击未到达 {button.GetPath()}");
        await Task.WhenAll(Task.WhenAll(_tasks.Skip(before).ToArray()), _ui.WhenMvvmIdleAsync());
    }

    private sealed class TestLog : IUILog
    {
        public readonly List<Exception> Errors = new();
        public void Error(string message) => new ConsoleUILog().Error(message);
        public void Exception(Exception exception, string context) => Errors.Add(exception);
    }

    private async Task RunAnimationBoundaryTestsAsync(Action<bool, string> pass)
    {
        var mount = new Control();
        AddChild(mount);
        mount.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var log = new TestLog();
        var fixture = EngineUI.UI.Create(this, logger: log);
        fixture.Register<RewardView>("res://Scenes/Client/Reward.tscn");
        var windows = await fixture.Root.CreateContainerAsync<PanelContainerNode>("AnimationTests", mount);
        using var preload = await fixture.PreloadAsync<RewardView>();
        var complete = windows.OpenAsync<RewardView>(new PresentationArgs("多阶段奖励"));
        Check(!complete.IsCompleted && windows.Children.Count == 0 && mount.GetChildCount() == 0,
            "opening cannot change the scene before the first kernel tick");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var preparing = windows.Children.Single().GetRoot();
        pass(preparing.IsVisibleInTree() && preparing.Modulate.A == 0 && SkipCinematic == null,
            "timeline layout frame cannot draw authored end state");
        while (SkipCinematic == null)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        pass(preparing.Modulate.A == 1 && preparing.GetNode<Control>("Center/Paper").Modulate.A == 0,
            "timeline first key is sampled before layout mask is removed for drawing");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var display = windows.Children.Single().GetRoot();
        var timeline = display.GetNode<AnimationPlayer>("AnimationPlayer");
        timeline.Seek(.8, update: true);
        pass(display.GetNode<Control>("Center/Crest").Modulate.A > .1f && display.GetNode<Control>("Center/Close").Modulate.A == 0,
            "timeline has distinct crest and result phases");
        SkipCinematic!();
        var completed = await complete;
        var card = display.GetNode<Control>("Center/Cards/C0");
        pass(card.Scale == Vector2.One && card.PivotOffset == Vector2.Zero && display.GetNode<Control>("Center/Crest").Modulate.A == 0
            && completed.IsInteractive && SkipCinematic == null, "timeline restores transforms and input after skip");
        await completed.CloseAsync();
        using var cancel = new CancellationTokenSource();
        var pending = windows.OpenAsync<RewardView>(new PresentationArgs("取消动画"), cancellationToken: cancel.Token);
        while (SkipCinematic == null)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        cancel.Cancel();
        try
        {
            await pending;
            throw new InvalidOperationException("Expected cancellation.");
        }
        catch (OperationCanceledException)
        {
        }

        pass(SkipCinematic == null && windows.Children.Count == 0 && mount.GetChildCount() == 0, "cancel timeline cleans display and gate");
        pending = windows.OpenAsync<RewardView>(new PresentationArgs("原始动画错误"));
        while (SkipCinematic == null)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        // Invalid playback speed stops this optional effect. The reward still opens.
        int before = log.Errors.Count;
        var player = windows.Children.Single().GetRoot().GetNode<AnimationPlayer>("AnimationPlayer");
        player.SpeedScale = 0;
        var reward = await pending;
        pass(log.Errors.Count == before + 1 && log.Errors[before] is InvalidOperationException failure &&
            failure.Message.Contains("speed must remain finite and positive") && !player.IsPlaying() &&
            SkipCinematic == null && reward.IsInteractive && reward.GetRoot().Modulate.A == 1 &&
            reward.GetControl<Control>("Center/Cards/C0").Scale == Vector2.One,
            "AnimationPlayer error stops playback, restores presentation and leaves the reward usable");
        await reward.CloseAsync(playAnimation: false);
        Check(mount.GetChildCount() == 0, "Failed animation left a reward behind after close");
        pending = windows.OpenAsync<RewardView>(new PresentationArgs("销毁中的动画"));
        while (SkipCinematic == null)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await fixture.DisposeAsync();
        try
        {
            await pending;
            throw new InvalidOperationException("Expected disposal cancellation.");
        }
        catch (OperationCanceledException)
        {
        }

        pass(SkipCinematic == null && mount.GetChildCount() == 0, "dispose during timeline");
        RemoveChild(mount);
        mount.QueueFree();
        await OpenAsync("Home");
        var settings = Shell.GetControl<Button>("Top/Settings");
        settings.GrabFocus();
        await ModalAsync(new ModalArgs("Settings"));
        pass(GetViewport().GuiGetFocusOwner() != settings, "modal captures focus");
        await BackAsync();
        pass(GetViewport().GuiGetFocusOwner() == settings, "modal restores original focus");
        await OpenAsync("Inventory");
        var inventory = (InventoryView)Shell.Pages.Current!;
        await PressAsync(await FirstCardAsync(inventory));
        await OpenAsync("Home");
        pass(Shell.Pages.Current == Shell.Home && !ClientView.Descendants(GetNode<Control>("ShellMount")).Any(n => n.Name == "FlyingItemPortrait"), "item detail direct home uses explicit transition");
    }
}
