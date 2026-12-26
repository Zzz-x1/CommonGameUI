using System.ComponentModel;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed class WovenPropertyTests
{
    public readonly ref struct Buffer
    {
    }

    [ViewModel]
    public class Player
    {
        private int _score;
        public ReadOnlySpan<byte> Bytes => default;
        public Span<int> Scores => default;
        public Buffer Temporary => default;
        public ref int Current => ref _score;
        public ref readonly int Previous => ref _score;
        public int Id { get; init; }
        [FieldNotify] public int Gold { get; set; }
    }

    [ViewModel]
    public sealed class RankedPlayer : Player
    {
        [FieldNotify] public int Season { get; init; }
    }

    [ViewModel]
    public class Offer
    {
        [FieldNotify] public Player Owner { get; set; } = new();
        [FieldNotify("Owner.Gold")] public virtual int Price => Owner.Gold;
        [FieldNotify(nameof(Price))] public bool Free => Price == 0;
    }

    [ViewModel]
    public sealed class LocalOffer : Offer
    {
        [FieldNotify] public int Cost { get; set; }
        [FieldNotify(nameof(Cost))] public override int Price => Cost;
    }

    [Fact]
    public void StackOnlyMembersNeverEnterTheObjectAccessors()
    {
        foreach (var player in new Player[] { new Player(), new RankedPlayer() })
        {
            var vm = (IMvvmObject)player;
            vm.Write(nameof(Player.Gold), 15);
            Assert.Equal(15, vm.Read(nameof(Player.Gold)));
            foreach (var name in new[] { "Bytes", "Scores", "Temporary", "Current", "Previous" })
            {
                Assert.DoesNotContain(vm.Describe(), member => member.Name == name);
                Assert.Throws<KeyNotFoundException>(() => vm.Read(name));
            }
        }
    }

    [Fact]
    public void InitOnlyMembersCanBeReadButCannotBeEditedAfterConstruction()
    {
        var player = new RankedPlayer { Id = 7, Season = 9 };
        var vm = (IMvvmObject)(object)player;
        foreach (var name in new[] { nameof(Player.Id), nameof(RankedPlayer.Season) })
        {
            Assert.False(vm.Describe().Single(member => member.Name == name).Writable);
            Assert.Throws<KeyNotFoundException>(() => vm.Write(name, 42));
        }
        Assert.Equal(7, vm.Read(nameof(Player.Id)));
        Assert.Equal(9, vm.Read(nameof(RankedPlayer.Season)));
    }

    [Fact]
    public void LocalOverrideDropsTheLastInheritedPathAndPreservesDependents()
    {
        var offer = new LocalOffer();
        var model = (IMvvmObject)(object)offer;
        var changes = new List<string?>();
        PropertyChangedEventHandler listener = (_, args) => changes.Add(args.PropertyName);
        model.PropertyChanged += listener;
        offer.Owner.Gold++;
        Assert.Empty(changes);
        offer.Cost++;
        Assert.Equal(new[] { "Cost", "Price", "Free" }, changes);
        model.PropertyChanged -= listener;

        var original = new Offer();
        var parent = (IMvvmObject)original;
        changes.Clear();
        parent.PropertyChanged += listener;
        original.Owner.Gold++;
        Assert.Equal(new[] { "Price", "Free" }, changes);
        parent.PropertyChanged -= listener;
    }
}
