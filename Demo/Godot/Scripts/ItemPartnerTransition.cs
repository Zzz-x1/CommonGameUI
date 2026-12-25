using EngineUI = global::UIFramework.Godot;
using Godot;
using UIFramework;
using UIFramework.Godot;
using UIFramework.Mvvm;

namespace HierarchyDemo;

// A project animation, deliberately built only on the existing Source/Target contract.
public sealed class ItemPartnerTransition : IUITransition
{
    private sealed class Run : IUITransitionRun
    {
        private readonly TransitionContext _context;
        private readonly Control _page, _mount;
        private readonly InventoryView _inventory;
        private readonly double _duration;
        private readonly Rect2 _origin;
        private readonly TextureRect _large;
        private readonly Color _pageColor, _largeColor;
        private readonly TextureRect _flying;
        private CancellationToken _token;

        public Run(TransitionContext context, ItemDetailsView details, InventoryView inventory, Rect2 origin)
        {
            _context = context;
            _page = details.GetRoot();
            _large = details.GetControl<TextureRect>("Icon");
            _mount = context.Container!.GetRoot();
            _inventory = inventory;
            _duration = details.PartnerDurationSeconds;
            _origin = origin;
            _pageColor = _page.Modulate;
            _largeColor = _large.SelfModulate;
            _flying = new TextureRect
            {
                Name = "FlyingItemPortrait", Visible = false,
                Texture = details.GetViewModel<ClientItemVm>("Item").Icon,
                MouseFilter = Control.MouseFilterEnum.Ignore, ZIndex = 100,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, SelfModulate = _largeColor
            };
            _mount.AddChild(_flying);
        }

        private Rect2 Rectangle(Control icon)
        {
            var transform = _mount.GetGlobalTransformWithCanvas().AffineInverse() * icon.GetGlobalTransformWithCanvas();
            var from = transform * Vector2.Zero;
            var to = transform * icon.Size;
            var size = to - from;
            return new Rect2(from, size);
        }

        private Rect2 CardRectangle()
        {
            var page = Rectangle(_inventory);
            return new Rect2(page.Position + page.Size * _origin.Position, page.Size * _origin.Size);
        }

        private void Apply(float progress)
        {
            // Follow page resizing without sampling a recycled cell.
            var small = CardRectangle();
            var large = Rectangle(_large);
            var start = _context.Entering ? small : large;
            var end = _context.Entering ? large : small;
            var eased = 1 - Mathf.Pow(1 - progress, 3);
            _flying.Position = start.Position.Lerp(end.Position, eased);
            _flying.Size = start.Size.Lerp(end.Size, eased);
            var pageAlpha = _context.Entering
                ? Mathf.SmoothStep(0, 1, Mathf.Clamp((progress - .3f) / .7f, 0, 1))
                : 1 - Mathf.SmoothStep(0, 1, Mathf.Clamp(progress / .3f, 0, 1));
            _page.Modulate = new Color(_pageColor.R, _pageColor.G, _pageColor.B, _pageColor.A * pageAlpha);
        }

        public async Task PlayAsync(CancellationToken token)
        {
            _token = token;
            token.ThrowIfCancellationRequested();
            var origin = _context.Entering ? CardRectangle() : Rectangle(_large);
            _flying.Position = origin.Position;
            _flying.Size = origin.Size;
            _flying.Show();
            // Alpha keeps layout active. Visibility=false would collapse a Container child.
            _large.SelfModulate = new Color(_largeColor.R, _largeColor.G, _largeColor.B, 0);
            if (_context.Entering) _page.Modulate = new Color(_pageColor.R, _pageColor.G, _pageColor.B, 0);
            var host = (EngineUI.UIHost)_context.Node.Context.Host;
            // A newly shown VBoxContainer needs its deferred layout pass before geometry sampling.
            await host.NextFrameAsync();
            await host.NextFrameAsync();
            token.ThrowIfCancellationRequested();
            Apply(0); _context.ReportProgress(0);
            var elapsed = 0d;
            while (elapsed < _duration)
            {
                await host.NextFrameAsync();
                token.ThrowIfCancellationRequested();
                elapsed += _page.GetProcessDeltaTime();
                var progress = (float)Math.Min(1, elapsed / _duration);
                Apply(progress); _context.ReportProgress(progress);
            }
            if (_context.Entering)
                _inventory.ValidatePartnerGeneration();
        }

        public void Restore()
        {
            // No task/signal survives the run. Detach immediately, free on Godot's deferred queue.
            if (!_token.IsCancellationRequested || GodotObject.IsInstanceValid(_flying))
            {
                _mount.RemoveChild(_flying);
                _flying.QueueFree();
            }
            if (!_token.IsCancellationRequested || GodotObject.IsInstanceValid(_page)) _page.Modulate = _pageColor;
            if (!_token.IsCancellationRequested || GodotObject.IsInstanceValid(_large)) _large.SelfModulate = _largeColor;
        }
    }

    public IUITransitionRun Create(TransitionContext context)
    {
        var details = (ItemDetailsView)context.Node;
        var partner = ReferenceEquals(context.Node, context.Source) ? context.Target : context.Source;
        var inventory = (InventoryView)partner!;
        if (context.Entering)
            inventory.ValidatePartnerGeneration();
        if (details.PartnerDurationSeconds <= 0 || inventory.PartnerBounds(details.Parameters) is not { } bounds)
            return global::UIFramework.Transitions.None.Create(context);
        return new Run(context, details, inventory, bounds);
    }
}
