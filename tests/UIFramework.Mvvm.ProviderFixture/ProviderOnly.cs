using UIFramework.Mvvm;

namespace ProviderFixture;

// The converter is discovered through the assembly registration, with no direct call from the consumer.
public static class Currency
{
    [Converter] public static string Display(int value) => value + " gold";
}
