using Microsoft.CodeAnalysis;
using Xunit;
using static UIFramework.Mvvm.Generators.Tests.ControlAdapterTests;

namespace UIFramework.Mvvm.Generators.Tests;

public sealed class SharedArgumentsTests
{
    [Fact]
    public void ItemArgumentsAndItemVmKeepSeparateSources()
    {
        const string feature = """
            namespace Shop
            {
                public readonly struct Item { public int Id { get; } }
                public class Details : UIFramework.WindowView<Item> { }
            }
            """;
        const string client = """
            namespace Shop
            {
                [UIFramework.Mvvm.ViewModel]
                public class ItemVm
                {
                    [UIFramework.Mvvm.FieldNotify] public int Price { get; set; }
                    public void Read<T>(T page) where T : Details
                    {
                        var id = page.ArgsSource().Id;
                        var price = this.AsSource().Price;
                    }
                }
            }
            """;
        Emit("Shop", new[] { feature, client });
        var shared = MetadataReference.CreateFromImage(Emit("Shared", new[] { feature }));
        Emit("Client", new[] { client }, shared);
    }

    [Fact]
    public void SharedArgsInSeparateFeatureAssemblies()
    {
        const string args = "namespace Contract { public readonly struct ItemArgs { public int Id { get; } } }";
        const string feature = """
            using Contract;
            namespace Feature
            {
                public class DetailView : UIFramework.WindowView<ItemArgs> { }
            }
            """;
        const string client = """
            using Contract;
            public class Client
            {
                public void Read(Bag.DetailView view, Shop.DetailView shop, UIFramework.WindowView<ItemArgs> any)
                {
                    ItemArgsSource first = view.ArgsSource();
                    var other = shop.ArgsSource().Id;
                    var id = any.ArgsSource().Id;
                }
            }
            """;
        var contracts = MetadataReference.CreateFromImage(Emit("Contracts", new[] { args }));
        var bag = MetadataReference.CreateFromImage(Emit("Bag", new[] { feature.Replace("Feature", "Bag") }, contracts));
        var shop = MetadataReference.CreateFromImage(Emit("Shop", new[] { feature.Replace("Feature", "Shop") }, contracts));
        Emit("Client", new[] { client }, contracts, bag, shop);
        const string optional = """
            using Contract;
            public class Inventory
            {
                public object Read(Bag.DetailView page)
                {
                    return page?.ArgsSource().Id;
                }
            }
            """;
        Emit("OptionalClient", new[] { optional }, contracts, bag);
        const string generic = """
            using Contract;
            public class Inventory
            {
                public void Read<T>(T page) where T : Bag.DetailView
                {
                    var id = page.ArgsSource().Id;
                }
            }
            """;
        Emit("GenericClient", new[] { generic }, contracts, bag);
        Emit("DerivedClient", new[] { generic.Replace("Read<T>(T page)", "Read<T, U>(U page) where U : T") }, contracts, bag);
    }
}
