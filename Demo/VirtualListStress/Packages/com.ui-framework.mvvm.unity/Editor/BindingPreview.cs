using EngineMvvm = global::UIFramework.Mvvm.Unity;
using EngineUI = global::UIFramework.Unity;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UIFramework.Unity;
using UIFramework.Mvvm.Unity;

namespace UIFramework.Mvvm.EditorUnity
{
    public sealed class BindingPreview : IDisposable
    {
        private sealed class SourceConfiguration : IViewBindingConfiguration
        {
            public IReadOnlyList<ViewModelSource> SourcesList;
            public IReadOnlyList<ViewModelSource> Sources => SourcesList;
            public void Apply(UINode node)
            {
            }
        }

        private readonly MvvmRuntime _runtime = new MvvmRuntime();
        private readonly List<(IBindingTarget Target, object Value)> _values = new List<(IBindingTarget, object)>();
        private readonly List<Action> _restoreLists = new List<Action>();
        private readonly GameObject _host;
        private readonly UIContext _ui;
        private bool _disposed;

        public BindingPreview(MvvmBindings view)
        {
            var configuration = view.Sources;
            var provider = GlobalViewModelProvider.Load(preview: true);
            var missing = configuration.Where(source => source.Name == "Item" || !provider.ViewModels.ContainsKey(source.Name)).Select(source => source.Name).ToArray();
            if (missing.Length != 0) throw new InvalidOperationException("缺少预览来源：" + string.Join(", ", missing));
            _runtime.RegisterGlobalViewModelProvider(provider);
            var sources = configuration.Select(s => new ViewModelSource { Name = s.Name, Type = s.Type, Template = s.Template, Creation = ViewModelCreation.Manual }).ToArray();
            _host = new GameObject("MVVM Preview Host", typeof(EventSystem), typeof(EngineUI.FramePump)) { hideFlags = HideFlags.HideAndDontSave };
            var host = new EngineUI.UIHost(_host.GetComponent<EventSystem>(), _host.GetComponent<EngineUI.FramePump>());
            _ui = new UIContext(host, new EngineUI.UIResourceLoader(host));
            _ui.ConfigureMvvm(_runtime, node => node.Name == "Preview"
                ? new SourceConfiguration { SourcesList = sources } : null, new EngineMvvm.ViewModelAssets(preview: true));
            try
            {
                var node = new UINode(); var attached = node.AttachAsync(_ui.Root, "Preview", initiallyVisible: true);
                if (!attached.IsCompleted) throw new InvalidOperationException("Preview initialization must be immediate."); attached.GetAwaiter().GetResult();
                ViewBindingPlans.Apply(node, view, preview: true,
                    captureProperty: target => _values.Add((target, target.Read())),
                    captureCollection: target => CaptureList((EngineMvvm.ListView)target));
                _runtime.FlushBindings();
            }
            catch { Dispose(); throw; }
        }
        private void CaptureList(EngineMvvm.ListView list)
        {
            var scroll = list.GetComponent<UnityEngine.UI.ScrollRect>();
            var content = scroll.content;
            if (!content) throw new InvalidOperationException("ListView needs a ScrollRect content transform.");
            var horizontal = scroll.horizontal;
            var vertical = scroll.vertical;
            var velocity = scroll.velocity;
            var min = content.anchorMin;
            var max = content.anchorMax;
            var pivot = content.pivot;
            var size = content.sizeDelta;
            var position = content.anchoredPosition;
            _restoreLists.Add(() =>
            {
                if (!scroll || !content) return;
                scroll.horizontal = horizontal;
                scroll.vertical = vertical;
                scroll.velocity = velocity;
                content.anchorMin = min;
                content.anchorMax = max;
                content.pivot = pivot;
                content.sizeDelta = size;
                content.anchoredPosition = position;
            });
        }

        public void Dispose()
        {
            if (_disposed) return; _disposed = true; EditorMvvmTasks.Observe(Close());
        }
        private async Task Close()
        {
            Exception first = null;
            try { await _ui.DisposeAsync(); } catch (Exception e) { first = e; }
            foreach (var value in _values.AsEnumerable().Reverse())
                try { value.Target.Write(value.Value); } catch (Exception e) { if (first == null) first = e; else first.Data["MVVM.Preview.RestoreError"] = e; }
            foreach (var restore in _restoreLists.AsEnumerable().Reverse())
                try { restore(); } catch (Exception e) { if (first == null) first = e; else first.Data["MVVM.Preview.RestoreError"] = e; }
            UnityEngine.Object.DestroyImmediate(_host);
            if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }
    }
    [InitializeOnLoad]
    internal static class EditorMvvmTasks
    {
        private static readonly List<Task> Tasks = new List<Task>();
        static EditorMvvmTasks() { EditorApplication.update += () => { foreach (var task in Tasks.ToArray()) if (task.IsCompleted) { Tasks.Remove(task); task.GetAwaiter().GetResult(); } }; }
        public static void Observe(Task task) => Tasks.Add(task);
    }
}
