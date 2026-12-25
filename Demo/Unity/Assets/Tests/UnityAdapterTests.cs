using Transitions = global::UIFramework.Transitions;
using UINode = global::UIFramework.UINode;
using EngineUI = global::UIFramework.Unity;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UIFramework;
using UIFramework.Unity;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace StarCourt.UnityDemo.Tests
{
    public sealed partial class UnityAdapterTests
    {
        private GameObject _canvas, _events;
        private UIContext _ui;
        private RectTransform _mount;
        private RecordingLog _log;
        public sealed class Plain : UINode { }
        public sealed class Other : UINode { }
        public sealed class Third : UINode { }
        private sealed class RecordingLog : IUILog
        {
            public readonly List<Exception> Errors = new List<Exception>();
            public void Error(string message) => new ConsoleUILog().Error(message);
            public void Exception(Exception exception, string context) => Errors.Add(exception);
        }
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _canvas = new GameObject("TestCanvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            _canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            _events = new GameObject("TestEvents", typeof(EventSystem), typeof(StandaloneInputModule));
            _log = new RecordingLog();
            _ui = EngineUI.UI.Create(_canvas.GetComponent<Canvas>(), _events.GetComponent<EventSystem>(), logger: _log);
            _ui.Register(() => new Plain(), "UI/Graphics"); _ui.Register(() => new Other(), "UI/Confirm"); _ui.Register(() => new Third(), "UI/Purchase");
            _mount = Rect("Mount", _canvas.transform);
            yield return null;
        }
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return Await(_ui.DisposeAsync().AsTask());
            UnityEngine.Object.Destroy(_canvas); UnityEngine.Object.Destroy(_events);
            yield return null;
        }
        private static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform)); var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false); rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }
        private static IEnumerator Await(Task task)
        { while (!task.IsCompleted) yield return null; task.GetAwaiter().GetResult(); }
        [UnityTest] public IEnumerator AutomaticContainerMounts() => Await(AutomaticContainerMountsAsync());
        private async Task AutomaticContainerMountsAsync()
        {
            var windows = await _ui.Root.CreateContainerAsync<PanelContainerNode>("Windows");
            var mount = windows.GetRoot();
            Assert.That(mount.parent, Is.EqualTo(_canvas.transform));
            Assert.That(mount.anchorMin, Is.EqualTo(Vector2.zero));
            Assert.That(mount.anchorMax, Is.EqualTo(Vector2.one));
            Assert.That(mount.offsetMin, Is.EqualTo(Vector2.zero));
            Assert.That(mount.offsetMax, Is.EqualTo(Vector2.zero));
            var structure = new UINode();
            await structure.AttachAsync(windows, "Structure");
            var nested = await structure.CreateContainerAsync<StackContainerNode>("Nested");
            var nestedMount = nested.GetRoot();
            Assert.That(nestedMount.parent, Is.EqualTo(mount));
            await nested.DisposeAsync();
            Assert.That(nestedMount.parent, Is.Null);
            Assert.That(nestedMount.gameObject.activeSelf, Is.False);
            var explicitContainer = await _ui.Root.CreateContainerAsync<PanelContainerNode>("Borrowed", _mount);
            await explicitContainer.DisposeAsync();
            Assert.That(_mount.parent, Is.EqualTo(_canvas.transform));
            await windows.DisposeAsync();
            Assert.That(mount.parent, Is.Null);
            Assert.That(mount.gameObject.activeSelf, Is.False);
        }
        [UnityTest] public IEnumerator RootAndBorrowedTabs() => Await(RootAndBorrowedTabsAsync());
        private async Task RootAndBorrowedTabsAsync()
        {
            Assert.That(_ui.Root.Children, Is.Empty);
            var tabs = await _ui.Root.CreateContainerAsync<TabContainerNode>("Tabs", _mount);
            var first = Rect("Equipment", _mount); var second = Rect("Materials", _mount);
            await tabs.BindAsync("装备", first); await tabs.BindAsync("材料", second);
            await tabs.SwitchAsync("材料");
            Assert.That(tabs.Current.GetRoot(), Is.SameAs(second)); Assert.That(first.gameObject.activeSelf, Is.False);
            await tabs.HideAsync(); Assert.That(tabs.Current, Is.Null);
            await tabs.SwitchAsync("材料"); Assert.That(tabs.Current.GetType(), Is.EqualTo(typeof(UINode)));
            await tabs.DisposeAsync(); Assert.That(first && second && _mount, Is.True);
        }
        [UnityTest] public IEnumerator PrefabHistoryAndPanelOwnership() => Await(PrefabHistoryAndPanelOwnershipAsync());
        private async Task PrefabHistoryAndPanelOwnershipAsync()
        {
            var stack = await _ui.Root.CreateContainerAsync<StackContainerNode>("Pages", _mount);
            var first = await stack.PushAsync<Plain>(); var second = await stack.PushAsync<Other>();
            Assert.That(first.State, Is.EqualTo(NodeState.Ready)); Assert.That(first.GetRoot().gameObject.activeSelf, Is.False);
            await stack.PopToAsync(first); Assert.That(stack.Current, Is.SameAs(first)); Assert.That(second.State, Is.EqualTo(NodeState.Disposed));
            var panelMount = Rect("Windows", _canvas.transform);
            var windows = await _ui.Root.CreateContainerAsync<PanelContainerNode>("Windows", panelMount);
            var window = await windows.OpenAsync<Plain>(); var same = await windows.OpenAsync<Plain>(); Assert.That(same, Is.SameAs(window));
            await windows.HideAsync(window); await windows.ShowAsync(window); Assert.That(window.IsInteractive, Is.True);
            await windows.CloseAsync(window); Assert.That(panelMount.childCount, Is.EqualTo(0)); Assert.That(panelMount, Is.Not.Null);
        }
        [UnityTest] public IEnumerator InputGatingPreservesBusinessAndParentGroups() => Await(InputGatingAsync());
        private async Task InputGatingAsync()
        {
            var page = Rect("Page", _mount); var child = Rect("Button", page);
            var button = child.gameObject.AddComponent<Button>(); button.interactable = false;
            var group = child.gameObject.AddComponent<CanvasGroup>(); group.ignoreParentGroups = true;
            var element = new EngineUI.UIElement((EngineUI.UIHost)_ui.Host, page);
            element.SetInteractive(false); Assert.That(group.ignoreParentGroups, Is.False); Assert.That(button.interactable, Is.False);
            element.SetInteractive(true); Assert.That(group.ignoreParentGroups, Is.True); Assert.That(button.interactable, Is.False);
            await element.DisposeAsync(); Assert.That(page, Is.Not.Null);
        }
        [UnityTest] public IEnumerator NestedModalCloseToRestoresFocusAndBackdrop() => Await(NestedModalAsync());
        private async Task NestedModalAsync()
        {
            var original = Rect("Original", _canvas.transform).gameObject.AddComponent<Button>();
            _events.GetComponent<EventSystem>().SetSelectedGameObject(original.gameObject);
            var modals = await _ui.Root.CreateContainerAsync<ModalContainerNode>("Dialogs", _mount);
            var dismissTasks = new List<Task>(); modals.ConfigureBackdrop(EngineUI.Backdrops.Dim(dismissTasks.Add), ModalBackdropMode.Shared);
            var first = await modals.OpenAsync<Plain>(); var second = await modals.OpenAsync<Other>(); var third = await modals.OpenAsync<Third>();
            Assert.That(first.IsInteractive, Is.False); Assert.That(third.IsInteractive, Is.True);
            await modals.CloseToAsync(first); Assert.That(first.IsInteractive, Is.True); Assert.That(second.State, Is.EqualTo(NodeState.Disposed));
            Assert.That(_mount.GetComponentsInChildren<RectTransform>(true).Count(r => r.name == "ModalBackdrop"), Is.EqualTo(1));
            await modals.CloseAsync(first); Assert.That(_events.GetComponent<EventSystem>().currentSelectedGameObject, Is.SameAs(original.gameObject));
            Assert.That(_mount.childCount, Is.EqualTo(0));
        }
        [UnityTest] public IEnumerator HidingAndShowingPanelRestoresNestedModalInput() => Await(HideModalParentAsync());
        [UnityTest] public IEnumerator StackRestoresOriginalOrPreferredFocus() => Await(StackFocusAsync());
        [UnityTest] public IEnumerator ModalWithoutSelectableClearsAndRestoresBackgroundFocus() => Await(EmptyModalFocusAsync());
        private async Task EmptyModalFocusAsync()
        {
            var pages = await _ui.Root.CreateContainerAsync<StackContainerNode>("Pages");
            var modals = await _ui.Root.CreateContainerAsync<ModalContainerNode>("Dialogs");
            var events = _events.GetComponent<EventSystem>();
            var page = await pages.PushAsync<Other>(playAnimation: false);
            var opener = page.GetRoot().Find("Panel/Yes").gameObject;
            events.SetSelectedGameObject(opener);
            _ui.Register(() => new WaitingWindow(), "UI/Confirm", configure: window =>
            {
                foreach (var button in window.GetRoot().GetComponentsInChildren<Button>(true)) button.interactable = false;
            });
            var waiting = await modals.OpenAsync<WaitingWindow>(playAnimation: false);
            Assert.That(events.currentSelectedGameObject, Is.Null);
            await modals.CloseAsync(waiting, playAnimation: false);
            Assert.That(events.currentSelectedGameObject, Is.SameAs(opener));
        }
        private sealed class WaitingWindow : UINode { }

        private async Task StackFocusAsync()
        {
            _ui.Register<ConfirmView>("UI/Confirm");
            var pages = await _ui.Root.CreateContainerAsync<StackContainerNode>("Pages", _mount);
            var page = await pages.PushAsync<ConfirmView>("Choose", playAnimation: false);
            var events = _events.GetComponent<EventSystem>();
            var yes = page.transform.Find("Panel/Yes").GetComponent<Button>();
            var no = page.transform.Find("Panel/No").GetComponent<Button>();
            Assert.That(events.currentSelectedGameObject, Is.SameAs(no.gameObject));
            events.SetSelectedGameObject(yes.gameObject);
            await pages.PushAsync<Other>(playAnimation: false);
            await pages.PopAsync(playAnimation: false);
            Assert.That(events.currentSelectedGameObject, Is.SameAs(yes.gameObject));
            var details = await pages.PushAsync<Other>(playAnimation: false);
            yes.interactable = false;
            await details.DisposeAsync();
            Assert.That(events.currentSelectedGameObject, Is.SameAs(no.gameObject));
        }
        private async Task HideModalParentAsync()
        {
            var panels = await _ui.Root.CreateContainerAsync<PanelContainerNode>("Windows", _mount);
            var lobby = await panels.OpenAsync<Other>();
            var shop = await panels.OpenAsync<Plain>();
            var lobbyButton = lobby.GetRoot().GetComponentInChildren<Button>();
            var events = _events.GetComponent<EventSystem>();
            events.SetSelectedGameObject(lobbyButton.gameObject);
            var dialogs = await shop.CreateContainerAsync<ModalContainerNode>("Dialogs");
            dialogs.ConfigureBackdrop(EngineUI.Backdrops.Dim(_ => Assert.Fail("Unexpected dismissal")));
            var confirm = await dialogs.OpenAsync<Other>(playAnimation: false);
            var backdrop = dialogs.GetRoot().Find("ModalBackdrop").GetComponent<CanvasGroup>();

            Assert.That(lobbyButton.IsInteractable(), Is.False);
            Assert.That(events.currentSelectedGameObject.transform.IsChildOf(confirm.GetRoot()), Is.True);

            await panels.HideAsync(shop);
            Assert.That(confirm.GetRoot().gameObject.activeInHierarchy, Is.False);
            Assert.That(backdrop.gameObject.activeInHierarchy, Is.False);
            Assert.That(lobbyButton.IsInteractable(), Is.True);
            Assert.That(events.currentSelectedGameObject, Is.SameAs(lobbyButton.gameObject));

            await panels.ShowAsync(shop);
            Assert.That(dialogs.Current, Is.SameAs(confirm));
            Assert.That(confirm.GetRoot().GetComponentInChildren<Button>().IsInteractable(), Is.True);
            Assert.That(backdrop.gameObject.activeInHierarchy && backdrop.blocksRaycasts, Is.True);
            Assert.That(lobbyButton.IsInteractable(), Is.False);
            Assert.That(events.currentSelectedGameObject.transform.IsChildOf(confirm.GetRoot()), Is.True);
        }
        [UnityTest] public IEnumerator NativeTransitionCancellationAndRawFailure() => Await(TransitionBoundariesAsync());
        private async Task TransitionBoundariesAsync()
        {
            var tabs = await _ui.Root.CreateContainerAsync<TabContainerNode>("Effects", _mount);
            var rect = Rect("Item", _mount); rect.localScale = new Vector3(.8f, .9f, 1);
            var group = rect.gameObject.AddComponent<CanvasGroup>(); group.alpha = .7f;
            var node = new UINode { Transition = EngineUI.Transitions.Simple(new EngineUI.TransitionFrame(offset: new Vector2(100, 40), scale: .4f, alpha: 0), new EngineUI.TransitionFrame(), .3) };
            await tabs.BindAsync("Item", node, rect);
            var scale = rect.localScale; var position = rect.anchoredPosition;
            using var cancellation = new CancellationTokenSource();
            void Cancel(TransitionState state) { if (state.Stage == TransitionStage.Playing && state.Progress > .2f) cancellation.Cancel(); }
            node.TransitionChanged += Cancel;
            try { await tabs.SwitchAsync("Item", cancellationToken: cancellation.Token); Assert.Fail("Expected cancellation."); }
            catch (OperationCanceledException) { }
            node.TransitionChanged -= Cancel;
            Assert.That(rect.localScale, Is.EqualTo(scale)); Assert.That(rect.anchoredPosition, Is.EqualTo(position)); Assert.That(group.alpha, Is.EqualTo(.7f)); Assert.That(tabs.Current, Is.Null);
            var original = new IOException("Expected native observer failure.");
            void Fail(TransitionState state)
            {
                if (state.Stage == TransitionStage.Playing && state.Progress > .2f) throw original;
            }
            node.TransitionChanged += Fail;
            await tabs.SwitchAsync("Item");
            node.TransitionChanged -= Fail;
            Assert.That(_log.Errors.Count(error => ReferenceEquals(error, original)), Is.EqualTo(1));
            Assert.That(tabs.Current, Is.SameAs(node));
            Assert.That(node.IsInteractive, Is.True);
            Assert.That(rect.localScale, Is.EqualTo(scale));
            Assert.That(rect.anchoredPosition, Is.EqualTo(position));
            Assert.That(group.alpha, Is.EqualTo(.7f));
            var logged = _log.Errors.Count;
            await tabs.HideAsync(false);
            await tabs.SwitchAsync("Item");
            Assert.That(node.IsInteractive, Is.True);
            Assert.That(node.TransitionState.Stage, Is.EqualTo(TransitionStage.Completed));
            Assert.That(_log.Errors.Count, Is.EqualTo(logged));
        }
        [UnityTest] public IEnumerator MissingPrefabAndThreadAccessFailExplicitly() => Await(ErrorsAsync());
        private async Task ErrorsAsync()
        {
            var loader = new EngineUI.UIResourceLoader((EngineUI.UIHost)_ui.Host);
            try { await loader.LoadAsync("UI/Absent", CancellationToken.None); Assert.Fail("Expected missing resource."); }
            catch (FileNotFoundException ex) { Assert.That(ex.FileName, Is.EqualTo("UI/Absent")); }
            var exception = await Task.Run(() => Assert.Throws<InvalidOperationException>(() => _ui.Register(() => new ClipNode(), "Tests/LegacyLobby")));
            Assert.That(exception.Message, Does.Contain("main thread"));
            // The worker cannot access the UI logger either. The failed registration
            // leaves the type free, and a duplicate on the UI thread logs the original.
            Assert.That(_log.Errors, Is.Empty, "Thread violations must not call the UI logger from a worker.");
            _ui.Register(() => new ClipNode(), "Tests/LegacyLobby");
            var duplicate = Assert.Throws<InvalidOperationException>(() => _ui.Register(() => new ClipNode(), "Tests/LegacyLobby"));
            CollectionAssert.AreEqual(new[] { duplicate }, _log.Errors);
        }
        public sealed class ClipNode : UINode
        {
            protected override Task OnInitializeAsync(CancellationToken token)
            {
                var hero = this.GetControl<RectTransform>("Hero"); var position = hero.anchoredPosition;
                var groups = this.GetRoot().GetComponentsInChildren<CanvasGroup>(true).ToDictionary(g => g, g => g.alpha);
                Transition = EngineUI.Transitions.Animation(null, "LobbyEnter", "LobbyExit", _ =>
                { hero.anchoredPosition = position; foreach (var pair in groups) pair.Key.alpha = pair.Value; });
                return Task.CompletedTask;
            }
        }
        [UnityTest] public IEnumerator AnimationClipCompletionAndCancellation() => Await(ClipsAsync());
        private async Task ClipsAsync()
        {
            _ui.Register(() => new ClipNode(), "Tests/LegacyLobby");
            var windows = await _ui.Root.CreateContainerAsync<PanelContainerNode>("Animation", _mount);
            var firstOpening = windows.OpenAsync<ClipNode>();
            while (windows.Children.Count == 0 || windows.Children[0].TransitionState?.Stage != TransitionStage.Playing || windows.Children[0].TransitionState.Progress < .3)
                await ((EngineUI.UIHost)_ui.Host).NextFrameAsync();
            var moving = windows.Children[0];
            Assert.That(moving.GetControl<RectTransform>("Hero").anchoredPosition.x, Is.InRange(506, 759));
            Assert.That(moving.GetControl<CanvasGroup>("Entries").alpha, Is.EqualTo(0));
            var node = await firstOpening;
            Assert.That(node.GetControl<RectTransform>("Hero").anchoredPosition.x, Is.EqualTo(505).Within(.001f));
            Assert.That(node.GetControl<CanvasGroup>("Hero").alpha, Is.EqualTo(1)); Assert.That(node.IsInteractive, Is.True);
            await windows.CloseAsync(node);
            using var cancellation = new CancellationTokenSource();
            var opening = windows.OpenAsync<ClipNode>(cancellationToken: cancellation.Token);
            while (windows.Children.Count == 0 || windows.Children[0].TransitionState?.Stage != TransitionStage.Playing) await ((EngineUI.UIHost)_ui.Host).NextFrameAsync();
            cancellation.Cancel();
            try { await opening; Assert.Fail("Expected cancellation."); } catch (OperationCanceledException) { }
            Assert.That(windows.Children, Is.Empty); Assert.That(_mount.childCount, Is.EqualTo(0));
        }
        [UnityTest] public IEnumerator AnimationRunsWhileGameplayIsPaused() => Await(PausedClipAsync());
        private async Task PausedClipAsync()
        {
            _ui.Register(() => new ClipNode(), "Tests/LegacyLobby");
            var windows = await _ui.Root.CreateContainerAsync<PanelContainerNode>("Paused", _mount);
            var original = Time.timeScale;
            try
            {
                Time.timeScale = 0;
                var node = await windows.OpenAsync<ClipNode>();
                Assert.That(node.IsInteractive, Is.True);
                var state = node.GetRoot().GetComponent<Animation>()["LobbyEnter"];
                Assert.That(state.speed, Is.EqualTo(1)); Assert.That(state.time, Is.EqualTo(0));
                await windows.CloseAsync(node);
            }
            finally { Time.timeScale = original; }
        }

        [UnityTest] public IEnumerator BackdropVisibilityAndCancellation() => Await(BackdropVisibilityAsync());
        private async Task BackdropVisibilityAsync()
        {
            var host = (EngineUI.UIHost)_ui.Host;
            var observed = new List<Task>();
            var factory = EngineUI.Backdrops.Dim(observed.Add, duration: .05);
            var backdrop = await factory.CreateAsync(new EngineUI.UIElement(host, _mount), () => Task.CompletedTask, CancellationToken.None);
            try
            {
                var rect = (RectTransform)_mount.GetChild(0);
                await backdrop.ShowAsync(false, CancellationToken.None);
                Assert.That(rect.gameObject.activeSelf, Is.True);
                await backdrop.HideAsync(false, CancellationToken.None);
                Assert.That(rect.gameObject.activeSelf, Is.False);
                await backdrop.ShowAsync(true, CancellationToken.None);
                await backdrop.HideAsync(true, CancellationToken.None);
                Assert.That(rect.gameObject.activeSelf, Is.False);
                using var cancel = new CancellationTokenSource();
                var pending = backdrop.ShowAsync(true, cancel.Token);
                cancel.Cancel();
                try { await pending; Assert.Fail("Expected cancellation."); }
                catch (OperationCanceledException) { }
                Assert.That(rect.gameObject.activeSelf, Is.False);
                Assert.That(rect.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1));
            }
            finally
            {
                await backdrop.DisposeAsync();
                await Task.WhenAll(observed);
            }
        }
        [UnityTest] public IEnumerator AnimationClipSamplesBeforeFirstFrame() => Await(ClipFirstFrameAsync());
        private async Task ClipFirstFrameAsync()
        {
            var rect = Rect("AuthoredTimeline", _mount);
            var group = rect.gameObject.AddComponent<CanvasGroup>();
            group.alpha = .6f;
            var player = rect.gameObject.AddComponent<Animation>();
            var clip = new AnimationClip { legacy = true };
            clip.SetCurve("", typeof(CanvasGroup), "m_Alpha", AnimationCurve.Linear(0, 0, .2f, .6f));
            player.AddClip(clip, "enter");
            player.AddClip(clip, "exit");
            try
            {
                var tabs = await _ui.Root.CreateContainerAsync<TabContainerNode>("FirstFrame", _mount);
                var node = new UINode { Transition = EngineUI.Transitions.Animation(null, "enter", "exit", _ => group.alpha = .6f) };
                await tabs.BindAsync("Timeline", node, rect);
                var pending = tabs.SwitchAsync("Timeline");
                Assert.That(group.alpha, Is.EqualTo(.6f));
                await WaitForPlaybackAsync(node, pending);
                Assert.That(group.alpha, Is.InRange(0, .01f), "Authored alpha was exposed before sampling.");
                await pending;
                Assert.That(group.alpha, Is.EqualTo(.6f));
                await tabs.DisposeAsync();
            }
            finally { UnityEngine.Object.Destroy(clip); }
        }
    }
}
