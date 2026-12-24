using UIFramework.Tests;
using Xunit;
using Xunit.Abstractions;

namespace UIFramework.Mvvm.Tests;

public sealed class DependencyCostTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompareSharedWalletSubscriptionCosts(bool observeBalance)
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var view = new UINode();
        await view.AttachAsync(ui.Root, "Quotes", initiallyVisible: true);

        long Measure(int count, bool shared)
        {
            var wallet = new ProviderFixture.WalletVm();
            var records = Enumerable.Range(0, count).Select(_ => new DependencyTests.QuoteVm
            {
                Player = shared ? wallet : new ProviderFixture.WalletVm()
            }).ToArray();
            var subscriptions = new IDisposable[count];
            var start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < count; i++)
            {
                var quote = records[i].AsSource();
                subscriptions[i] = observeBalance
                    ? view.GetBinder().Apply(view, quote.CanBuy, static (_, _) => { })
                    : view.GetBinder().Apply(view, quote.Price, static (_, _) => { });
            }
            foreach (var subscription in subscriptions)
                subscription.Dispose();
            return GC.GetAllocatedBytesForCurrentThread() - start;
        }

        foreach (bool shared in new[] { false, true })
        {
            Measure(1000, shared);
            long small = Measure(250, shared);
            long medium = Measure(500, shared);
            long large = Measure(1000, shared);
            output.WriteLine($"observeBalance={observeBalance}, shared={shared}, bytes for 250/500/1000: {small}/{medium}/{large}");
            // Doubling the number of quotes must not copy a growing delegate array on each attach and detach.
            Assert.True(large < 3 * medium);
        }
    }
}
