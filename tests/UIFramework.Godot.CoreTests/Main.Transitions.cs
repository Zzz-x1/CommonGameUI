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
            Player = AddPlayer(this.GetRoot());
        }

        internal static AnimationPlayer AddPlayer(Control root)
        {
            var player = new AnimationPlayer { Name = "Animator" };
            root.AddChild(player);
            using var clips = new AnimationLibrary();
            using var clip = new Animation { Length = 30 };
            clips.AddAnimation("reveal", clip);
            player.AddAnimationLibrary("", clips);
            return player;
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
        bool sourceLocked = false, returnedToBag = false;
        var shared = Effects.Async(context =>
        {
            sourceLocked = context.Source == bag.View && bag.View.GetControl<Button>("MaterialsButton") == icon && !bag.View.IsInteractive;
            arrivals++;
            return hold.Task;
        });
        var pair = Effects.Pair(
            open: Effects.Group(enter: Native.Animation("Animator", "reveal", "reveal", _ => cleanups++), shared: shared),
            close: Effects.Group(shared: Effects.Async(context =>
            {
                returnedToBag = context.Target == bag.View && bag.View.GetControl<Button>("MaterialsButton") == icon && context.Source == detail;
                returns++;
                return Task.CompletedTask;
            })));

        var opening = pages.PushAsync(item, transition: pair);
        while (arrivals == 0 && !opening.IsCompleted)
            await host.NextFrameAsync();
        if (opening.IsCompleted) opening.GetResult();
        try
        {
            Check(sourceLocked && detail.Player.IsPlaying() && !detail.IsInteractive, "Animation was not staged with input locked");
            detail.Player.Stop(keepState: true);
            await host.NextFrameAsync();
            await host.NextFrameAsync();
            Check(cleanups == 0 && !opening.IsCompleted, "Native stop released a pending group");
        }
        finally
        {
            hold.TrySetResult(true);
        }
        await opening;
        Check(cleanups == 1 && detail.IsInteractive, "Early stop did not complete normally");
        await pages.PopAsync();
        Check(returns == 1 && returnedToBag && bag.View.IsInteractive, "Missing return or input protection leak");

        detail = new AnimatedItem();
        hold = new TaskCompletionSource<bool>();
        using var cancellation = new CancellationTokenSource();
        var canceled = pages.PushAsync(item, cancellation.Token, transition: pair);
        while (arrivals < 2 && !canceled.IsCompleted)
            await host.NextFrameAsync();
        cancellation.Cancel();
        while (detail.Player.IsPlaying() && !canceled.IsCompleted)
            await host.NextFrameAsync();
        bool heldDuringCancel = !canceled.IsCompleted && cleanups == 1;
        hold.SetResult(true);
        Check(heldDuringCancel, "Cancellation released the page before shared playback stopped");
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
        var cleanupFailure = new InvalidOperationException("Native cleanup failed");
        int sharedCleanups = 0;
        bool failed = false;
        var broken = Effects.Group(
            enter: Native.Animation("Animator", "reveal", "reveal", _ =>
            {
                cleanups++;
                throw cleanupFailure;
            }),
            shared: Effects.Async(_ =>
            {
                failed = true;
                return Task.FromException(original);
            }, _ => sharedCleanups++));
        var pending = pages.PushAsync(item, transition: broken);
        while (!failed && !pending.IsCompleted)
            await host.NextFrameAsync();
        bool stillPlaying = _errors.Count == 1 && _errors[0] == original && !pending.IsCompleted &&
            !detail.IsInteractive && cleanups == 2 && detail.Player.IsPlaying();
        if (GodotObject.IsInstanceValid(detail.Player)) detail.Player.Stop(keepState: true);
        await pending;
        Check(stillPlaying, "A shared error stopped the independent native player");
        Check(_errors.Count == 2 && _errors[0] == original && _errors[1] == cleanupFailure, "Unexpected group failure reports");
        _errors.Clear();
        Check(cleanups == 3 && sharedCleanups == 1, "A native cleanup failure skipped sibling cleanup");
        Check(pages.Current == detail && detail.IsInteractive, "Optional effect failure blocked entry");
        await pages.PopAsync(transition: Effects.None);
        Check(bag.View.IsInteractive, "Return did not restore input");

        var player = AnimatedItem.AddPlayer(bag.View.GetControl<Control>("Body/Materials"));
        var animation = Native.Animation("Animator", "reveal", "reveal", _ => cleanups++);
        hold = new TaskCompletionSource<bool>();
        var child = bag.View.Tabs.SwitchAsync("Materials",
            transition: Effects.Group(enter: animation, shared: Effects.Async(_ =>
            {
                arrivals++;
                return hold.Task;
            })));
        while (arrivals < 3 && !child.IsCompleted)
            await host.NextFrameAsync();
        if (child.IsCompleted) child.GetResult();
        bool childRestored = false;
        var pop = pages.PopAsync(transition: Effects.Async(_ =>
        {
            childRestored = cleanups == 4 && bag.View.Tabs.CurrentName == "Equipment";
            return Task.CompletedTask;
        }));
        await host.NextFrameAsync();
        await host.NextFrameAsync();
        bool heldDuringPop = !pop.IsCompleted && cleanups == 3;
        hold.SetResult(true);
        Check(heldDuringPop, "A pending child writer lost its page");
        try
        {
            await child;
            throw new InvalidOperationException("Child committed during parent exit");
        }
        catch (OperationCanceledException)
        {
            Check(cleanups == 4, "Child cleanup did not run exactly once");
        }
        await pop;
        Check(childRestored && _errors.Count == 0, "Parent exited before child rollback");
    }
}
