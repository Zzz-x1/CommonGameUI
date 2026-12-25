using UIFramework;
using UIFramework.Mvvm;
using UIFramework.Unity;
using UnityEngine;
using UnityEngine.UI;

namespace StarCourt.UnityDemo
{
    // The prefab holds the editable settings. The typed page owns its bindings.
    public sealed class CompareView : MonoBehaviour
    {
        public sealed class Card : WindowView<CompareArgs>
        {
            protected override void OnCreate()
            {
                var client = UnityClient.Instance;
                var settings = this.GetRoot().GetComponent<CompareView>();
                Transition = client.CardSlide.WithArgs(new Settings(settings.durationSeconds, settings.distancePixels));
                var args = this.ArgsSource();
                this.GetBinder().Apply(this, args.Item, args.Position, static (card, item, position) =>
                {
                    card.GetControl<Text>("Panel/Title").text = "装备对比 · " + (position + 1);
                    card.GetControl<Text>("Panel/Text").text = ClientStore.Items[item] + "\n\n攻击 +" + (80 + item * 15);
                });
                BindClick("Panel/Close", () => client.Track(client.CloseComparisonAsync(Self)));
            }

            protected override void OnSetArgs(CompareArgs args)
            {
                this.GetControl<RectTransform>("Panel").anchoredPosition += Vector2.right * args.Position * 370;
            }
        }

        internal readonly struct Settings : ITransitionTiming
        {
            public float DurationSeconds { get; }
            internal readonly float DistancePixels;

            internal Settings(float durationSeconds, float distancePixels)
            {
                DurationSeconds = durationSeconds;
                DistancePixels = distancePixels;
            }
        }

        internal struct State
        {
            internal RectTransform Panel;
            internal Vector2 Rest;
            internal float Direction;
            internal bool Entering;
        }

        internal sealed class Slide : TransitionSystem<State, Settings>
        {
            public override void Prepare(in TransitionContext context, ref State state, in Settings args)
            {
                var card = (Card)context.Node;
                state.Panel = card.GetControl<RectTransform>("Panel");
                state.Rest = state.Panel.anchoredPosition;
                state.Direction = card.Parameters.Position == 0 ? -1 : 1;
                state.Entering = context.Entering;
            }

            public override void Process(float progress, ref State state, in Settings args)
            {
                float t = state.Entering ? 1 - progress : progress;
                float offset = state.Direction * args.DistancePixels * Mathf.SmoothStep(0, 1, t);
                state.Panel.anchoredPosition = state.Rest + Vector2.right * offset;
            }

            public override void Cleanup(ref State state, in Settings args)
            {
                if (state.Panel) state.Panel.anchoredPosition = state.Rest;
            }
        }

        public static readonly Window<Card, CompareArgs> Definition =
            new Window<Card, CompareArgs>("UI/Compare", windowMode: WindowInstanceMode.Multiple);

        [SerializeField, Min(0), Tooltip("Slide duration (seconds)")] private float durationSeconds = .18f;
        [SerializeField, Min(0), Tooltip("Slide distance (pixels)")] private float distancePixels = 64;
    }
}
