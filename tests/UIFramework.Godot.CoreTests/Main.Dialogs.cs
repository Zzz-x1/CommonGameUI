using Godot;
using UIFramework;
using UIFramework.Godot;
using UIFramework.Tests;

public partial class Main
{
    private sealed class BusyPage : WindowView
    {
        internal TaskCompletionSource<bool> Save = new();

        protected override void OnCreate()
        {
            BindClick("Close", () => Save.Task, protect: this);
        }
    }

    private sealed class Draft : WindowView
    {
        internal int Requests;
        internal readonly TaskCompletionSource<bool> Gate = new();

        protected override void OnCreate()
        {
            var leave = CreateInputGroup();
            BindClick("Close", Leave, protect: leave);
            BindClick("Back", Leave, protect: leave);
            BindDismiss(_ => Leave(), protect: leave);
        }

        private Task Leave()
        {
            Requests++;
            return Gate.Task;
        }
    }

    [UIFramework.Window("res://Item.tscn")]
    internal sealed class Confirmation : Dialog<string, bool>
    {
        protected override void OnCreate()
        {
            BindClick("Close", () => Complete(true));
            BindDismiss(source =>
            {
                if (source == DismissSource.Escape) Complete(false);
            });
        }

        protected override void OnSetArgs(string message)
        {
            this.GetControl<Label>("Label").Text = message;
        }
    }

