using EasyLearn.Api.Conversations;

namespace EasyLearn.Tests;

public sealed class ProviderPolicyTests
{
    private static readonly ProviderRoute Primary = new("primary", true, true, "private", 0m);
    private static readonly ProviderRoute Reserve = Primary with { Model = "reserve" };

    [Fact]
    public void EvenFreeRoutesRequireBothPermissionsAndExplicitModelAndPrivacy()
    {
        Assert.True(ProviderPolicy.CanUse(Primary, true, 0m));
        Assert.False(ProviderPolicy.CanUse(Primary, false, 0m));
        Assert.False(ProviderPolicy.CanUse(Primary with { Allowed = false }, true, 0m));
        Assert.False(ProviderPolicy.CanUse(Primary with { Model = " " }, true, 0m));
        Assert.False(ProviderPolicy.CanUse(Primary with { Privacy = "" }, true, 0m));
    }

    [Fact]
    public void UnknownNegativeAndUnconfirmedZeroPricesAreBlockedEvenWithBudget()
    {
        Assert.False(ProviderPolicy.CanUse(Primary with { MaxCostUsd = null }, true, 1m));
        Assert.False(ProviderPolicy.CanUse(Primary with { MaxCostUsd = -0.01m }, true, 1m));
        Assert.False(ProviderPolicy.CanUse(Primary with { FreeConfirmed = false }, true, 1m));
    }

    [Fact]
    public void KnownPriceMustFitTheExactRemainingBudget()
    {
        var paid = Primary with { FreeConfirmed = false, MaxCostUsd = 0.012m };
        Assert.False(ProviderPolicy.CanUse(paid, true, 0m));
        Assert.False(ProviderPolicy.CanUse(paid, true, 0.011m));
        Assert.True(ProviderPolicy.CanUse(paid, true, 0.012m));
        Assert.True(ProviderPolicy.CanUse(paid, true, 1m));
    }

    [Fact]
    public void FallbackRequiresADifferentApprovedFreeModelWithMatchingPrivacy()
    {
        Assert.True(ProviderPolicy.CanFallback(Primary, Reserve, true));
        Assert.False(ProviderPolicy.CanFallback(Primary, Reserve, false));
        Assert.False(ProviderPolicy.CanFallback(Primary, Primary, true));
        Assert.False(ProviderPolicy.CanFallback(Primary, Reserve with { Model = " PRIMARY " }, true));
        Assert.False(ProviderPolicy.CanFallback(Primary with { Allowed = false }, Reserve, true));
        Assert.False(ProviderPolicy.CanFallback(Primary with { MaxCostUsd = null }, Reserve, true));
        Assert.False(ProviderPolicy.CanFallback(Primary, Reserve with { Privacy = "public" }, true));
        Assert.False(ProviderPolicy.CanFallback(Primary, Reserve with { Allowed = false }, true));
        Assert.False(ProviderPolicy.CanFallback(Primary, Reserve with { FreeConfirmed = false }, true));
        Assert.False(ProviderPolicy.CanFallback(Primary, Reserve with { MaxCostUsd = null }, true));
        Assert.False(ProviderPolicy.CanFallback(Primary, Reserve with { MaxCostUsd = 0.001m }, true));
    }
}
