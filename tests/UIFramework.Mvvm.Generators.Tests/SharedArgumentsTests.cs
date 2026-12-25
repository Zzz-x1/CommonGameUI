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
                [UIFramework.Mvvm.ViewModel]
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
        const string args = "namespace Contract { [UIFramework.Mvvm.ViewModel] public readonly struct ItemArgs { public int Id { get; } } }";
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
        var withoutGenerator = Compile("Client", new[] { client }, contracts, bag, shop);
        using var clientImage = new MemoryStream();
        var emitted = withoutGenerator.Emit(clientImage);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        var generated = Generate("Client", new[] { client }, contracts, bag, shop);
        Assert.Empty(generated.Errors);
        foreach (var reference in new[] { bag, shop })
        {
            var assembly = (IAssemblySymbol)generated.Output.GetAssemblyOrModuleSymbol(reference)!;
            Assert.Null(assembly.GetTypeByMetadataName("Contract.ItemArgsSource"));
        }
        Assert.Null(generated.Output.Assembly.GetTypeByMetadataName("Contract.ItemArgsSource"));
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

    [Fact]
    public void PlainArgumentsWorkWithoutGrantingBindingAccess()
    {
        const string source = """
            public readonly struct ItemArgs { public int Id { get; } }
            public sealed partial class Page : UIFramework.WindowView<ItemArgs>
            {
                public int Read() => Parameters.Id;
            }
            """;
        var page = Generate("Page", new[] { source });
        Assert.Empty(page.Errors);
        Assert.Null(page.Output.GetTypeByMetadataName("ItemArgsSource"));
        var invalid = Generate("Client", new[] { source.Replace("int Read() => Parameters.Id", "object Read() => this.ArgsSource()") });
        Assert.Equal("CS1061", Assert.Single(invalid.Errors).Id);
    }

    [Fact]
    public void ConsumersCannotManufactureSourcesForAnUnmarkedContract()
    {
        const string contract = """
            namespace Contract
            {
                public struct Entry { public int Id; }
                public class Page : UIFramework.WindowView<Entry> { }
            }
            """;
        var assembly = MetadataReference.CreateFromImage(Emit("Contract", new[] { contract }));
        var result = Generate("Consumer", new[] { """
            using Contract;
            public class Reader
            {
                public object Read<T>(T page) where T : Page => page.ArgsSource();
            }
            """ }, assembly);
        Assert.Equal("CS1061", Assert.Single(result.Errors).Id);
        Assert.Null(result.Output.Assembly.GetTypeByMetadataName("Contract.EntrySource"));
    }

    [Fact]
    public void SnapshotVisibilityFollowsTheDeclarationAndItsOwners()
    {
        var result = Generate("Contract", new[] { """
            using UIFramework.Mvvm;
            namespace Shared
            {
                [ViewModel] public struct PublicArgs { public int Id; }
                [ViewModel] internal struct InternalArgs { public int Id; }
                [ViewModel] public struct GenericArgs<T> { public T Id; }
                internal class Shop
                {
                    [ViewModel] public struct Args { public int Id; }
                    [ViewModel] private struct PrivateArgs { public int Id; }
                    [ViewModel] protected internal struct SharedArgs { public int Id; }
                }
            }
            """ });
        Assert.Empty(result.Errors);
        foreach (var suffix in new[] { "Source", "SourceExtensions" })
        {
            var assembly = result.Output.Assembly;
            Assert.Equal(Accessibility.Public, assembly.GetTypeByMetadataName("Shared.PublicArgs" + suffix)?.DeclaredAccessibility);
            Assert.Equal(Accessibility.Internal, assembly.GetTypeByMetadataName("Shared.InternalArgs" + suffix)?.DeclaredAccessibility);
            Assert.Equal(Accessibility.Internal, assembly.GetTypeByMetadataName("Shared.Shop_Args" + suffix)?.DeclaredAccessibility);
            Assert.Equal(Accessibility.Internal, assembly.GetTypeByMetadataName("Shared.Shop_SharedArgs" + suffix)?.DeclaredAccessibility);
            Assert.Null(assembly.GetTypeByMetadataName("Shared.GenericArgs" + suffix));
            Assert.Null(assembly.GetTypeByMetadataName("Shared.Shop_PrivateArgs" + suffix));
        }
    }

    [Fact]
    public void AnnotatedStructMembersRemainValuesBesideASameNamedClassModel()
    {
        const string source = """
            using UIFramework;
            using UIFramework.Mvvm;
            namespace Models
            {
                [ViewModel] public class Item
                {
                    [FieldNotify] public Contract.Item Selected { get; set; }
                    [Command] public void Buy() { }
                }
            }
            namespace Contract
            {
                [ViewModel] public struct Item { public int Id { get; set; } }
                [ViewModel] public struct Args
                {
                    public Item Snapshot;
                    public Models.Item Player;
                }
                public class Page : WindowView<Args>
                {
                    public void Read()
                    {
                        var args = this.ArgsSource();
                        PropertyRef<WindowView<Args>, Item> snapshot = args.Snapshot;
                        PropertyRef<Models.Item, Item> selected = args.Player.Selected;
                        CommandRef<Models.Item> buy = args.Player.Buy;
                    }
                }
            }
            """;
        Emit("Game", new[] { source });
        var invalid = Generate("Invalid", new[] { source.Replace("var args = this.ArgsSource();", "var args = this.ArgsSource(); var bad = new Item().AsSource();") });
        Assert.Equal("CS1061", Assert.Single(invalid.Errors).Id);
    }
}
