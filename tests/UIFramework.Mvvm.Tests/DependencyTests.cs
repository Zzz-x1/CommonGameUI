using System.ComponentModel;
using ProviderFixture;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed class DependencyTests
{
    [ViewModel]
    public sealed class QuoteVm
    {
        [FieldNotify] public WalletVm? Player { get; set; }
        [FieldNotify] public int Price { get; set; }
        [FieldNotify(nameof(Price), "Player.Gold")] public bool CanBuy => Player?.Gold >= Price;
        [Command(CanExecute = nameof(CanBuy))]
        public void Buy()
        {
            Player!.Gold -= Price;
        }
    }

    [ViewModel]
    public sealed class WalletSummary
    {
        [FieldNotify] public WalletVm? Player { get; set; }
        [FieldNotify("Player.Gold")] public int Balance => Player?.Gold ?? 0;
        [FieldNotify("Player.Gold")] public bool CanBuy => Player?.Gold >= 10;
    }

    [ViewModel]
    private sealed class ShopVm
    {
        internal int OtherReads;

        [FieldNotify] public QuoteVm? Current { get; set; }
        [FieldNotify] public WalletVm? Other
        {
            get
            {
                OtherReads++;
                return null;
            }
        }

        [FieldNotify("Current.Player.Gold")] public int Balance => Current?.Player?.Gold ?? 0;
        [FieldNotify("Other.Gold")] public int Comparison => Other?.Gold ?? 0;
    }

    [ViewModel]
    private sealed class PeerVm
    {
        [FieldNotify] public PeerVm? Peer { get; set; }
        [FieldNotify] public int Gold { get; set; }
        [FieldNotify("Peer.Gold")] public int PeerGold => Peer?.Gold ?? 0;
    }

    private sealed class Loader : IUIResourceLoader
    {
        public Task<IUIResource> LoadAsync(string resource, CancellationToken token)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class Button : ICommandTarget
    {
        internal bool Enabled;
        public event Action? Invoked;

        public void Press()
        {
            Invoked?.Invoke();
        }

        public void SetEnabled(bool value)
        {
            Enabled = value;
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public async Task CrossModelFanOutRendersOneImmediateSummary()
    {
        var host = new UIFramework.Tests.ManualHost();
        await using var ui = new UIContext(host, new Loader(), host);
        var node = new UINode();
        await node.AttachAsync(ui.Root, "Shop");
        var wallet = new WalletVm();
        var source = new WalletSummary { Player = wallet }.AsSource();
        var summary = new List<(int, bool)>(512);
        node.GetBinder().Apply(summary, source.Balance, source.CanBuy,
            static (rows, balance, canBuy) => rows.Add((balance, canBuy)), BindingUpdateTiming.Immediate);
        wallet.Gold = 12;
        Assert.Equal(new[] { (0, false), (12, true) }, summary);
        wallet.Gold++;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 500; i++)
            wallet.Gold++;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(503, summary.Count);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public async Task SummaryReplacementInsideRenderCannotReenterOrReviveDetachedCallbacks()
    {
        var host = new UIFramework.Tests.ManualHost();
        await using var ui = new UIContext(host, new Loader(), host);
        var node = new UINode();
        await node.AttachAsync(ui.Root, "Shop");
        var wallet = new WalletVm();
        var model = new WalletSummary { Player = wallet };
        var source = model.AsSource();
        var rows = new List<int>();
        var rendering = false;
        node.GetBinder().Apply(rows, source.Balance, source.CanBuy, (target, balance, _) =>
        {
            Assert.False(rendering);
            rendering = true;
            target.Add(balance);
            if (balance == 12)
            {
                model.Player = new WalletVm { Gold = 18 };
                wallet.Gold++;
            }
            rendering = false;
        }, BindingUpdateTiming.Immediate);
        var stale = Handlers(wallet)!;
        wallet.Gold = 12;
        Assert.Null(Handlers(wallet));
        stale(wallet, new PropertyChangedEventArgs("Gold"));
        Assert.Equal(new[] { 0, 12, 18 }, rows);
        Assert.False(ui.GetMvvm().InNotification);
    }

    [Fact]
    public async Task GeneratedQuoteAndCommandMatchStringPaths()
    {
        var host = new UIFramework.Tests.ManualHost();
        await using var ui = new UIContext(host, new Loader(), host);
        var node = new UINode();
        await node.AttachAsync(ui.Root, "Shop");
        var wallet = new WalletVm { Gold = 12 };
        var quote = new QuoteVm { Player = wallet, Price = 7 };
        node.SetViewModel("Offer", quote);
        var source = quote.AsSource();
        var typed = new List<bool>();
        var named = new List<bool>();
        var balances = new List<int>();
        var first = new Button();
        var second = new Button();
        var bind = node.GetBinder();
        bind.Apply(typed, source.CanBuy, static (list, value) => list.Add(value));
        bind.Apply(balances, source.Player.Gold, static (list, value) => list.Add(value));
        node.Bind<bool>("Offer.CanBuy", named.Add);
        bind.Command(first, source.Buy);
        node.BindCommand("Offer.Buy", second);
        Assert.True(first.Enabled && second.Enabled);
        first.Press();
        await ui.WhenMvvmIdleAsync();
        ui.GetMvvm().FlushBindings();
        Assert.False(first.Enabled || second.Enabled);
        quote.Player = new WalletVm { Gold = 5 };
        wallet.Gold = 100;
        quote.Player.Gold = 10;
        ui.GetMvvm().FlushBindings();
        Assert.True(first.Enabled && second.Enabled);
        second.Press();
        await ui.WhenMvvmIdleAsync();
        ui.GetMvvm().FlushBindings();
        Assert.False(first.Enabled || second.Enabled);
        Assert.Equal(new[] { true, false, true, false }, typed);
        Assert.Equal(typed, named);
        Assert.Equal(new[] { 12, 5, 10, 3 }, balances);
    }

    [Fact]
    public async Task CrossAssemblyBalanceAndCommandFollowTheSelectedInstance()
    {
        var first = new WalletVm { Gold = 10 };
        var second = new WalletVm { Gold = 10 };
        var quote = new QuoteVm { Player = first, Price = 8 };
        var vm = (IMvvmObject)(object)quote;
        int updates = 0;
        void Changed(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == "CanBuy") updates++;
        }
        vm.PropertyChanged += Changed;
        vm.PropertyChanged += Changed;
        quote.Player = second;
        quote.Player = second;
        Assert.Equal(2, updates);
        vm.PropertyChanged -= Changed;
        first.Gold = 15;
        Assert.Equal(2, updates);
        Assert.True(vm.CanExecute("Buy"));
        await vm.Execute("Buy", null, default);
        Assert.Equal(3, updates);
        Assert.Equal(quote.CanBuy, vm.Read("CanBuy"));
        Assert.False(vm.CanExecute("Buy"));
        quote.Player = null;
        second.Gold = 11;
        Assert.Equal(4, updates);
        quote.Player = first;
        Assert.Equal(5, updates);
        vm.PropertyChanged -= Changed;
        Assert.Null(Handlers(first));
    }

    private static PropertyChangedEventHandler? Handlers(object wallet)
    {
        return (PropertyChangedEventHandler?)wallet.GetType().GetField("__mvvmChanged",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(wallet);
    }

    [Fact]
    public void ReturningToSameInstanceIgnoresOldCallbacks()
    {
        var first = new WalletVm();
        var quote = new QuoteVm { Player = first };
        int changes = 0;
        ((IMvvmObject)(object)quote).PropertyChanged += (_, _) => changes++;
        var stale = Handlers(first)!;
        quote.Player = new WalletVm();
        quote.Player = first;
        changes = 0;
        stale(first, new PropertyChangedEventArgs("Gold"));
        Assert.Equal(0, changes);
        first.Gold = 1;
        Assert.Equal(1, changes);
    }

    [Fact]
    public void NestedReplacementReconnectsOnlyTheAffectedRoot()
    {
        var shop = new ShopVm();
        var values = new List<int>();
        ((IMvvmObject)(object)shop).PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(shop.Balance)) values.Add(shop.Balance);
        };
        int reads = shop.OtherReads;
        var first = new WalletVm { Gold = 8 };
        shop.Current = new QuoteVm { Player = first };
        shop.Current.Player = new WalletVm { Gold = 8 };
        first.Gold = 4;
        shop.Current.Player.Gold = 1;
        shop.Current = null;
        Assert.Equal(new[] { 8, 8, 1, 0 }, values);
        Assert.Equal(reads, shop.OtherReads);
        Assert.Null(Handlers(first));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndirectCycleCannotKeepModelsSubscribed(bool afterSubscription)
    {
        var b = new PeerVm();
        var a = new PeerVm { Peer = b };
        var observed = (IMvvmObject)(object)a;
        PropertyChangedEventHandler listener = (_, _) => { };
        if (afterSubscription)
        {
            observed.PropertyChanged += listener;
            Assert.Throws<InvalidOperationException>(() => b.Peer = a);
            observed.PropertyChanged -= listener;
        }
        else
        {
            b.Peer = a;
            Assert.Throws<InvalidOperationException>(() => observed.PropertyChanged += listener);
        }
        Assert.Null(Handlers(a));
        Assert.Null(Handlers(b));
        b.Peer = null;
        observed.PropertyChanged += listener;
        observed.PropertyChanged -= listener;
        Assert.Null(Handlers(b));
    }
}
