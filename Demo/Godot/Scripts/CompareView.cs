using Godot;
using UIFramework;
using UIFramework.Godot;

namespace HierarchyDemo;

public sealed class CompareView : WindowView<CompareArgs>
{
    public static readonly Window<CompareView, CompareArgs> Card =
        new("res://Scenes/Client/Compare.tscn", windowMode: WindowInstanceMode.Multiple);

    protected override void OnCreate()
    {
        BindClick("Card/Close", CloseAsync);
    }

    protected override void OnSetArgs(CompareArgs args)
    {
        var card = this.GetControl<Control>("Card");
        card.AnchorLeft += args.Position * .33f;
        card.AnchorRight += args.Position * .33f;
        var item = Catalog.Item(args.Item);
        card.GetNode<TextureRect>("Icon").Texture = GD.Load<Texture2D>($"res://Assets/Items/{item.Icon}.svg");
        card.GetNode<Label>("Info").Text = $"{item.Name}\n属性 +{item.Power}\n持有 {DemoApp.Instance.Store.State.Inventory[item.Id]}";
    }

    private async Task CloseAsync()
    {
        await CloseSelfAsync();
        if (DemoApp.Instance.Shell.Pages.Current is ItemDetailsView item)
            item.Refresh();
    }
}
