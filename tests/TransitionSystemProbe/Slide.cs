#nullable enable
namespace TransitionSystemProbe
{
    // Engine-neutral stand-in for a control and the framework's playback context.
    public sealed class Control
    {
        public float X;
    }

    public readonly struct TransitionContext
    {
        public readonly Control Target;
        public readonly bool Entering;

        public TransitionContext(Control target, bool entering)
        {
            Target = target;
            Entering = entering;
        }
    }

    public readonly struct SlideArgs
    {
        public readonly float Offset;

        public SlideArgs(float offset)
        {
            Offset = offset;
        }
    }

    public sealed class Slide : TransitionSystem<Slide.State, SlideArgs>
    {
        public struct State
        {
            public Control? Target;
            public float Rest;
            public bool Entering;
        }

        public override void Prepare(in TransitionContext context, ref State state, in SlideArgs args)
        {
            state.Target = context.Target;
            state.Rest = context.Target.X;
            state.Entering = context.Entering;
        }

        public override void Process(float progress, ref State state, in SlideArgs args)
        {
            float offset = args.Offset * (state.Entering ? 1f - progress : progress);
            state.Target!.X = state.Rest + offset;
        }

        public override void Cleanup(ref State state, in SlideArgs args)
        {
            if (state.Target != null) state.Target.X = state.Rest;
        }
    }
}
