using Transitions = global::UIFramework.Transitions;
using UINode = global::UIFramework.UINode;
using EngineUI = global::UIFramework.Godot;
using Godot;
using UIFramework;
using UIFramework.Godot;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Godot;

namespace HierarchyDemo;
public sealed record ModalArgs(string Kind, int Id = 0, int Quantity = 1, string Text = "", IUINode? ReturnTo = null);
public sealed record RewardEntry(string Name, string Icon, int Count);
public sealed record PresentationArgs(string Text, int Hero = 0, RewardEntry[]? Rewards = null);
[ViewModel]
public readonly record struct CompareArgs(string Item, int Position);

public sealed class GoalDetails : WindowView<ModalArgs>
{
    internal static readonly UIFramework.Window<GoalDetails, ModalArgs> Definition = new("res://Scenes/Client/Goal.tscn");
    private static readonly UIFramework.Window<GoalReward> Reward = new("res://Scenes/Client/Reward.tscn");
    private static DemoApp App => DemoApp.Instance;

    protected override void OnCreate()
    {
        var leave = CreateInputGroup();
        BindClick("Center/Close", () => Self.CloseAsync(), protect: leave);
        BindClick("Center/Cancel", () => Self.CloseAsync(), protect: leave);
        BindDismiss(async _ => await Self.CloseAsync(), protect: leave);
        BindClick("Center/Confirm", ClaimAsync);
    }

    protected override void OnSetArgs(ModalArgs args)
    {
        bool achievement = args.Kind == "Achievements";
        var goal = (achievement ? Catalog.Achievements : Catalog.Tasks)[args.Id];
        var data = App.Store.State;
        this.GetControl<Label>("Center/Title").Text = goal.Name;
        this.GetControl<Label>("Center/Description").Text = $"目标：{ActionText(goal.Action)} {goal.Target} 次";
        this.GetControl<Label>("Center/Body").Text =
            $"进度：{Math.Min(data.Counts[goal.Action], goal.Target)}/{goal.Target}\n\n奖励：金币 × 200\n经验手记 × 2";
        this.GetControl<Button>("Center/Cancel").Text = "返回";
        var claim = this.GetControl<Button>("Center/Confirm");
        claim.Disabled = !App.Store.CanClaim(achievement, args.Id);
        claim.Text = data.Claimed.Contains($"{(achievement ? "a" : "t")}{args.Id}") ? "已领取" : "领取奖励";
    }

    protected override void OnActivated(StateChangeContext context)
    {
        var claim = this.GetControl<Button>("Center/Confirm");
        (claim.Disabled ? this.GetControl<Button>("Center/Close") : claim).GrabFocus();
    }

    private async Task ClaimAsync()
    {
        App.Store.ClaimGoal(Parameters.Kind == "Achievements", Parameters.Id);
        await Self.CloseAsync();
        await App.Modals.OpenAsync(Reward);
    }

    private static string ActionText(string action)
    {
        return action switch
        {
            "login" => "进入客户端",
            "purchase" => "购买商品",
            "equip" => "更换装备",
            "train" => "培养角色",
            "team" => "调整编队",
            "mail" => "领取邮件",
            "favorite" => "收藏物品",
            "profile" => "保存名片",
            "sign" => "星光签到",
            "stage" => "查看目的地",
            "activity" => "领取活动奖励",
            "friend" => "收藏好友",
            _ => throw new ArgumentException(action)
        };
    }
}

public sealed class GoalReward : WindowView
{
    protected override void OnCreate()
    {
        this.GetControl<Label>("Center/Result").Text = "目标奖励已领取";
        PresentationView.ShowCards(this, new RewardEntry[] { new("金币", "compass", 200), new("经验手记", Catalog.Item("mat6").Icon, 2) });
        BindClick("Center/Close", () => Self.CloseAsync());
        BindDismiss(async _ => await Self.CloseAsync());
    }

    protected override void OnActivated(StateChangeContext context)
    {
        this.GetControl<Button>("Center/Close").GrabFocus();
    }
}

public sealed record QuestionArgs(string Title, string Message, string Yes, string No);

public sealed class ClientQuestion : Dialog<QuestionArgs, bool>
{
    internal static readonly UIFramework.Window<ClientQuestion, QuestionArgs, bool> Definition = new("res://Scenes/Client/Goal.tscn");

