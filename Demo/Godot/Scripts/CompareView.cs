using Godot;
using UIFramework;
using UIFramework.Godot;
using UIFramework.Mvvm;

namespace HierarchyDemo;

public sealed partial class CompareView : WindowView<CompareArgs>
{
    public static readonly Window<CompareView, CompareArgs> Card =
        new("res://Scenes/Client/Compare.tscn", windowMode: WindowInstanceMode.Multiple);

    protected override void OnCreate()
    {
        BindClick("Card/Close", CloseAsync);
        var args = this.ArgsSource();
        Bind.Apply(this.GetControl<Control>("Card"), args.Item, args.Position, ShowCard);
    }

    private static void ShowCard(Control card, string id, int position)
    {
        card.AnchorLeft += position * .33f;
        card.AnchorRight += position * .33f;
        var item = Catalog.Item(id);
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
