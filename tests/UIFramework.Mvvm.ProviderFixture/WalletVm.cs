using UIFramework.Mvvm;

namespace ProviderFixture;

[ViewModel]
public sealed class WalletVm
{
    [FieldNotify] public int Gold { get; set; }

    public override bool Equals(object? obj)
    {
        return obj is WalletVm wallet && wallet.Gold == Gold;
    }

    public override int GetHashCode()
    {
        return Gold;
    }
}
