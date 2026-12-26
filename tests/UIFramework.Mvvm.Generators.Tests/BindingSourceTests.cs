using Microsoft.CodeAnalysis;
using Xunit;
using static UIFramework.Mvvm.Generators.Tests.ControlAdapterTests;

namespace UIFramework.Mvvm.Generators.Tests;

public sealed class BindingSourceTests
{
    private const string Models = """
        #nullable enable
        using UIFramework.Mvvm;
        namespace Domain
        {
            [ViewModel]
            public class WeaponVm
            {
                [FieldNotify] public int Damage { get; set; }
            }
            [ViewModel]
            public class PlayerVM
            {
                [FieldNotify] public WeaponVm? Weapon { get; set; }
                [FieldNotify] public string Name { get; set; } = "";
                public int Counter { get; private set; }
                [Command] public void Buy() { }
            }
        }
        """;

    private const string Arguments = """
        using Domain;
        using UIFramework.Mvvm;
        namespace Screens
        {
            [ViewModel]
            public readonly struct EquipmentArgs
            {
                public readonly PlayerVM Player;
                public readonly PlayerVM Preview;
                public int ItemId { get; }
                public static int Count => 0;
                [Command] public void Ignore()
                {
                }
            }
        }
        """;

    private const string Client = """
        using Domain;
        using UIFramework;
        using UIFramework.Mvvm;
        namespace Screens
        {
            public sealed partial class Equipment : WindowView<EquipmentArgs>
            {
                private string label;
                protected override void OnCreate()
                {
                    EquipmentArgsSource args = this.ArgsSource();
                    PropertyRef<WindowView<EquipmentArgs>, int> id = args.ItemId;
                    var damage = args.Player.Weapon.Damage.WhenNull(0);
                    Bind.TwoWay(this, damage, static (v, value) => v.label = value.ToString(),
                        static (v, edit) => () => { });
                    CommandRef<PlayerVM> command = args.Player.Buy;
                    Bind.Apply(this, id, static (v, value) => v.label = value.ToString());
                    Bind.Apply(this, damage, args.Preview.Name, static (v, n, name) => v.label = name + n);
                    Bind.Apply(this, damage, args.Preview.Weapon.Damage, id,
                        static (v, a, b, c) => v.label = (a + b + c).ToString());
                }
            }

            public sealed class PlayerPage : WindowView<PlayerVM>
            {
                public void BindPlayer(PlayerVM fixedPlayer, BindingSource<PlayerVM> selected)
                {
                    PlayerVMSource player = this.ArgsSource();
                    PropertyRef<PlayerVM, string> name = fixedPlayer.AsSource().Name;
                    CommandRef<PlayerVM> buy = selected.AsSource().Buy;
                    this.GetBinder().Apply(this, player.Name, static (view, text) => { });
                }
            }
        }
        """;

    [Fact]
    public void ExternalViewsCanReadOnlyThePublicParametersProperty()
    {
        var models = MetadataReference.CreateFromImage(Emit("Domain", new[] { Models }));
        const string read = "public EquipmentArgs Current => this.Parameters;";
        var client = Client.Replace("private string label;", "private string label; " + read);
        Emit("Screens", new[] { Arguments, client }, models);
        var invalid = client.Replace("this.Parameters", "this.CommittedParameters");
        var result = Generate("Screens", new[] { Arguments, invalid }, models);
        Assert.Equal("CS1061", Assert.Single(result.Errors).Id);
    }

    [Fact]
    public void ConsumersCompileWithLocalAndReferencedSources()
    {
        Emit("Game", new[] { Models, Arguments, Client });
        var models = MetadataReference.CreateFromImage(Emit("Domain", new[] { Models }));
        Emit("Screens", new[] { Arguments, Client }, models);
        var arguments = MetadataReference.CreateFromImage(Emit("Contracts", new[] { Arguments }, models));
        Emit("Screens", new[] { Client }, models, arguments);
    }

    [Fact]
    public void GeneratedSourcesExcludeStackOnlyMembersAndReadInitProperties()
    {
        const string source = """
            using System;
            using UIFramework.Mvvm;
            [ViewModel]
            public class InventoryVm
            {
                private int _slot;
                public ref int Slot => ref _slot;
                public ref readonly int Preview => ref _slot;
                public ReadOnlySpan<byte> Bytes => default;
                public int Id { get; init; }
            }
            """;
        var result = Generate("Inventory", new[] { source });
        Assert.Empty(result.Errors);
        var members = result.Output.GetTypeByMetadataName("InventoryVmSource")!.GetMembers().OfType<IPropertySymbol>();
        Assert.Equal("Id", Assert.Single(members).Name);
    }

    [Fact]
    public void GlobalViewModelAndInheritedMembersMatchWovenSurface()
    {
        const string source = """
            using UIFramework.Mvvm;
            namespace UIFramework.Mvvm.Unity
            {
                public abstract class GlobalViewModel { }
            }
            namespace Shop
            {
                public class WalletVm : UIFramework.Mvvm.Unity.GlobalViewModel
                {
                    [FieldNotify] public int Gold { get; set; }
                    [Command] public void Spend() { }
                }
                public sealed class SharedWalletVm : WalletVm
                {
                    public void Attach()
                    {
                        PropertyRef<SharedWalletVm, int> balance = this.AsSource().Gold;
                        CommandRef<SharedWalletVm> purchase = this.AsSource().Spend;
                    }
                }
            }
            """;
        Emit("UnityConsumer", new[] { source });
    }

    [Theory]
    [InlineData("args.ItemId", "args.Player.Name", "CS0029")]
    [InlineData("args.ItemId", "args.Count", "CS1061")]
    [InlineData("args.Player.Buy", "args.Ignore", "CS1061")]
    [InlineData("fixedPlayer.AsSource().Name", "fixedPlayer.AsSource().Missing", "CS1061")]
    public void InvalidPathsFailAtCompileTime(string original, string replacement, string code)
    {
        var result = Generate("Invalid", new[] { Models, Arguments, Client.Replace(original, replacement) });
        Assert.Equal(code, Assert.Single(result.Errors).Id);
    }
}
