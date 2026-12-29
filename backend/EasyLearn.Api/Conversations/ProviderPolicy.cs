namespace EasyLearn.Api.Conversations;

internal sealed record ProviderRoute(string Model, bool Allowed, bool FreeConfirmed, string Privacy, decimal? MaxCostUsd);

internal static class ProviderPolicy
{
    private static bool Approved(ProviderRoute route) =>
        route.Allowed && !string.IsNullOrWhiteSpace(route.Model) && !string.IsNullOrWhiteSpace(route.Privacy)
        && (route.MaxCostUsd > 0m || (route.MaxCostUsd == 0m && route.FreeConfirmed));

    public static bool CanUse(ProviderRoute route, bool externalAllowed, decimal budgetUsd) =>
        externalAllowed && Approved(route) && route.MaxCostUsd <= budgetUsd;

    public static bool CanFallback(ProviderRoute primary, ProviderRoute fallback, bool externalAllowed) =>
        CanUse(fallback, externalAllowed, 0m) && Approved(primary)
        && primary.Privacy == fallback.Privacy
        && !string.Equals(primary.Model.Trim(), fallback.Model.Trim(), StringComparison.OrdinalIgnoreCase);
}
