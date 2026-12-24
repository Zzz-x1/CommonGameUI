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

internal sealed class CardSlide : TransitionSystem<CardSlide.State, CardSlide.Settings>
{
    internal readonly record struct Settings(float DurationSeconds, float DistancePixels) : ITransitionTiming;

    internal struct State
    {
        internal Control? Card;
        internal float Left, Right, Direction;
        internal bool Entering;
    }

    public override void Prepare(in TransitionContext context, ref State state, in Settings args)
    {
        var view = (CompareView)context.Node;
        var card = view.GetControl<Control>("Card");
        state.Card = card;
        state.Left = card.OffsetLeft;
        state.Right = card.OffsetRight;
        state.Direction = view.Parameters.Position == 0 ? -1 : 1;
        state.Entering = context.Entering;
    }

    public override void Process(float progress, ref State state, in Settings args)
    {
        float t = state.Entering ? 1 - progress : progress;
        float offset = state.Direction * args.DistancePixels * Mathf.SmoothStep(0, 1, t);
        state.Card!.OffsetLeft = state.Left + offset;
        state.Card.OffsetRight = state.Right + offset;
    }

    public override void Cleanup(ref State state, in Settings args)
    {
        if (!GodotObject.IsInstanceValid(state.Card)) return;
        state.Card!.OffsetLeft = state.Left;
        state.Card.OffsetRight = state.Right;
    }
}
