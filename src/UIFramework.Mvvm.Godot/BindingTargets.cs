using Godot;
using GodotRange = global::Godot.Range;

namespace UIFramework.Mvvm.Godot;

public static class BindingTargets
{
    public static IDisposable Text<T>(this Binder binder, Label label, PropertyRef<T, string> text,
        BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame) where T : class
    {
        return binder.Apply(label, text, static (control, value) => control.Text = value, timing);
    }

    public static IDisposable Visible<T>(this Binder binder, Control control, PropertyRef<T, bool> visible,
        BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame) where T : class
    {
        return binder.Apply(control, visible, static (target, value) => target.Visible = value, timing);
    }

    public static IDisposable Value<T>(this Binder binder, GodotRange slider, PropertyRef<T, int> value,
        BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame) where T : class
    {
        return binder.Apply(slider, value, static (target, amount) => target.SetValueNoSignal(amount), timing);
    }

    public static IDisposable TwoWay<T>(this Binder binder, GodotRange slider, PropertyRef<T, float> value,
        BindingUpdateTiming timing = BindingUpdateTiming.Immediate) where T : class
    {
        return binder.TwoWay(slider, value, RangeAdapterDefinition.WriteValue, Subscribe, timing);
    }

    public static IDisposable TwoWay<T>(this Binder binder, GodotRange slider, PropertyRef<T, float> value,
        Action<T, float> commit, BindingUpdateTiming timing = BindingUpdateTiming.Immediate) where T : class
    {
        return binder.TwoWay(slider, value, RangeAdapterDefinition.WriteValue, Subscribe, commit, timing);
    }

    public static IDisposable Command<T>(this Binder binder, BaseButton button, CommandRef<T> command,
        object? parameter = null) where T : class
    {
        return binder.Command(BaseButtonAdapterDefinition.CreateClick(button), command, parameter);
    }

    public static IDisposable TwoWay<T>(this Binder binder, BaseButton toggle, PropertyRef<T, bool> value,
        BindingUpdateTiming timing = BindingUpdateTiming.Immediate) where T : class
    {
        return binder.TwoWay(toggle, value, static (control, pressed) => control.SetPressedNoSignal(pressed),
            static (control, edit) =>
            {
                BaseButton.ToggledEventHandler listener = edit.Invoke;
                control.Toggled += listener;
                return () =>
                {
                    if (GodotObject.IsInstanceValid(control)) control.Toggled -= listener;
                };
            }, timing);
    }

    public static IDisposable TwoWay<T>(this Binder binder, LineEdit input, PropertyRef<T, string> value,
        BindingUpdateTiming timing = BindingUpdateTiming.Immediate) where T : class
    {
        return binder.TwoWay(input, value, static (control, text) =>
        {
            if (control.Text != text) control.Text = text;
        }, static (control, edit) =>
        {
            LineEdit.TextChangedEventHandler listener = edit.Invoke;
            control.TextChanged += listener;
            return () =>
            {
                if (GodotObject.IsInstanceValid(control)) control.TextChanged -= listener;
            };
        }, timing);
    }

    private static Action Subscribe(GodotRange slider, Action<float> edit)
    {
        void Changed(double value)
        {
            edit((float)value);
        }
        slider.ValueChanged += Changed;
        return () =>
        {
            if (GodotObject.IsInstanceValid(slider)) slider.ValueChanged -= Changed;
        };
    }

    public static IBindingTarget Property(Control control, string member, BindingMode mode = BindingMode.OneWay) =>
        BindingTargetRegistry.Find(control.GetType(), member).CreateTarget(control, mode);
}

[ControlAdapter(typeof(Control))]
[BindProperty(nameof(Control.Visible))]
[BindProperty(nameof(Control.Modulate))]
[BindProperty(nameof(Control.SelfModulate))]
internal static class ControlAdapterDefinition { }

[ControlAdapter(typeof(Label))]
[BindProperty(nameof(Label.Text))]
internal static class LabelAdapterDefinition { }

[ControlAdapter(typeof(LineEdit))]
[BindProperty(nameof(LineEdit.Text), Changed = nameof(LineEdit.TextChanged))]
internal static class LineEditAdapterDefinition { }

[ControlAdapter(typeof(GodotRange))]
[BindProperty(nameof(GodotRange.Value), Read = nameof(ReadValue), Write = nameof(WriteValue), Changed = nameof(GodotRange.ValueChanged))]
internal static class RangeAdapterDefinition
{
    internal static float ReadValue(GodotRange range) => (float)range.Value;
    internal static void WriteValue(GodotRange range, float value) => range.SetValueNoSignal(value);
}

[ControlAdapter(typeof(TextureRect))]
[BindProperty(nameof(TextureRect.Texture))]
internal static class TextureRectAdapterDefinition { }

[ControlAdapter(typeof(BaseButton))]
[BindProperty(nameof(BaseButton.Disabled))]
[BindProperty(nameof(BaseButton.ButtonPressed), Write = nameof(BaseButton.SetPressedNoSignal), Changed = nameof(BaseButton.Toggled))]
[BindCommand("Click", Factory = nameof(CreateClick))]
internal static class BaseButtonAdapterDefinition
{
    internal static ICommandTarget CreateClick(BaseButton button) => new ButtonTarget(button);

    private sealed class ButtonTarget : ICommandTarget
    {
        private readonly BaseButton _button;
        private Action? _pressedBinding;

        public ButtonTarget(BaseButton button)
        {
            _button = button;
            _button.ButtonDown += Capture;
            _button.Pressed += Invoke;
        }

        public event Action? Invoked;

        private void Capture()
        {
            _pressedBinding = Invoked;
        }

        private void Invoke()
        {
            // A recycled card has a new command subscription, even when the key returns to A.
            var pressed = _pressedBinding;
            _pressedBinding = null;
            if (pressed == null || ReferenceEquals(pressed, Invoked)) Invoked?.Invoke();
        }

        public void SetEnabled(bool enabled) => _button.Disabled = !enabled;

        public void Dispose()
        {
            _pressedBinding = null;
            if (!GodotObject.IsInstanceValid(_button)) return;
            _button.ButtonDown -= Capture;
            _button.Pressed -= Invoke;
        }
    }
}
