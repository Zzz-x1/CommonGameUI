using Transitions = global::UIFramework.Transitions;
using UINode = global::UIFramework.UINode;
using EngineUI = global::UIFramework.Godot;
using Godot;
using UIFramework;
using UIFramework.Godot;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Godot;

namespace HierarchyDemo
{
[UIResource("res://Scenes/Client/ItemDetails.tscn", CacheMode = NodeCacheMode.KeepAlive)]
public partial class ItemDetailsView : EngineUI.UINode<string>
{
    [Export(PropertyHint.Range, "0,5,0.01,or_greater,suffix:s")]
    public double PartnerDurationSeconds { get; set; }

    private DemoApp App => DemoApp.Instance;
    private Control Root => ((EngineUI.UIElement)Element!).Control;

    protected override Task OnInitializeAsync(CancellationToken token)
    {
        Transition = Transitions.Select(c => c.Source is InventoryView || c.Target is InventoryView ? new ItemPartnerTransition() : EngineUI.Transitions.SlideHorizontal(.24));
        Root.GetNode<Button>("Favorite").Pressed += Favorite;
        Root.GetNode<Button>("Compare").Pressed += Compare;
        var vm = this.CreateViewModel<ClientItemVm>("Item"); vm.Initialize(App.Store, Parameters);
        var item = vm.AsSource();
        var bind = this.GetBinder();
        bind.Text(Root.GetNode<Label>("Name"), item.Name);
        bind.Text(Root.GetNode<Label>("Description"), item.Description);
        bind.Text(Root.GetNode<Label>("Count"), item.Count);
        this.Bind("Item.Icon", Root.GetNode<TextureRect>("Icon").Bindable().Texture);
        Refresh();
        return Task.CompletedTask;
    }

    protected override Task OnEnteringAsync(LifecycleContext context, CancellationToken token)
    {
        this.GetViewModel<ClientItemVm>("Item").SelectItem(Parameters);
        Refresh();
        return Task.CompletedTask;
    }

    private void Favorite()
    {
        App.Store.Favorite(Parameters);
        Refresh();
    }

    private void Compare() => App.Track(CompareAsync());
    public async Task CompareAsync()
    {
        if (App.Floating.Children.Count >= 2)
            throw new InvalidOperationException("对比最多两件装备。");
        if (App.Floating.Children.Count == 0)
            await App.Floating.OpenAsync(CompareView.Card, new CompareArgs(Parameters, 0));
        else
            await App.ModalAsync(new ModalArgs("Compare"));
        Refresh();
    }

    protected override void OnActivated(StateChangeContext context) => Refresh();
    public void Refresh()
    {
        var item = Catalog.Item(Parameters);
        Root.GetNode<Button>("Favorite").Text = App.Store.State.Favorites.Contains(Parameters) ? "取消收藏" : "收藏";
        Root.GetNode<Button>("Compare").Disabled = item.Power == 0 || App.Floating.Children.Count >= 2;
    }

}
}
