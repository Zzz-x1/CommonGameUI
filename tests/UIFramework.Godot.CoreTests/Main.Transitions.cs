using Godot;
using UIFramework;
using UIFramework.Godot;
using Effects = UIFramework.Transitions;
using Native = UIFramework.Godot.Transitions;

public partial class Main
{
    private sealed class AnimatedItem : WindowView
    {
        internal AnimationPlayer Player = null!;

        protected override void OnCreate()
        {
            Player = new AnimationPlayer { Name = "Animator" };
            this.GetRoot().AddChild(Player);
            using var clips = new AnimationLibrary();
            using var clip = new Animation { Length = 30 };
            clips.AddAnimation("reveal", clip);
            Player.AddAnimationLibrary("", clips);
        }
    }

    private async Task RunTransitions()
    {
        await using var ui = UI.Create(this, logger: this);
        var host = (UIHost)ui.Host;
        var pages = await ui.Root.CreateContainerAsync<StackContainerNode>("AnimationPages");
        var bag = await pages.PushAsync(new Window<InventoryView>("res://Inventory.tscn"));
        var icon = bag.View.GetControl<Button>("MaterialsButton");
        var detail = new AnimatedItem();
        var item = new Window<AnimatedItem>("res://Item.tscn", () => detail);
        var hold = new TaskCompletionSource<bool>();
        int cleanups = 0, arrivals = 0, returns = 0;
        var shared = Effects.Async(context =>
        {
            Check(context.Origin == icon && !bag.View.IsInteractive, "Missing or interactive source");
            arrivals++;
            return hold.Task;
        });
        var pair = Effects.Pair(
            open: Effects.Group(enter: Native.Animation("Animator", "reveal", "reveal", _ => cleanups++), shared: shared),
            close: Effects.Group(shared: Effects.Async(context =>
            {
                Check(context.Origin == icon && context.Target == bag.View, "Return lost its opening identity");
                returns++;
                return Task.CompletedTask;
            })));

        var opening = pages.PushAsync(item, transition: pair, origin: () => icon);
        while (arrivals == 0 && !opening.IsCompleted)
            await host.NextFrameAsync();
        if (opening.IsCompleted) opening.GetResult();
        Check(detail.Player.IsPlaying() && !detail.IsInteractive, "Animation was not staged");
        detail.Player.Stop(keepState: true);
        await host.NextFrameAsync();
        await host.NextFrameAsync();
        Check(cleanups == 0 && !opening.IsCompleted, "Native stop released a pending group");
        hold.SetResult(true);
        await opening;
        Check(cleanups == 1 && detail.IsInteractive, "Early stop did not complete normally");
        await pages.PopAsync();
        Check(returns == 1 && bag.View.IsInteractive, "Missing return or input protection leak");

        detail = new AnimatedItem();
        hold = new TaskCompletionSource<bool>();
        using var cancellation = new CancellationTokenSource();
        var canceled = pages.PushAsync(item, cancellation.Token, transition: pair, origin: () => icon);
        while (arrivals < 2 && !canceled.IsCompleted)
            await host.NextFrameAsync();
        cancellation.Cancel();
        while (detail.Player.IsPlaying() && !canceled.IsCompleted)
            await host.NextFrameAsync();
        Check(!canceled.IsCompleted && cleanups == 1, "Cancellation released the page before shared playback stopped");
        hold.SetResult(true);
        try
        {
            await canceled;
            throw new InvalidOperationException("Canceled push committed");
        }
        catch (OperationCanceledException)
        {
            Check(cleanups == 2 && bag.View.IsInteractive && pages.Current == bag.View, "Canceled player leaked state");
        }
        Check(_errors.Count == 0, "Unexpected native animation errors");
        detail = new AnimatedItem();
        var original = new InvalidOperationException("Shared effect failed");
        var broken = Effects.Group(
            enter: Native.Animation("Animator", "reveal", "reveal", _ => cleanups++),
            shared: Effects.Async(_ => Task.FromException(original)));
        try
        {
            await pages.PushAsync(item, transition: broken, origin: () => icon);
            throw new InvalidOperationException("Failed transition committed");
        }
        catch (InvalidOperationException error) when (ReferenceEquals(error, original))
        {
            Check(cleanups == 3 && pages.Current == bag.View && bag.View.IsInteractive, "Failed group corrupted the stack");
            Check(_errors.Count == 1 && _errors[0] == original, "Unexpected group failure reports");
            _errors.Clear();
        }
        await pages.PopAsync();
    }
}