    protected override void OnCreate()
    {
        BindClick("Center/Confirm", () => Complete(true));
        BindClick("Center/Cancel", () => Complete(false));
        BindClick("Center/Close", () => Complete(false));
        BindDismiss(source =>
        {
            if (source == DismissSource.Escape) Complete(false);
        });
    }

    protected override void OnActivated(StateChangeContext context)
    {
        this.GetControl<Button>("Center/Cancel").GrabFocus();
    }

    protected override void OnSetArgs(QuestionArgs args)
    {
        this.GetControl<Label>("Center/Title").Text = args.Title;
        this.GetControl<Label>("Center/Body").Text = args.Message;
        this.GetControl<Button>("Center/Confirm").Text = args.Yes;
        this.GetControl<Button>("Center/Cancel").Text = args.No;
    }
}

/// <summary>Project timeline orchestration. AnimationPlayer tracks contain presentation only.</summary>
public sealed class CinematicTransition : IUITransition
{
    public IUITransitionRun Create(TransitionContext context)
    {
        var root = ((EngineUI.UIElement)context.Element!).Control;
        var player = root.GetNode<AnimationPlayer>("AnimationPlayer");
        var originals = new Dictionary<(Godot.Node, string), Variant>();
        foreach (var clip in new[]
        {
            "enter",
            "exit"
        })
        {
            var animation = player.GetAnimation(clip);
            for (int i = 0; i < animation.GetTrackCount(); i++)
            {
                var path = animation.TrackGetPath(i).ToString().Split(':', 2);
                var node = root.GetNode(path[0]);
                var key = (node, path[1]);
                originals.TryAdd(key, node.Get(path[1]));
            }
        }

        var scaled = originals.Keys.Where(k => k.Item2 == "scale").Select(k => (Control)k.Item1).ToArray();
        foreach (var control in scaled)
            originals.TryAdd((control, "pivot_offset"), control.PivotOffset);
        player.SpeedScale = DemoApp.Instance.Store.State.FullMotion ? 1 : 5;
        CpuParticles2D? particles = null;
        if (context.Node is PresentationView)
        {
            particles = root.GetNode<CpuParticles2D>("Center/Particles");
        }

        var inner = EngineUI.Transitions.Animation("AnimationPlayer", "enter", "exit", _ =>
        {
            foreach (var pair in originals)
                pair.Key.Item1.Set(pair.Key.Item2, pair.Value);
        }).Create(context);
        return new Run(inner, root, player, context.Entering, particles, scaled, (EngineUI.UIHost)context.Node.Context.Host);
    }

    private sealed class Run(IUITransitionRun inner, Control root, AnimationPlayer player, bool entering, CpuParticles2D? particles, Control[] scaled, EngineUI.UIHost host) : IUITransitionRun
    {
        private readonly Color _color = root.Modulate;
        private CancellationToken _token;
        public async Task PlayAsync(CancellationToken token)
        {
            _token = token;
            token.ThrowIfCancellationRequested();
            // Keep layout active, but do not draw the authored end state while it settles.
            if (entering)
                root.Modulate = new Color(_color.R, _color.G, _color.B, 0);
            await host.NextFrameAsync();
            token.ThrowIfCancellationRequested();
            foreach (var control in scaled)
                control.PivotOffset = control.Size / 2;
            if (particles != null)
            {
                particles.Position = particles.GetParent<Control>().Size / 2;
                particles.Emitting = entering && DemoApp.Instance.Store.State.FullMotion;
            }
            if (entering)
                DemoApp.Instance.Gate(() => player.Advance(player.GetAnimation("enter").Length - player.CurrentAnimationPosition + .01));
            try
            {
                root.Modulate = _color;
                await inner.PlayAsync(token);
            }
            finally
            {
                if (entering && GodotObject.IsInstanceValid(DemoApp.Instance))
                    DemoApp.Instance.Gate(null);
            }
        }

        public void Restore()
        {
            try
            {
                if (!_token.IsCancellationRequested || GodotObject.IsInstanceValid(root)) root.Modulate = _color;
                if (particles != null && (!_token.IsCancellationRequested || GodotObject.IsInstanceValid(particles))) particles.Emitting = false;
            }
            finally { inner.Restore(); }
        }
    }
}