    private async Task RunDialogs()
    {
        var loader = new TrackedLoader();
        await using var ui = UI.Create(this, loader, this);
        var host = (UIHost)ui.Host;
        loader.Backend = new UIResourceLoader(host);
        var modal = await ui.Root.CreateContainerAsync<ModalContainerNode>("Dialogs");
        modal.ConfigureBackdrop(Backdrops.Dim(task => task.GetAwaiter().GetResult()));
        var page = await modal.OpenAsync(new Window<Draft>("res://Item.tscn"));
        var draft = page.View;
        var close = draft.GetControl<Button>("Close");
        var back = draft.GetControl<Button>("Back");
        close.EmitSignal(BaseButton.SignalName.Pressed);
        Check(close.MouseFilter == MouseFilterEnum.Ignore && back.MouseFilter == MouseFilterEnum.Ignore, "Shared gate");
        back.EmitSignal(BaseButton.SignalName.Pressed);
        Check(modal.RequestDismiss(DismissSource.Escape) && draft.Requests == 1, "Duplicate dismissal");
        back.Disabled = true;
        draft.Gate.SetResult(true);
        while (close.MouseFilter == MouseFilterEnum.Ignore)
            await host.NextFrameAsync();
        Check(back.Disabled, "Business availability reset");
        var confirm = Views.Confirmation;
        var answer = modal.ShowDialogAsync(confirm, "Discard?");
        var invitation = modal.EnqueueDialogAsync(confirm, "Join?");
        while (modal.Current == draft && !answer.IsCompleted)
            await host.NextFrameAsync();
        if (answer.IsCompleted) answer.GetResult();
        Check(close.MouseFilter == MouseFilterEnum.Ignore, "Input leaked through modal");
        var mask = modal.GetRoot().GetNode<ColorRect>("ModalBackdrop");
        void Pointer(bool down)
        {
            GetViewport().PushInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left, Pressed = down, Position = mask.Size / 2
            }, true);
        }
        Pointer(true);
        Check(modal.RequestDismiss(DismissSource.Escape) && !await answer, "Escape was not a negative answer");
        Check(close.MouseFilter != MouseFilterEnum.Ignore, "Return input not restored");
        Pointer(false);
        Check(draft.Requests == 1, "Release dismissed a different opening");
        Pointer(true);
        Pointer(false);
        Check(draft.Requests == 2, $"Backdrop not received {mask.Size}, {mask.MouseFilter}, requests {draft.Requests}, interactive {draft.IsInteractive}");
        await page.CloseAsync();
        while (modal.Current == null && !invitation.IsCompleted)
            await host.NextFrameAsync();
        if (invitation.IsCompleted) invitation.GetResult();
        var question = (Confirmation)modal.Current!;
        Check(question.GetControl<Label>("Label").Text == "Join?", "Invitation missing");
        question.GetControl<Button>("Close").EmitSignal(BaseButton.SignalName.Pressed);
        Check(await invitation && ui.InputOwner == null, "Invitation result");
        Check(loader.Releases == 3 && _errors.Count == 0, "Dialog cleanup");

        var panels = await ui.Root.CreateContainerAsync<PanelContainerNode>("Panels");
        var window = new Window<BusyPage>("res://Item.tscn");
        var parent = (await panels.OpenAsync(window)).View;
        var children = await parent.CreateContainerAsync<PanelContainerNode>("Children");
        var child = (await children.OpenAsync(window)).View;
        var childButton = child.GetControl<Button>("Close");
        var scroll = new ScrollContainer();
        child.GetRoot().AddChild(scroll);
        var horizontal = scroll.GetHScrollBar();
        var vertical = scroll.GetVScrollBar();
        horizontal.MouseFilter = MouseFilterEnum.Pass;
        vertical.MouseFilter = MouseFilterEnum.Stop;
        horizontal.FocusMode = FocusModeEnum.All;
        vertical.FocusMode = FocusModeEnum.Click;

        void CheckChildLock(string step)
        {
            Check(!child.IsInteractive && childButton.MouseFilter == MouseFilterEnum.Ignore, step);
            Check(horizontal.MouseFilter == MouseFilterEnum.Ignore && vertical.MouseFilter == MouseFilterEnum.Ignore
                && horizontal.FocusMode == FocusModeEnum.None && vertical.FocusMode == FocusModeEnum.None,
                step + " on both scrollbars");
        }

        childButton.EmitSignal(BaseButton.SignalName.Pressed);
        CheckChildLock("Save must lock the child");
        parent.GetControl<Button>("Close").EmitSignal(BaseButton.SignalName.Pressed);
        Check(!child.IsInteractive && !parent.IsInteractive, "Page locks");
        parent.Save.SetResult(true);
        while (!parent.IsInteractive) await host.NextFrameAsync();
        CheckChildLock("Parent unlock must preserve the child lock");
        var retry = modal.ShowDialogAsync(confirm, "Retry?");
        while (modal.Current == null && !retry.IsCompleted) await host.NextFrameAsync();
        if (retry.IsCompleted) retry.GetResult();
        Check(modal.RequestDismiss(DismissSource.Escape) && !await retry, "Retry dismissal");
        CheckChildLock("Modal return must preserve the child lock");
        child.Save.SetResult(true);
        while (!child.IsInteractive) await host.NextFrameAsync();
        Check(childButton.MouseFilter != MouseFilterEnum.Ignore, "Child unlock");
        Check(horizontal.MouseFilter == MouseFilterEnum.Pass && vertical.MouseFilter == MouseFilterEnum.Stop
            && horizontal.FocusMode == FocusModeEnum.All && vertical.FocusMode == FocusModeEnum.Click,
            "Child unlock must restore scrollbar settings");

        // The project changes navigation while the page is unlocked.
        horizontal.MouseFilter = MouseFilterEnum.Ignore;
        horizontal.FocusMode = FocusModeEnum.None;
        vertical.MouseFilter = MouseFilterEnum.Pass;
        vertical.FocusMode = FocusModeEnum.All;
        child.Save = new();
        childButton.EmitSignal(BaseButton.SignalName.Pressed);
        CheckChildLock("A second save must lock the child");
        child.Save.SetResult(true);
        while (!child.IsInteractive)
            await host.NextFrameAsync();
        Check(horizontal.MouseFilter == MouseFilterEnum.Ignore && horizontal.FocusMode == FocusModeEnum.None,
            "A second save must leave the horizontal scrollbar disabled by the project");
        Check(vertical.MouseFilter == MouseFilterEnum.Pass && vertical.FocusMode == FocusModeEnum.All,
            "A second save must restore the current vertical scrollbar settings");
        Check(_errors.Count == 0, "Nested page input");
    }
}
