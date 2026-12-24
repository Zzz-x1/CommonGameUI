using System.Collections;
using System.Threading.Tasks;
using NUnit.Framework;
using UIFramework.Unity;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace UIFramework.Tests.Unity
{
    public sealed partial class NativeNodeTests
    {
        private sealed class Draft : WindowView
        {
            internal int Requests;
            internal readonly TaskCompletionSource<bool> Gate = new TaskCompletionSource<bool>();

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

        [UIFramework.Window("Tests/Item")]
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
                this.GetControl<Text>("Label").text = message;
            }
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator Stage4NestedModalGroupAndSharedBackdrop()
        {
            yield return Await(RunDialogs());
        }

        private async Task RunDialogs()
        {
            var mount = new GameObject("Modals", typeof(RectTransform));
            mount.transform.SetParent(_canvas.transform, false);
            var modal = await _ui.Root.CreateContainerAsync<ModalContainerNode>("Modals", (RectTransform)mount.transform);
            modal.ConfigureBackdrop(Backdrops.Dim(task => task.GetAwaiter().GetResult()));
            var page = await modal.OpenAsync(new Window<Draft>("Tests/Item"));
            var draft = page.View;
            var close = draft.GetControl<Button>("Close");
            var back = draft.GetControl<Button>("Back");
            close.onClick.Invoke();
            Assert.IsFalse(close.IsInteractable() || back.IsInteractable());
            back.onClick.Invoke();
            Assert.IsTrue(modal.RequestDismiss(DismissSource.Escape));
            Assert.AreEqual(1, draft.Requests);
            back.interactable = false;
            draft.Gate.SetResult(true);
            while (!close.IsInteractable()) await Task.Yield();
            Assert.IsFalse(back.interactable);

            var confirm = Views.Confirmation;
            var answer = modal.ShowDialogAsync(confirm, "Discard?");
            var invitation = modal.EnqueueDialogAsync(confirm, "Join?");
            while (modal.Current == draft && !answer.IsCompleted) await Task.Yield();
            if (answer.IsCompleted) answer.GetResult();
            Assert.IsFalse(close.IsInteractable());
            var mask = mount.transform.Find("ModalBackdrop").gameObject;
            var pointer = new PointerEventData(_events.GetComponent<EventSystem>());
            ExecuteEvents.Execute(mask, pointer, ExecuteEvents.pointerDownHandler);
            Assert.IsTrue(modal.RequestDismiss(DismissSource.Escape));
            Assert.IsFalse(await answer);
            Assert.IsTrue(close.IsInteractable());
            ExecuteEvents.Execute(mask, pointer, ExecuteEvents.pointerClickHandler);
            Assert.AreEqual(1, draft.Requests);
            ExecuteEvents.Execute(mask, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(mask, pointer, ExecuteEvents.pointerClickHandler);
            Assert.AreEqual(2, draft.Requests);
            await modal.CloseAsync(page);
            while (modal.Current == null && !invitation.IsCompleted) await Task.Yield();
            if (invitation.IsCompleted) invitation.GetResult();
            var question = (Confirmation)modal.Current;
            Assert.AreEqual("Join?", question.GetControl<Text>("Label").text);
            question.GetControl<Button>("Close").onClick.Invoke();
            Assert.IsTrue(await invitation);
            Assert.IsNull(_ui.InputOwner);
            Assert.AreEqual(3, _loader.Releases);
        }
    }
}
