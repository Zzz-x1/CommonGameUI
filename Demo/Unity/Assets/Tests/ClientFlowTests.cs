using Transitions = global::UIFramework.Transitions;
using UINode = global::UIFramework.UINode;
using EngineUI = global::UIFramework.Unity;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using UIFramework;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Unity;
using UIFramework.Unity;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace StarCourt.UnityDemo.Tests
{
    public sealed class ClientFlowTests
    {
        private sealed class Catalog : WindowView<ClientInventoryVm>
        {
            internal Task<int> Pending;

            protected override void OnCreate()
            {
                this.GetBinder().Items(this.GetControl<ListView>("Cards"), this.ArgsSource().Items,
                    static item => item.Id, static (row, source) =>
                    {
                        var bind = row.GetBinder();
                        var item = source.AsSource();
                        bind.Text(row.GetControl<Text>("Text"), item.Text);
                        bind.Command(row.GetRoot().GetComponent<Button>(), item.Select);
                    });
            }

            protected override void OnSetArgs(ClientInventoryVm args)
            {
                if (Pending != null) Prepare(_ => Pending, _ => { });
            }
        }

        private GameObject _root;
        private UnityClient _app;
        private string _save;
        private static IEnumerator Await(Task task)
        { while (!task.IsCompleted) yield return null; task.GetAwaiter().GetResult(); }
        [UnitySetUp] public IEnumerator SetUp()
        {
            bool headless = SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;
            if (!headless)
            {
                Type.GetType("StarCourt.UnityDemo.Editor.ClientSceneAuthoring, StarCourt.UnityDemo.Editor", true)
                    .GetMethod("SetResolution").Invoke(null, new object[] { 1600, 900 });
            }
            yield return null;
            _save = "client-test-" + Guid.NewGuid().ToString("N") + ".json";
            _root = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("UI/ClientRoot"));
            // Null graphics has no Game View. Fit the reference canvas inside the
            // batch screen while keeping the normal raycaster and input checks.
            if (headless)
                _root.GetComponentInChildren<CanvasScaler>().screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            _app = _root.GetComponentInChildren<UnityClient>(); _app.SaveFile = _save;
            yield return null;
            yield return Await(_app.Ready);
        }
        [UnityTearDown] public IEnumerator TearDown()
        {
            yield return Await(_app.ShutdownAsync());
            UnityEngine.Object.Destroy(_root); yield return null;
            File.Delete(Path.Combine(Application.persistentDataPath, _save));
        }
        [UnityTest] public IEnumerator QueuedNativeWindows() => Await(QueuedNativeWindowsAsync());
        private async Task QueuedNativeWindowsAsync()
        {
            await _app.EnterAsync();
            var first = _app.Windows.OpenAsync(CompareView.Definition, new CompareArgs(0, 0));
            var second = _app.Windows.OpenAsync(CompareView.Definition, new CompareArgs(1, 1));
            Assert.That(second.IsCompleted, Is.False);
            var left = await first;
            var right = await second;
            var a = left.View;
            var b = right.View;
            Assert.That(a.GetControl<Text>("Panel/Title").text, Is.EqualTo("装备对比 · 1"));
            Assert.That(b.GetControl<Text>("Panel/Title").text, Is.EqualTo("装备对比 · 2"));
            Assert.That(a.GetControl<Text>("Panel/Text").text, Is.EqualTo(ClientStore.Items[0] + "\n\n攻击 +80"));
            Assert.That(b.GetControl<Text>("Panel/Text").text, Is.EqualTo(ClientStore.Items[1] + "\n\n攻击 +95"));
            var offset = b.GetControl<RectTransform>("Panel").anchoredPosition -
                a.GetControl<RectTransform>("Panel").anchoredPosition;
            Assert.That(offset.x, Is.EqualTo(370).Within(.01f));
            var close = _app.Windows.CloseAsync(left);
            var duplicate = _app.Windows.CloseAsync(left);
            var closeOther = _app.Windows.CloseAsync(right);
            Assert.That(duplicate, Is.Not.SameAs(close));
            Assert.That(a.IsInteractive && b.IsInteractive, Is.True);
            await close;
            await duplicate;
            await closeOther;
            Assert.That(_app.Windows.Children, Is.Empty);
            Assert.That(a.State, Is.EqualTo(NodeState.Disposed));
            Assert.That(b.State, Is.EqualTo(NodeState.Disposed));
            var inventory = await _app.Pages.PushAsync<InventoryView>();
            Assert.That(await _app.Pages.PushAsync<InventoryView>(), Is.SameAs(inventory));
            await _app.Pages.PushAsync<CharactersView>();
            Assert.That(await _app.Pages.PushAsync<InventoryView>(), Is.SameAs(inventory));
            var settings = await _app.Modals.OpenAsync<SettingsView>();
            var settingsClosed = settings.WaitForCloseAsync();
            Assert.That(await _app.Modals.OpenAsync<SettingsView>(), Is.SameAs(settings));
            await _app.Modals.OpenAsync<GraphicsView>();
            Assert.That(await _app.Modals.OpenAsync<SettingsView>(), Is.SameAs(settings));
            await _app.Modals.CloseAsync(settings);
            await settingsClosed;
            Assert.That(settings.State, Is.EqualTo(NodeState.Disposed));
        }
        private async Task Frame() => await ((EngineUI.UIHost)_app.UI.Host).NextFrameAsync();
        private async Task Click(IUINode node, string path) => await Click(node.GetControl<Button>(path));
        private async Task Click(Button button)
        {
            await Frame(); Canvas.ForceUpdateCanvases();
            Assert.That(button.IsInteractable(), Is.True, button.name);
            var rect = (RectTransform)button.transform;
            var pointer = new PointerEventData(_app.Events) { position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center)) };
            var hits = new List<RaycastResult>(); _app.Events.RaycastAll(pointer, hits);
            Assert.That(hits, Is.Not.Empty, "No GUI hit for " + button.name + " at " + pointer.position + " screen " + Screen.width + "x" + Screen.height + " groups " + string.Join(";", button.GetComponentsInParent<CanvasGroup>().Select(g => g.name + ":" + g.alpha + "/" + g.interactable + "/" + g.blocksRaycasts)));
            Assert.That(ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject), Is.EqualTo(button.gameObject), "Blocked GUI hit: " + button.name);
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
        }
        private async Task ClickAndWait(IUINode node, string path) { await Click(node, path); await _app.WhenIdleAsync(); }
        private async Task Route(string name)
        {
            await Click(_app.Navigation.transform.Find(name).GetComponent<Button>()); await _app.WhenIdleAsync();
        }
        private async Task WaitFor<T>() where T : class, IUINode
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 10;
            while (!(_app.Modals.Current is T) || !_app.Modals.Current.IsInteractive)
            { Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "Waiting for " + typeof(T).Name); await Frame(); }
        }
        private sealed class FrameBackdropFactory : IUIBackdropFactory
        {
            private readonly IUIBackdropFactory _inner;
            public ConfirmView Window;
            public int PlayingFrame;
            public int Shows, Hides;
            public FrameBackdropFactory(IUIBackdropFactory inner) => _inner = inner;
            public async Task<IUIBackdrop> CreateAsync(IUIElement mount, Func<Task> dismiss, System.Threading.CancellationToken token)
            {
                var backdrop = await _inner.CreateAsync(mount, dismiss, token);
                var group = ((EngineUI.UIElement)mount).Rect.Find("ModalBackdrop").GetComponent<CanvasGroup>();
                return new FrameBackdrop(this, backdrop, group);
            }
            private sealed class FrameBackdrop : IUIBackdrop
            {
                private readonly FrameBackdropFactory _owner;
                private readonly IUIBackdrop _inner;
                private readonly CanvasGroup _group;
                public FrameBackdrop(FrameBackdropFactory owner, IUIBackdrop inner, CanvasGroup group)
                { _owner = owner; _inner = inner; _group = group; }
                private Task Play(bool show, bool animate, System.Threading.CancellationToken token)
                {
                    Assert.That(Time.frameCount, Is.EqualTo(_owner.PlayingFrame));
                    Assert.That(_owner.Window.gameObject.activeInHierarchy, Is.True);
                    Assert.That(_owner.Window.IsInteractive, Is.False);
                    var windowAlpha = _owner.Window.GetComponent<CanvasGroup>().alpha;
                    Assert.That(windowAlpha, Is.EqualTo(show ? 0 : 1).Within(.01), "Window initial pose must precede the first frame wait");
                    var task = show ? _inner.ShowAsync(animate, token) : _inner.HideAsync(animate, token);
                    Assert.That(_group.gameObject.activeInHierarchy, Is.True);
                    Assert.That(_group.alpha, Is.EqualTo(show ? 0 : 1).Within(.01));
                    Assert.That(Time.frameCount, Is.EqualTo(_owner.PlayingFrame));
                    if (show) _owner.Shows++; else _owner.Hides++;
                    return task;
                }
                public Task ShowAsync(bool animate, System.Threading.CancellationToken token) => Play(true, animate, token);
                public Task HideAsync(bool animate, System.Threading.CancellationToken token) => Play(false, animate, token);
                public void Restore(bool visible) => _inner.Restore(visible);
                public void SetVisible(bool visible) => _inner.SetVisible(visible);
                public void SetInteractive(bool interactive) => _inner.SetInteractive(interactive);
                public void BringToFront() => _inner.BringToFront();
                public object CaptureOrder() => _inner.CaptureOrder();
                public void RestoreOrder(object order) => _inner.RestoreOrder(order);
                public ValueTask DisposeAsync() => _inner.DisposeAsync();
            }
        }
        [UnityTest] public IEnumerator ModalWindowAndBackdropStartInTheSameFrame() => Await(ModalFirstFrame());
        private async Task ModalFirstFrame()
        {
            await using var ui = new UIContext(_app.UI.Host, _app.UI.Loader);
            var modals = await ui.Root.CreateContainerAsync<ModalContainerNode>("FrameCheck", _app.Modals.GetRoot());
            var factory = new FrameBackdropFactory(EngineUI.Backdrops.Dim(_app.Track, duration: .12));
            modals.ConfigureBackdrop(factory);
            ui.Register<ConfirmView>("UI/Confirm", window =>
            {
                factory.Window = window;
                window.Transition = EngineUI.Transitions.ScaleFade(.12);
                window.TransitionChanged += state => { if (state.Stage == TransitionStage.Playing) factory.PlayingFrame = Time.frameCount; };
            });
            var window = await modals.OpenAsync<ConfirmView>("首帧同步检查");
            Assert.That(factory.Shows, Is.EqualTo(1)); Assert.That(window.IsInteractive, Is.True);
            await modals.CloseAsync(window); Assert.That(factory.Hides, Is.EqualTo(1));
        }

        [UnityTest] public IEnumerator PurchaseEquipmentTrainingQuestAndRestart() => Await(PurchaseFlow());
        private async Task PurchaseFlow()
        {
            await ClickAndWait(_app.Pages.Current, "Panel/Enter"); var home = _app.Home;
            Assert.That(_app.Pages.Current, Is.SameAs(home));
            await Route("Shop"); await Click(Card(_app.Pages.Current, "Cards", 0)); await _app.WhenIdleAsync();
            var purchase = _app.Modals.Current;
            int gold = _app.Store.State.Gold;
            int owned = _app.Store.State.Inventory[0];
            int total = ClientStore.Prices[0] * 2;
            var input = new GameObject("Draft", typeof(RectTransform), typeof(InputField)).GetComponent<InputField>();
            try
            {
                var draft = new ClientInventoryItemVm { Text = "Potion" };
                using (purchase.GetBinder().TwoWay(input, draft.AsSource().Text))
                {
                    Assert.That(input.text, Is.EqualTo("Potion"));
                    input.onValueChanged.Invoke("Stone");
                    Assert.That(draft.Text, Is.EqualTo("Stone"));
                }
                input.onValueChanged.Invoke("Detached");
                Assert.That(draft.Text, Is.EqualTo("Stone"));
            }
            finally { UnityEngine.Object.Destroy(input.gameObject); }
            var quantity = purchase.GetControl<Dropdown>("Panel/Quantity");
            var quote = purchase.GetControl<Text>("Panel/Text");
            Assert.That(quantity.value, Is.Zero);
            string initialQuote = quote.text;
            quantity.value = 1;
            Assert.That(purchase.GetViewModel<ClientPurchaseVm>("Purchase").Quantity, Is.EqualTo(2));
            _app.Store.Change(state => state.Gold = total - 1);
            Assert.That(purchase.GetControl<Button>("Panel/Buy").interactable, Is.False);
            Assert.That(quote.text, Is.EqualTo(initialQuote));
            await Frame();
            Assert.That(quote.text, Does.Contain($"合计 {total} 金币"));
            Assert.That(quote.text, Does.Contain("还差 1 金币"));
            _app.Store.Change(state => state.Gold = gold);
            await Click(purchase, "Panel/Buy"); await WaitFor<ConfirmView>();
            Assert.That(_app.Modals.Current.GetControl<Text>("Panel/Text").text, Does.Contain($"花费 {total} 金币"));
            await ClickAndWait(_app.Modals.Current, "Panel/No"); Assert.That(_app.Store.State.Gold, Is.EqualTo(gold));
            Assert.That(quantity.value, Is.EqualTo(1));
            await Click(purchase, "Panel/Buy"); await WaitFor<ConfirmView>();
            await ClickAndWait(_app.Modals.Current, "Panel/Yes"); Assert.That(_app.Modals.Current, Is.TypeOf<RewardView>());
            Assert.That(_app.Store.State.Gold, Is.EqualTo(gold - total));
            Assert.That(_app.Store.State.Inventory[0], Is.EqualTo(owned + 2));
            await ClickAndWait(_app.Modals.Current, "Panel/Close"); Assert.That(_app.Modals.Current, Is.SameAs(purchase));
            await ClickAndWait(purchase, "Panel/Close"); await Route("Characters");
            await ClickAndWait(_app.Pages.Current, "Cards/C0"); var hero = _app.Pages.Current;
            await Click(hero, "Panel/Equip"); await WaitFor<ConfirmView>(); await ClickAndWait(_app.Modals.Current, "Panel/Yes");
            await ClickAndWait(hero, "Panel/Train"); await ClickAndWait(_app.Modals.Current, "Panel/Close");
            Assert.That(_app.Store.State.Equipment[0], Is.EqualTo(0)); Assert.That(_app.Store.State.Levels[0], Is.EqualTo(13));
            Assert.That(hero.GetControl<Text>("Panel/Text").text, Does.StartWith("攻击 340"));
            await Route("Quests"); await ClickAndWait(_app.Pages.Current, "Panel/Claim"); await ClickAndWait(_app.Modals.Current, "Panel/Close");
            Assert.That(_app.Pages.Current.GetControl<Button>("Panel/Claim").interactable, Is.False);
            var saved = new ClientStore(Path.Combine(Application.persistentDataPath, _save)).State;
            Assert.That(saved.Gold, Is.EqualTo(_app.Store.State.Gold)); Assert.That(saved.Inventory[0], Is.EqualTo(owned + 2)); Assert.That(saved.QuestClaimed, Is.True);
            await Route("Home"); Assert.That(_app.Pages.Current, Is.SameAs(home));
        }
        private static Button Card(IUINode page, string path, int id)
        {
            var list = page.GetControl<ListView>(path);
            Assert.That(list.TryGetItemView(id, out var row), Is.True);
            return row.GetRoot().GetComponent<Button>();
        }

        [UnityTest]
        public IEnumerator AnimatedCatalogShowsPreparedRowsBeforeInput()
        {
            return Await(CheckAnimatedCatalog());
        }

        private async Task CheckAnimatedCatalog()
        {
            await using var ui = new UIContext(_app.UI.Host, _app.UI.Loader);
            var panels = await ui.Root.CreateContainerAsync<PanelContainerNode>("Catalog");
            var definition = new Window<Catalog, ClientInventoryVm>("UI/Shop", cacheMode: NodeCacheMode.KeepAlive);
            int clicks = 0;
            Task Select()
            {
                clicks++;
                return Task.CompletedTask;
            }

            int samples = 0;
            string sampledText = null;
            bool visible = false, locked = false;
            IUITransition Enter(int id)
            {
                return Transitions.Async(context =>
                {
                    var view = (Catalog)context.Node;
                    var list = view.GetControl<ListView>("Cards");
                    if (!list.TryGetItemView(id, out var row))
                        return Task.CompletedTask;
                    var card = row.GetRoot().GetComponent<Button>();
                    var title = card.transform.Find("Text").GetComponent<Text>();
                    sampledText = title.text;
                    visible = title.isActiveAndEnabled && title.rectTransform.rect.width > 0;
                    locked = !view.IsInteractive && !card.IsInteractable();
                    ExecuteEvents.Execute(card.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
                    samples++;
                    return Task.CompletedTask;
                });
            }

            void CheckSample(int count, string expected)
            {
                Assert.That(samples, Is.EqualTo(count));
                Assert.That(sampledText, Is.EqualTo(expected));
                Assert.That(visible, Is.True);
                Assert.That(locked, Is.True);
                Assert.That(clicks, Is.Zero);
            }

            var initial = new ClientInventoryVm();
            initial.Items.Add(new ClientInventoryItemVm { Id = 1, Text = "Shield", Open = Select });
            initial.Items.Add(new ClientInventoryItemVm { Id = 2, Text = "Boots", Open = Select });
            var first = await panels.OpenAsync(definition, initial, transition: Enter(1));
            var catalog = first.View;
            CheckSample(1, "Shield");
            await panels.CloseAsync(first, transition: Transitions.None);
            var gate = new TaskCompletionSource<int>();
            catalog.Pending = gate.Task;
            var next = new ClientInventoryVm();
            var reopen = panels.OpenAsync(definition, next, transition: Enter(3));
            await Frame();
            bool waitedForPreparation = samples == 1;
            next.Items.Add(new ClientInventoryItemVm { Id = 3, Text = "Sword", Open = Select });
            gate.SetResult(0);
            var second = await reopen;
            Assert.IsTrue(waitedForPreparation, "Entry started before async preparation completed.");
            Assert.That(second.View, Is.SameAs(catalog));
            CheckSample(2, "Sword");
            var button = Card(catalog, "Cards", 3);
            Assert.That(button.transform.parent.GetComponentsInChildren<Button>().Length, Is.EqualTo(1));
            Assert.That(button.IsInteractable(), Is.True);
            ExecuteEvents.Execute(button.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
            Assert.That(clicks, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator RowsCreatedWhilePanelPreparesRespectLocalAndParentInput()
        {
            return Await(CheckProtectedRows());
        }

        private async Task CheckProtectedRows()
        {
            await using var ui = new UIContext(_app.UI.Host, _app.UI.Loader);
            var panels = await ui.Root.CreateContainerAsync<PanelContainerNode>("Catalog");
            var definition = new Window<Catalog, ClientInventoryVm>("UI/Shop");
            var vm = new ClientInventoryVm();
            var view = (await panels.OpenAsync(definition, vm)).View;
            await Frame();
            var list = view.GetControl<ListView>("Cards");
            var gate = new TaskCompletionSource<int>();
            view.Pending = gate.Task;
            var update = panels.OpenAsync(definition, vm);
            await Frame();
            Assert.That(update.IsCompleted, Is.False);
            Assert.That(view.IsInteractive, Is.False);

            int clicks = 0;
            vm.Items.Add(new ClientInventoryItemVm { Id = 1, Open = () =>
            {
                clicks++;
                return Task.CompletedTask;
            } });
            ui.GetMvvm().FlushBindings();
            var button = Card(view, "Cards", 1);
            Assert.That(button.IsInteractable(), Is.False);
            var template = UnityEngine.Object.Instantiate(list.RowPrefab);
            try
            {
                template.gameObject.SetActive(false);
                var gateOnCard = template.gameObject.AddComponent<CanvasGroup>();
                gateOnCard.interactable = false;
                gateOnCard.blocksRaycasts = false;
                list.RowPrefab = template;
                vm.Items.Add(new ClientInventoryItemVm { Id = 2 });
                ui.GetMvvm().FlushBindings();
                var disabled = Card(view, "Cards", 2);
                gate.SetResult(0);
                await update;
                await Frame();
                Assert.That(view.IsInteractive, Is.True);
                Assert.That(button.IsInteractable(), Is.True);
                Assert.That(button.GetComponent<CanvasGroup>().blocksRaycasts, Is.True);
                Assert.That(disabled.IsInteractable(), Is.False);
                Assert.That(disabled.GetComponent<CanvasGroup>().blocksRaycasts, Is.False);
                await Click(button);
                Assert.That(clicks, Is.EqualTo(1));
            }
            finally
            {
                gate.TrySetResult(0);
                UnityEngine.Object.Destroy(template.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator InventoryScrollAndRecycledPress()
        {
            return Await(CheckInventoryScroll());
        }

        private async Task CheckInventoryScroll()
        {
            await _app.EnterAsync();
            await Route("Inventory");
            var page = (InventoryView)_app.Pages.Current;
            var list = page.GetControl<ListView>("Pages/装备");
            var scroll = list.GetComponent<ScrollRect>();
            var items = page.GetViewModel<ClientInventoryVm>("Inventory").Items;
            int clicks = 0;
            Func<Task> count = () =>
            {
                clicks++;
                return Task.CompletedTask;
            };
            for (int i = items.Count; i < 1000; i++)
                items.Add(new ClientInventoryItemVm { Id = i, Text = "装备 " + i, Open = count });
            await Frame();
            Assert.That(list.TryGetItemView(999, out _), Is.False);
            Assert.That(scroll.content.childCount, Is.LessThan(32));
            Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height));

            scroll.verticalNormalizedPosition = 0;
            await Frame();
            await Frame();
            Assert.That(list.TryGetItemView(0, out _), Is.False);
            Assert.That(list.TryGetItemView(999, out var last), Is.True);
            Assert.That(last.GetControl<Text>("Text").text, Is.EqualTo("装备 999"));
            Assert.That(last.GetRoot().rect.size, Is.EqualTo(new Vector2(340, 195)));
            var visible = new List<int>();
            list.ForEachVisibleItem((row, index) => visible.Add(index));
            Assert.That(visible, Does.Contain(999));
            Assert.That(visible.Count, Is.LessThan(scroll.content.childCount));
            Assert.That(await list.ScrollToAsync(400), Is.True);
            Assert.That(list.TryGetItemView(400, out _), Is.True);
            Assert.That(await list.ScrollToAsync(1001), Is.False);
            list.ScrollToTop();
            await Frame();
            Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(0).Within(.1f));

            Assert.That(list.TryGetItemView(0, out var old, out long version), Is.True);
            var button = old.GetRoot().GetComponent<Button>();
            var press = new PointerEventData(_app.Events) { eligibleForClick = true };
            ExecuteEvents.Execute(button.gameObject, press, ExecuteEvents.pointerDownHandler);
            var first = items[0];
            first.Open = count;
            items[0] = new ClientInventoryItemVm { Id = 1000, Text = "B", Open = count };
            await Frame();
            Assert.That(list.TryGetItemView(1000, out var middle), Is.True);
            Assert.That(middle, Is.SameAs(old));
            items[0] = first;
            await Frame();
            Assert.That(list.TryGetItemView(0, out var current, out long next), Is.True);
            Assert.That(current, Is.SameAs(old));
            Assert.That(next, Is.Not.EqualTo(version));
            ExecuteEvents.Execute(button.gameObject, press, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(button.gameObject, press, ExecuteEvents.pointerClickHandler);
            Assert.That(clicks, Is.Zero);
            await Click(button);
            Assert.That(clicks, Is.EqualTo(1));
            list.ScrollToBottom();
            await Frame();
            Assert.That(list.TryGetItemView(999, out _), Is.True);
        }

        [UnityTest]
        public IEnumerator UnfavoriteInDetailsRemovesFilteredCardOnReturn()
        {
            return Await(CheckFavorites());
        }

        private async Task CheckFavorites()
        {
            await _app.EnterAsync();
            await Route("Inventory");
            var inventory = _app.Pages.Current;
            var list = inventory.GetControl<ListView>("Pages/装备");
            await Click(Card(inventory, "Pages/装备", 1));
            await _app.WhenIdleAsync();
            await ClickAndWait(_app.Pages.Current, "Panel/Favorite");
            await ClickAndWait(_app.Pages.Current, "Panel/Back");
            await ClickAndWait(inventory, "Tabs/Favorites");
            await Frame();
            Assert.That(list.TryGetItemView(0, out _), Is.False);
            await Click(Card(inventory, "Pages/装备", 1));
            await _app.WhenIdleAsync();
            await ClickAndWait(_app.Pages.Current, "Panel/Favorite");
            await ClickAndWait(_app.Pages.Current, "Panel/Back");
            await Frame();
            Assert.That(_app.Pages.Current, Is.SameAs(inventory));
            Assert.That(list.TryGetItemView(1, out _), Is.False);
            Assert.That(await list.ScrollToAsync(1), Is.False);
            await ClickAndWait(inventory, "Tabs/Favorites");
            await Frame();
            Assert.That(list.TryGetItemView(1, out _), Is.True);
        }

        [UnityTest] public IEnumerator TabsComparisonSettingsAndTeamRestrictions() => Await(ContainersFlow());
        private async Task ContainersFlow()
        {
            await ClickAndWait(_app.Pages.Current, "Panel/Enter"); await Route("Inventory");
            var inventory = (InventoryView)_app.Pages.Current;
            await ClickAndWait(inventory, "Tabs/材料"); Assert.That(inventory.Tabs.CurrentName, Is.EqualTo("材料"));
            await ClickAndWait(inventory, "Tabs/装备");
            await Click(Card(inventory, "Pages/装备", 0));
            await _app.WhenIdleAsync();
            var item = _app.Pages.Current;
            await ClickAndWait(item, "Panel/Compare"); await ClickAndWait(item, "Panel/Compare");
            Assert.That(_app.Windows.Children.Count, Is.EqualTo(2)); Assert.That(item.GetControl<Button>("Panel/Compare").interactable, Is.False);
            var right = _app.Windows.Children[1];
            await ClickAndWait(_app.Windows.Children[0], "Panel/Close");
            Assert.That(item.GetControl<Button>("Panel/Compare").interactable, Is.True);
            await ClickAndWait(item, "Panel/Compare");
            var reopened = _app.Windows.Children.Single(card => card != right);
            Assert.That(reopened.GetControl<RectTransform>("Panel").anchoredPosition.x,
                Is.LessThan(right.GetControl<RectTransform>("Panel").anchoredPosition.x));
            await Route("Characters"); Assert.That(_app.Windows.Children, Is.Empty);
            await _app.BackAsync(); Assert.That(_app.Pages.Current, Is.SameAs(item));
            Assert.That(item.GetControl<Button>("Panel/Compare").interactable, Is.True);
            await ClickAndWait(item, "Panel/Compare"); await _app.BackAsync(); Assert.That(_app.Windows.Children, Is.Empty);
            await _app.BackAsync(); Assert.That(_app.Pages.Current, Is.SameAs(inventory));
            await _app.BackAsync(); Assert.That(inventory.IsCached, Is.True);
            await Route("Inventory"); Assert.That(_app.Pages.Current, Is.SameAs(inventory));
            Assert.That(inventory.Tabs.CurrentName, Is.EqualTo("装备"));
            await _app.OpenItemAsync(1); Assert.That(_app.Pages.Current, Is.SameAs(item));
            Assert.That(item.GetControl<Text>("Panel/Title").text, Is.EqualTo(ClientStore.Items[1]));
            await _app.BackAsync();
            await Route("Settings"); var settings = (SettingsView)_app.Modals.Current;
            await ClickAndWait(settings, "Panel/Pages/画面/Graphics"); var graphics = _app.Modals.Current;
            graphics.GetControl<Dropdown>("Panel/Quality").value = 0;
            await ClickAndWait(graphics, "Panel/Close"); Assert.That(_app.Modals.Current, Is.SameAs(settings));
            await ClickAndWait(settings, "Panel/Tabs/演出"); settings.GetControl<Toggle>("Panel/Pages/演出/Motion").isOn = false;
            Assert.That(_app.Store.State.FullMotion, Is.False);
            await Click(settings, "Panel/Defaults"); await WaitFor<ConfirmView>(); await ClickAndWait(_app.Modals.Current, "Panel/Yes");
            Assert.That(_app.Store.State.FullMotion, Is.True); Assert.That(_app.Store.State.Quality, Is.EqualTo(2));
            await ClickAndWait(settings, "Panel/Close"); await Route("Team"); var team = _app.Pages.Current;
            team.GetControl<Dropdown>("Slots/S2/Hero").value = 1;
            Assert.That(team.GetControl<Button>("Slots/S2/Assign").interactable, Is.False);
            team.GetControl<Dropdown>("Slots/S2/Hero").value = 3;
            await ClickAndWait(team, "Slots/S2/Assign"); Assert.That(_app.Store.State.Team[2], Is.EqualTo(2));
        }
        [UnityTest] public IEnumerator ActualSourceAndSettingsSelectDifferentAnimations() => Await(AnimationBranches());
        private async Task AnimationBranches()
        {
            await _app.EnterAsync();
            await _app.OpenAsync("Shop");
            var originalShop = _app.Pages.Current;
            var inventoryEntry = await SamplePageEntry<InventoryView>("Inventory");
            Assert.That(inventoryEntry.phase, Is.EqualTo(TransitionPhase.PushEnter));
            Assert.That(inventoryEntry.x, Is.LessThan(0));

            var shopReturn = await SamplePageEntry<ShopView>("Shop");
            Assert.That(_app.Pages.Current, Is.SameAs(originalShop));
            Assert.That(shopReturn.phase, Is.EqualTo(TransitionPhase.PopEnter));
            Assert.That(shopReturn.x, Is.LessThan(0));

            await _app.OpenAsync("Home");
            await _app.OpenAsync("Inventory");
            var shopEntry = await SamplePageEntry<ShopView>("Shop");
            Assert.That(shopEntry.phase, Is.EqualTo(TransitionPhase.PushEnter));
            Assert.That(shopEntry.x, Is.GreaterThan(0));
            await _app.OpenPurchaseAsync(0);
            var reward = _app.RewardAsync("购买奖励"); await WaitForAnimation();
            Assert.That(_app.Modals.Children.OfType<RewardView>().Last().GetControl<PlayableDirector>("Transitions/Enter").state == PlayState.Playing, Is.True);
            await reward; await _app.BackAsync(); await _app.BackAsync(); await _app.OpenAsync("Quests");
            reward = _app.RewardAsync("任务奖励"); await WaitForAnimation();
            Assert.That(_app.Modals.Children.OfType<RewardView>().Last().GetControl<PlayableDirector>("Transitions/Enter").playableGraph.IsValid(), Is.False);
            await reward; await _app.BackAsync(); await _app.OpenAsync("Shop"); await _app.OpenPurchaseAsync(0);
            _app.Store.Change(s => s.FullMotion = false);
            reward = _app.RewardAsync("简化购买奖励"); await WaitForAnimation();
            Assert.That(_app.Modals.Children.OfType<RewardView>().Last().GetControl<PlayableDirector>("Transitions/Enter").playableGraph.IsValid(), Is.False);
            await reward;
        }
        private async Task<(TransitionPhase phase, float x)> SamplePageEntry<T>(string route) where T : class, IUINode
        {
            var opening = _app.OpenAsync(route);
            (TransitionPhase phase, float x)? sample = null;
            while (!opening.IsCompleted)
            {
                var page = _app.Pages.Children.OfType<T>().SingleOrDefault();
                if (page?.TransitionState is { Stage: TransitionStage.Playing, Progress: > .05f } state && state.Context.Entering)
                {
                    sample = (state.Context.Phase, page.GetRoot().anchoredPosition.x);
                    break;
                }
                await Frame();
            }
            await opening;
            Assert.That(sample.HasValue, Is.True, $"No entry animation sampled for {route}.");
            return sample.Value;
        }

        private async Task WaitForAnimation()
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 10;
            while (!_app.Modals.Children.OfType<RewardView>().Any(n => n.TransitionState?.Stage == TransitionStage.Playing && n.TransitionState.Progress > .05))
            { Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "Reward animation was not sampled."); await Frame(); }
        }
    }
}

