namespace MyGardenWorld.Rules.FlowerRack;

public sealed record FlowerRackMaterialCost(long MaterialId, long Required);

public sealed record FlowerRackMakeRequest(long TargetArtId, IReadOnlyList<FlowerRackMaterialCost> Recipe);

public sealed record FlowerRackMakeEligibility(bool CanMake, string Reason);

/// <summary>
/// Pure default-off make gate for flower art (R-02/R-03/R-04). The target must be on the controlled
/// allow-list and have a complete recipe; after paying the recipe, every material must still cover
/// the full future order demand (not merely the shortfall), so making art can never starve orders.
/// Pure only: no request is built, sent or retried here.
/// </summary>
public static class FlowerRackMakeEligibilityRules
{
    public const string ReasonDisabled = "flower-rack-make-disabled";
    public const string ReasonTargetNotAllowed = "flower-rack-target-not-allowed";
    public const string ReasonRecipeMissing = "flower-rack-recipe-missing";
    public const string ReasonOrderDemandUnknown = "flower-rack-order-demand-unknown";
    public const string ReasonInvalidInput = "flower-rack-make-input-invalid";
    public const string ReasonMaterialShortage = "flower-rack-material-shortage";
    public const string ReasonOrderPressure = "flower-rack-order-pressure";
    public const string ReasonEligible = "flower-rack-make-eligible";

    public static FlowerRackMakeEligibility Evaluate(
        bool enabled,
        IReadOnlyCollection<long> allowedArtIds,
        IReadOnlyDictionary<long, long> inventory,
        IReadOnlyDictionary<long, long> orderDemand,
        FlowerRackMakeRequest request,
        bool orderDemandKnown)
    {
        if (!enabled) return new(false, ReasonDisabled);
        if (allowedArtIds is null || inventory is null || orderDemand is null || request is null
            || request.Recipe is null || request.TargetArtId <= 0)
            return new(false, ReasonInvalidInput);
        if (!allowedArtIds.Contains(request.TargetArtId)) return new(false, ReasonTargetNotAllowed);
        if (request.Recipe.Count == 0) return new(false, ReasonRecipeMissing);
        if (!orderDemandKnown) return new(false, ReasonOrderDemandUnknown);

        var seen = new HashSet<long>();
        foreach (var cost in request.Recipe)
        {
            if (cost is null || cost.MaterialId <= 0 || cost.Required <= 0 || !seen.Add(cost.MaterialId))
                return new(false, ReasonInvalidInput);
            if (inventory.TryGetValue(cost.MaterialId, out var stock) && stock < 0
                || orderDemand.TryGetValue(cost.MaterialId, out var demand) && demand < 0)
                return new(false, ReasonInvalidInput);
        }

        foreach (var cost in request.Recipe)
        {
            var stock = inventory.TryGetValue(cost.MaterialId, out var s) ? s : 0;
            if (stock < cost.Required) return new(false, ReasonMaterialShortage);
            var demand = orderDemand.TryGetValue(cost.MaterialId, out var d) ? d : 0;
            if (stock - cost.Required < demand) return new(false, ReasonOrderPressure);
        }
        return new(true, ReasonEligible);
    }
}