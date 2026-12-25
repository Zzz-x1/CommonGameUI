using Transitions = global::UIFramework.Transitions;
using UINode = global::UIFramework.UINode;
using EngineUI = global::UIFramework.Unity;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UIFramework;
using UIFramework.Unity;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Unity;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarCourt.UnityDemo
{
    public sealed class UnityClient : MonoBehaviour
    {
        public Canvas Canvas;
        public EventSystem Events;
        public RectTransform PageMount, WindowMount, ModalMount;
        public Text Wallet;
        public GameObject Navigation;
        public string SaveFile = "unity-client-save.json";
        public static UnityClient Instance { get; private set; }
        public UIContext UI { get; private set; }
        public StackContainerNode Pages { get; private set; }
        internal CompareView.Slide CardSlide { get; private set; }
        public PanelContainerNode Windows { get; private set; }
        public ModalContainerNode Modals { get; private set; }
        public ClientStore Store { get; private set; }
        public LobbyView Home { get; private set; }
        private UIResourceLease _lobby;
        public bool Busy { get; private set; }
        public Task Ready { get; private set; }
        public Task WhenIdleAsync() => Task.WhenAll(Task.WhenAll(_tasks.ToArray()), UI.WhenMvvmIdleAsync());
        private readonly List<Task> _tasks = new List<Task>();
        public ClientPlayerVm PlayerVm { get; private set; }
        private void Awake() { Instance = this; Application.runInBackground = true; }
        private void Start() { Ready = InitializeAsync(); Track(Ready); }
        public void Track(Task task) => _tasks.Add(task);
        private void Update()
        {
            for (int i = _tasks.Count - 1; i >= 0; i--)
                if (_tasks[i].IsCompleted)
                {
                    var completed = _tasks[i]; _tasks.RemoveAt(i);
                    completed.GetAwaiter().GetResult();
                }
            if (!Busy && Input.GetKeyDown(KeyCode.Escape)) Track(BackAsync());
        }
        private async Task InitializeAsync()
        {
            Store = new ClientStore(Path.Combine(Application.persistentDataPath, SaveFile));
            UI = EngineUI.UI.Create(Canvas, Events);
            PlayerVm = UI.GetGlobalViewModel<ClientPlayerVm>("Player");
            UI.BindLifetime(gameObject.scene);
            UI.Register<LoginView>("UI/Login"); UI.Register<LobbyView>("UI/Lobby");
            UI.Register<InventoryView>("UI/Inventory", cacheMode: NodeCacheMode.KeepAlive); UI.Register<ItemView>("UI/Item", cacheMode: NodeCacheMode.KeepAlive);
            UI.Register<CharactersView>("UI/Characters"); UI.Register<HeroView>("UI/Hero");
            UI.Register<ShopView>("UI/Shop"); UI.Register<TeamView>("UI/Team");
            UI.Register<QuestsView>("UI/Quests"); UI.Register<SettingsView>("UI/Settings");
            UI.Register<GraphicsView>("UI/Graphics"); UI.Register<RewardView>("UI/Reward");
            CardSlide = new CompareView.Slide();
            UI.Register<PurchaseView>("UI/Purchase");
            UI.Register<ConfirmView>("UI/Confirm", cacheMode: NodeCacheMode.KeepAlive);
            Pages = await UI.Root.CreateContainerAsync<StackContainerNode>("Client", PageMount);
            Windows = await UI.Root.CreateContainerAsync<PanelContainerNode>("Comparison", WindowMount);
            Modals = await UI.Root.CreateContainerAsync<ModalContainerNode>("Dialogs", ModalMount);
            Pages.DefaultTransition = ClientTransitions.Page();
            Modals.DefaultTransition = EngineUI.Transitions.ScaleFade(targetPath: "Panel");
            UI.DefaultBackdropFactory = EngineUI.Backdrops.Dim(Track, duration: .2);
            foreach (var button in Navigation.GetComponentsInChildren<Button>(true))
            {
                var route = button.name;
                button.onClick.AddListener(() => Track(OpenAsync(route)));
            }
            Navigation.SetActive(false);
            var wallet = new WalletNode(); await wallet.AttachToAsync(UI.Root, "Wallet", Wallet.rectTransform);
            wallet.Bind("Player.Wallet", Wallet.Bindable().Text);
            _lobby = await UI.PreloadAsync<LobbyView>();
            _lobby.PrewarmInstance();
            await Pages.PushAsync<LoginView>();
        }
        public Task RunAsync(IUINode owner, Func<Task> action) => RunAsync(async () =>
        {
            var display = (EngineUI.UIElement)owner.Element;
            var focus = owner.Context.Host.CaptureFocus();
            display.SetInteractive(false);
            try { await action(); }
            finally
            {
                if (owner.State == NodeState.Ready)
                { display.SetInteractive(owner.IsInteractive); if (focus != null && owner.IsInteractive) owner.Context.Host.TryFocus(display, focus); }
            }
        });
        private async Task RunAsync(Func<Task> action)
        {
            if (Busy) throw new InvalidOperationException("A client operation is still running.");
            Busy = true;
            var inputs = Navigation.GetComponent<CanvasGroup>();
            inputs.interactable = false; inputs.blocksRaycasts = false;
            try { await action(); }
            finally { inputs.interactable = true; inputs.blocksRaycasts = true; Busy = false; }
        }
        public Task EnterAsync() => RunAsync(async () =>
        {
            Home = await Pages.PushAsync<LobbyView>();
            _lobby.Dispose();
            Navigation.SetActive(true);
        });
        public Task OpenAsync(string route) => RunAsync(async () =>
        {
            if (route == "Settings") { await Modals.OpenAsync<SettingsView>(); return; }
            if (Windows.Children.Count > 0)
            {
                await CloseComparisonsAsync();
                ((ItemView)Pages.Current).RefreshComparison();
            }
            if (route == "Home") { if (!ReferenceEquals(Pages.Current, Home)) await Pages.PopToAsync(Home); return; }
            if (Pages.Current.GetType().Name == route + "View") return;
            switch (route)
            {
                case "Inventory": await Pages.PushAsync<InventoryView>(); break;
                case "Characters": await Pages.PushAsync<CharactersView>(); break;
                case "Shop": await Pages.PushAsync<ShopView>(); break;
                case "Team": await Pages.PushAsync<TeamView>(); break;
                case "Quests": await Pages.PushAsync<QuestsView>(); break;
                default: throw new ArgumentOutOfRangeException(nameof(route), route, "Unknown route.");
            }
        });
        public Task RewardAsync(string text) => Modals.OpenAsync<RewardView>(text);
        public Task OpenItemAsync(int id) => RunAsync(async () => { await Pages.PushAsync<ItemView>(id); });
        public Task OpenHeroAsync(int id) => RunAsync(async () => { await Pages.PushAsync<HeroView>(id); });
        public Task OpenPurchaseAsync(int id) => RunAsync(async () => { await Modals.OpenAsync<PurchaseView>(id); });
        public Task CompareAsync(int id) => RunAsync(async () =>
        {
            var position = Windows.Children.Cast<CompareView.Card>().Any(card => card.Parameters.Position == 0) ? 1 : 0;
            await Windows.OpenAsync(CompareView.Definition, new CompareArgs(id, position));
            ((ItemView)Pages.Current).RefreshComparison();
        });
        private Task CloseComparisonsAsync()
        {
            return Task.WhenAll(Windows.Children.Cast<CompareView.Card>().Select(async card => await Windows.CloseAsync(card.Self)));
        }

        public Task CloseComparisonAsync(WindowRef view) => RunAsync(async () =>
        {
            await Windows.CloseAsync(view);
            ((ItemView)Pages.Current).RefreshComparison();
        });
        public Task<bool> AskAsync(string text) => Modals.ShowDialogAsync<ConfirmView, bool>(text);
        public Task BackAsync() => RunAsync(async () =>
        {
            if (Modals.Current != null) { await Modals.RequestDismissAsync(); return; }
            if (Windows.Children.Count > 0)
            { await CloseComparisonsAsync(); ((ItemView)Pages.Current).RefreshComparison(); return; }
            if (!ReferenceEquals(Pages.Current, Home) && !(Pages.Current is LoginView)) { await Pages.PopAsync(playAnimation: true); return; }
            if (ReferenceEquals(Pages.Current, Home) && await AskAsync("返回标题？本地档案已保存。"))
            { await Pages.PopAsync(playAnimation: true); Navigation.SetActive(false); }
        });
        private sealed class WalletNode : UINode { protected override bool InitiallyVisible => true; }
        public async Task ShutdownAsync()
        {
            await Task.WhenAll(_tasks.ToArray());
            await UI.DisposeAsync();
            UI = null;
        }
    }
}
