using UINode = global::UIFramework.UINode;
using EngineUI = global::UIFramework.Unity;
using System;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UIFramework;
using UIFramework.Unity;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Unity;

[assembly: GlobalViewModelProviderAttribute(typeof(MvvmWebSample.SampleGlobals))]
[assembly: BindingTargetProvider(typeof(MvvmWebSample.SampleTargets))]

namespace MvvmWebSample
{
    [ViewModel] public class PlayerVm : IDisposable
    {
        [FieldNotify] public int Id { get; set; }
        [FieldNotify] public int Gold { get; set; }
        [FieldNotify(nameof(Gold))] public bool CanBuy => Gold >= 10;
        [FieldNotify] public PlayerVm Selected { get; set; }
        [FieldNotify] public ObservableCollection<PlayerVm> Items { get; set; } = new ObservableCollection<PlayerVm>();
        [Command(CanExecute = nameof(CanBuy))] public void Buy() => Gold -= 10;
        [Command] public void Spend(int amount) => Gold -= amount;
        public Func<Task> CloseView { get; set; }
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
        [Command] public Task Close() => CloseView();
        [Command] public async Task Wait(CancellationToken token) { await Task.Yield(); token.ThrowIfCancellationRequested(); }
    }
    public sealed class PlayerAsset : GlobalViewModel
    { [SerializeField] private int gold; [FieldNotify] public int Gold { get => gold; set => gold = value; } }
    public sealed class SampleGlobals : IGlobalViewModelProvider
    {
        public static PlayerAsset Template;
        private readonly GlobalViewModelProvider _provider = new GlobalViewModelProvider(new[] { Template });
        public System.Collections.Generic.IReadOnlyDictionary<string, object> ViewModels => _provider.ViewModels;
        public IViewModelAssets Assets => _provider.Assets;
    }
    public sealed class SamplePresentation { public float Delay; public bool Visible; public int Count; public Vector2 Request; }
    public sealed class SampleTargets : IBindingTargetProvider
    {
        public System.Collections.Generic.IEnumerable<BindingTargetDefinition> GetTargets()
        {
            yield return BindingTargetDefinition.Create<SamplePresentation, float>("Delay", t => t.Delay, (t,v) => t.Delay = v);
            yield return BindingTargetDefinition.Create<SamplePresentation, bool>("Visible", t => t.Visible, (t,v) => t.Visible = v);
            yield return BindingTargetDefinition.Create<SamplePresentation, int>("Count", t => t.Count, (t,v) => t.Count = v);
            yield return BindingTargetDefinition.Create<SamplePresentation, Vector2>("Request", t => t.Request, (t,v) => t.Request = v);
        }
    }
    internal sealed class Views : IUIResourceLoader, IUIResource
    {
        public EngineUI.UIHost Host;
        public Task<IUIResource> LoadAsync(string path, CancellationToken token) => Task.FromResult<IUIResource>(this);
        public IUIElement Instantiate(IUIElement mount)
        { var go = new GameObject("Dialog", typeof(RectTransform), typeof(Confirm)); var rect = (RectTransform)go.transform; rect.SetParent(((EngineUI.UIElement)mount).Rect, false); return new EngineUI.UIElement(Host, rect, true); }
        public void Dispose() { }
    }
    public sealed class MvvmWebClient : MonoBehaviour
    {
        [DllImport("__Internal")] private static extern void MvvmReport(int passed, string message);
        private Task _work;
        private int _checks;
        private void Start() => _work = Run();
        private void Update()
        {
            if (!_work.IsCompleted) return; enabled = false;
            try { _work.GetAwaiter().GetResult(); MvvmReport(_checks, "passed"); }
            catch (Exception error) { Debug.LogException(error); MvvmReport(0, error.ToString()); }
        }
        private void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); _checks++; Debug.Log("MVVM CHECK " + _checks + ": " + message); }
        private async Task Run()
        {
            var asset = ScriptableObject.CreateInstance<PlayerAsset>();
            asset.name = "SharedPlayer"; asset.Gold = 42; SampleGlobals.Template = asset;
            var canvas = new GameObject("Canvas", typeof(Canvas)); canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var events = new GameObject("Events", typeof(EventSystem)); var views = new Views(); var ui = EngineUI.UI.Create(canvas.GetComponent<Canvas>(), events.GetComponent<EventSystem>(), views); views.Host = (EngineUI.UIHost)ui.Host;
            var runtime = ui.GetMvvm(); var node = new UINode(); await node.AttachAsync(ui.Root, "Bindings", initiallyVisible: true);
            var vm = node.CreateViewModel<PlayerVm>("Player"); vm.Gold = 100; var label = new GameObject("Gold", typeof(RectTransform), typeof(Text)).GetComponent<Text>(); label.transform.SetParent(canvas.transform);
            node.Bind("Player.Gold", label.Bindable().Text, new BindingOptions { Convert = Converters.Find("MvvmWebSample.TextConversions.Gold") });
            Check(label.text == "Gold 100", "Woven getter/converter");
            var host = (EngineUI.UIHost)ui.Host;
            await host.NextFrameAsync();
            vm.Gold = 79; vm.Gold = 80;
            await host.NextFrameAsync();
            Check(label.text == "Gold 80", "End-of-frame notification");
            var button = new GameObject("Buy", typeof(RectTransform), typeof(Button)).GetComponent<Button>(); node.BindCommand("Player.Buy", button.Bindable().Click); button.onClick.Invoke(); Check(vm.Gold == 70, "Command dispatch"); vm.Gold = 0; Check(!button.interactable, "Computed CanExecute");
            var slider = new GameObject("Amount", typeof(RectTransform), typeof(Slider)).GetComponent<Slider>(); slider.maxValue = 100;
            node.Bind("Player.Gold", slider.Bindable().Value, new BindingOptions { Mode = BindingMode.TwoWay, Convert = Converters.Find("IntToFloat"), ConvertBack = Converters.Find("FloatToInt") }); slider.value = 25; Check(vm.Gold == 25, "Two-way write");
            await host.NextFrameAsync();
            node.PauseBinding(nameof(PlayerVm.Gold)); vm.Gold = 55; slider.value = 8;
            Check(vm.Gold == 55 && label.text == "Gold 25", "Paused property group blocks both directions");
            node.ResumeBinding("Player.Gold"); Check(label.text == "Gold 55" && slider.value == 55, "Resume latest VM value");
            var nested = new GameObject("Selected", typeof(RectTransform), typeof(Text)).GetComponent<Text>(); vm.Selected = new PlayerVm { Gold = 3 };
            node.Bind("Player.Selected.Gold", nested.Bindable().Text, new BindingOptions { UpdateTiming = BindingUpdateTiming.Immediate, Convert = Converters.Find("FormatNumber"), HasNullValue = true, NullValue = "none" }); vm.Selected = new PlayerVm { Gold = 7 }; Check(nested.text == "7", "Nested replacement"); vm.Selected = null; Check(nested.text == "none", "Null presentation");
            var clone = runtime.GetGlobalViewModel<PlayerAsset>("SharedPlayer"); Check(clone != asset && clone.Gold == 42, "Asset clone"); Check(ReferenceEquals(clone, runtime.GetGlobalViewModel<PlayerAsset>("SharedPlayer")), "Shared identity"); clone.Gold = 9; Check(asset.Gold == 42, "Original unchanged");
            var described = ((IMvvmObject)(object)vm).Describe(); Check(Array.Exists(described, p => p.Name == "Gold" && p.Observable), "Generated metadata");
            await ((IMvvmObject)(object)vm).Execute("Wait", null, default); Check(true, "Async command");
            var presentation = new SamplePresentation();
            var definitions = BindingTargetRegistry.Members(typeof(SamplePresentation));
            Check(definitions.Count == 4, "Preserved custom target provider");
            using (var target = BindingTargetRegistry.Find(typeof(SamplePresentation), "Request").CreateTarget(presentation)) { target.Write(new Vector2(3, 4)); Check(presentation.Request == new Vector2(3, 4), "Strong typed struct target"); }
            using (var enabled = label.Bindable().Enabled) { enabled.Write(false); Check(!label.enabled, "Inherited Behaviour enabled target"); enabled.Write(true); }
            var spend = new GameObject("Spend", typeof(RectTransform), typeof(Button)).GetComponent<Button>();
            node.BindCommand("Player.Spend", spend.Bindable().Click, new CommandBindingOptions { Mode = CommandParameterMode.Constant, ConstantText = "5" }); vm.Gold = 40; spend.onClick.Invoke(); Check(vm.Gold == 35, "Configured constant command parameter");
            var dynamicSpend = new GameObject("DynamicSpend", typeof(RectTransform), typeof(Button)).GetComponent<Button>(); vm.Selected = new PlayerVm { Gold = 2 };
            node.BindCommand("Player.Spend", dynamicSpend.Bindable().Click, new CommandBindingOptions { ParameterPath = "Player.Selected.Gold" }); vm.Selected = new PlayerVm { Gold = 3 }; dynamicSpend.onClick.Invoke(); Check(vm.Gold == 32, "Latest nested command parameter");
            var listMount = new GameObject("List", typeof(RectTransform), typeof(ScrollRect), typeof(ListView), typeof(MvvmBindings));
            listMount.transform.SetParent(canvas.transform, false);
            ((RectTransform)listMount.transform).sizeDelta = new Vector2(240, 120);
            var content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(listMount.transform, false);
            listMount.GetComponent<ScrollRect>().content = content;
            var list = listMount.GetComponent<ListView>();
            var itemTemplate = new GameObject("Item", typeof(RectTransform), typeof(Text), typeof(MvvmBindings));
            itemTemplate.SetActive(false);
            itemTemplate.GetComponent<MvvmBindings>().Bindings.Add(new ViewBindingData
            {
                Target = itemTemplate.GetComponent<Text>(), Source = "Item.Gold", Converter = "FormatNumber"
            });
            list.RowPrefab = (RectTransform)itemTemplate.transform;
            var bindings = listMount.GetComponent<MvvmBindings>();
            bindings.Bindings.Add(new ViewBindingData { Kind = ViewBindingKind.Collection, Target = list, Source = "Player.Items" });
            bindings.Apply(node);
            vm.Items.Add(new PlayerVm { Id = 1, Gold = 11 });
            vm.Items.Add(new PlayerVm { Id = 2, Gold = 22 });
            runtime.FlushBindings();
            vm.Items.Move(0, 1);
            runtime.FlushBindings();
            Check(content.childCount == 2 && list.TryGetItemView(2, out var first) && list.TryGetItemView(1, out var second)
                && first.GetRoot().GetComponent<Text>().text == "22" && first.GetRoot().anchoredPosition.y > second.GetRoot().anchoredPosition.y,
                "ListView move preserves item identity and display order");
            vm.Items.Clear();
            runtime.FlushBindings();
            Check(!list.TryGetItemView(1, out _) && !list.TryGetItemView(2, out _) && content.GetComponentsInChildren<Text>().Length == 0,
                "ListView reset hides reusable rows");
            UnityEngine.Object.Destroy(itemTemplate);
            var mount = new GameObject("Dialogs", typeof(RectTransform)); mount.transform.SetParent(canvas.transform); ui.Register<Confirm>("Dialog");
            var dialogs = await ui.Root.CreateContainerAsync<ModalContainerNode>("Dialogs", (RectTransform)mount.transform);
            var answer = dialogs.ShowDialogAsync<Confirm, bool>(playAnimation: false);
            while (dialogs.Current == null && !answer.IsCompleted)
                await host.NextFrameAsync();
            if (dialogs.Current is Confirm confirm) confirm.Complete(true);
            Check(await answer && dialogs.Current == null, "Deferred dialog result and cleanup");
            var window = new UINode(); await window.AttachAsync(ui.Root, "ClosingWindow", initiallyVisible: true);
            var closing = window.CreateViewModel<PlayerVm>("Dialog");
            closing.CloseView = async () =>
            {
                await window.DisposeAsync();
                Check(window.State == NodeState.Disposed && closing.Disposals == 0, "Command awaited its own window close");
                await Task.Yield(); Check(closing.Disposals == 0, "VM retained through command continuation");
            };
            var closeButton = new GameObject("Close", typeof(RectTransform), typeof(Button)).GetComponent<Button>();
            window.BindCommand("Dialog.Close", closeButton.Bindable().Click); closeButton.onClick.Invoke();
            await runtime.WhenIdleAsync(); Check(closing.Disposals == 1, "Deferred VM release observed");
            await ui.DisposeAsync(); UnityEngine.Object.Destroy(asset); Check(runtime.IsDisposed, "Cleanup");
        }
    }
}
