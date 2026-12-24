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

    private const string Client = """
        using Domain;
        using UIFramework;
        using UIFramework.Mvvm;
        namespace Screens
        {
            public readonly struct EquipmentArgs
            {
                public readonly PlayerVM Player;
                public readonly PlayerVM Preview;
                public int ItemId { get; }
                public static int Count => 0;
            }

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
                    PlayerSource player = this.ArgsSource();
                    PropertyRef<PlayerVM, string> name = fixedPlayer.AsSource().Name;
                    CommandRef<PlayerVM> buy = selected.AsSource().Buy;
                    this.GetBinder().Apply(this, player.Name, static (view, text) => { });
                }
            }
        }
        """;

    [Fact]
    public void ConsumersCompileWithLocalAndReferencedSources()
    {
        Emit("Game", new[] { Models, Client });
        var models = MetadataReference.CreateFromImage(Emit("Domain", new[] { Models }));
        Emit("Screens", new[] { Client }, models);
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
    [InlineData("fixedPlayer.AsSource().Name", "fixedPlayer.AsSource().Missing", "CS1061")]
    public void InvalidPathsFailAtCompileTime(string original, string replacement, string code)
    {
        var result = Generate("Invalid", new[] { Models, Client.Replace(original, replacement) });
        Assert.Equal(code, Assert.Single(result.Errors).Id);
    }
}
