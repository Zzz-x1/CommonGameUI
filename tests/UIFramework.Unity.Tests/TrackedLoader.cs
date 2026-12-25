#nullable enable
using System.Threading;
using System.Threading.Tasks;

namespace UIFramework.Tests
{
    public sealed class TrackedLoader : IUIResourceLoader
    {
        private sealed class Resource : IPrewarmableUIResource
        {
            private readonly IUIResource _inner;
            private readonly TrackedLoader _owner;

            internal Resource(TrackedLoader owner, IUIResource inner)
            {
                _owner = owner;
                _inner = inner;
            }

            public void PrewarmInstance()
            {
                ((IPrewarmableUIResource)_inner).PrewarmInstance();
            }

            public IUIElement Instantiate(IUIElement? mount)
            {
                return _inner.Instantiate(mount);
            }

            public void Dispose()
            {
                _owner.Releases++;
                _inner.Dispose();
            }
        }

        public IUIResourceLoader Backend = null!;
        public int Loads, Releases;

        public async Task<IUIResource> LoadAsync(string resource, CancellationToken token)
        {
            Loads++;
            return new Resource(this, await Backend.LoadAsync(resource, token));
        }
    }
}
