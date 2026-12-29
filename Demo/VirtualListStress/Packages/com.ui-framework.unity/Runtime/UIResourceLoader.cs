using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UIFramework.Unity
{
    public sealed class UIResourceLoader : IUIResourceLoader
    {
        private sealed class PrefabResource : IPrewarmableUIResource
        {
            private readonly UIHost _host;
            private GameObject _prefab;
            private GameObject _prepared;
            private Action _release;

            internal PrefabResource(UIHost host, GameObject prefab, Action release)
            {
                if (!prefab) throw new ArgumentNullException(nameof(prefab));
                if (!(prefab.transform is RectTransform))
                    throw new InvalidOperationException("UI prefab must have a RectTransform root: " + prefab.name);
                _host = host;
                _prefab = prefab;
                _release = release;
            }

            public void PrewarmInstance()
            {
                _host?.VerifyAccess();
                if (!_prefab) throw new ObjectDisposedException(nameof(PrefabResource));
                if (_prepared) return;
                _prepared = Object.Instantiate(_prefab, LifetimeRunner.Get().InactiveRoot, false);
                _prepared.SetActive(false);
            }

            public IUIElement Instantiate(IUIElement mount)
            {
                if (!(mount is UIElement target) || (_host != null && target.Host != _host))
                    throw new ArgumentException("Prefab needs a mount in the same Unity host.", nameof(mount));
                target.Host.VerifyAccess();
                if (!_prefab) throw new ObjectDisposedException(nameof(PrefabResource));
                var instance = _prepared;
                _prepared = null;
                try
                {
                    if (instance) instance.transform.SetParent(target.Rect, false);
                    else instance = Object.Instantiate(_prefab, target.Rect, false);
                    // Native Awake precedes framework initialization only on an actual open.
                    instance.SetActive(true);
                    instance.SetActive(false);
                    return new UIElement(target.Host, (RectTransform)instance.transform, owned: true);
                }
                catch (Exception ex)
                {
                    if (instance) UI.Cleanup(ex, () => Destroy(instance));
                    throw;
                }
            }

            private static void Destroy(GameObject instance)
            {
                instance.SetActive(false);
                instance.transform.SetParent(null, false);
                if (Application.isPlaying) Object.Destroy(instance);
                else Object.DestroyImmediate(instance);
            }

            public void Dispose()
            {
                _host?.VerifyAccess();
                var release = _release;
                _release = null;
                _prefab = null;
                try
                {
                    if (_prepared) Destroy(_prepared);
                    _prepared = null;
                }
                catch (Exception ex)
                {
                    if (release != null) UI.Cleanup(ex, release);
                    throw;
                }
                release?.Invoke();
            }
        }

        private readonly UIHost _host;

        public UIResourceLoader(UIHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        /// <summary>Use the Unity instance lifecycle with a prefab loaded by a custom provider.</summary>
        public static IPrewarmableUIResource FromPrefab(GameObject prefab, Action release)
        {
            return new PrefabResource(null, prefab, release);
        }

        public async Task<IUIResource> LoadAsync(string resource, CancellationToken token)
        {
            _host.VerifyAccess();
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(resource)) throw new ArgumentException("A Resources prefab path is required.", nameof(resource));
            var request = Resources.LoadAsync<GameObject>(resource);
            // Unity cannot cancel ResourceRequest. Drain it before releasing this acquisition.
            while (!request.isDone) await _host.NextFrameAsync();
            token.ThrowIfCancellationRequested();
            var prefab = request.asset as GameObject;
            if (!prefab) throw new FileNotFoundException("UI prefab was not found in Resources.", resource);
            return new PrefabResource(_host, prefab, null);
        }
    }
}
