namespace MyGardenWorld.Rules.CustomerOrders;

public enum CustomerOrderTriState { Unknown = 0, No = 1, Yes = 2 }

public enum CustomerOrderFulfillmentStatus
{
    NoAction = 0,
    WaitingForInventorySync = 1,
    WaitingForUnknownInformation = 2,
    WaitingForMaterials = 3,
    ReadySubmitCandidate = 4,
    MakeArtCandidate = 5,
}

public sealed record CustomerOrderFulfillmentInputs(
    bool RewardReleasedForInventoryChecks,
    CustomerOrderTriState OrderValidity,
    long RequiredQuantity,
    CustomerOrderTriState FinishedInventoryFresh,
    long? FinishedQuantity,
    CustomerOrderTriState ArtActivated = CustomerOrderTriState.Unknown,
    CustomerOrderTriState ArtRecipeKnown = CustomerOrderTriState.Unknown,
    CustomerOrderTriState MaterialsSufficient = CustomerOrderTriState.Unknown);

public sealed record CustomerOrderFulfillmentDecision(CustomerOrderFulfillmentStatus Status, string Reason);

/// <summary>
/// Pure classification of one order from explicit facts. Results are candidates or waits only; this never submits,
/// crafts, rejects, calls a game interface, or grants authorization. Default tri-states are unknown.
/// </summary>
public static class CustomerOrderFulfillmentRules
{
    public static CustomerOrderFulfillmentDecision Evaluate(CustomerOrderFulfillmentInputs? inputs)
    {
        if (inputs is null || !inputs.RewardReleasedForInventoryChecks) return Decide(CustomerOrderFulfillmentStatus.NoAction, "customer-order-not-released");
        if (inputs.OrderValidity != CustomerOrderTriState.Yes)
            return inputs.OrderValidity == CustomerOrderTriState.No
                ? Decide(CustomerOrderFulfillmentStatus.NoAction, "customer-order-invalid-no-action")
                : Decide(CustomerOrderFulfillmentStatus.WaitingForUnknownInformation, "customer-order-validity-unknown");
        if (inputs.RequiredQuantity <= 0) return Decide(CustomerOrderFulfillmentStatus.WaitingForUnknownInformation, "customer-order-required-quantity-invalid");
        if (inputs.FinishedInventoryFresh != CustomerOrderTriState.Yes || inputs.FinishedQuantity is null)
            return Decide(CustomerOrderFulfillmentStatus.WaitingForInventorySync, "customer-order-finished-inventory-not-fresh");
        if (inputs.FinishedQuantity < 0) return Decide(CustomerOrderFulfillmentStatus.WaitingForInventorySync, "customer-order-finished-quantity-invalid");
        if (inputs.FinishedQuantity >= inputs.RequiredQuantity) return Decide(CustomerOrderFulfillmentStatus.ReadySubmitCandidate, "customer-order-ready-submit-candidate");
        if (inputs.ArtActivated == CustomerOrderTriState.No) return Decide(CustomerOrderFulfillmentStatus.NoAction, "customer-order-art-not-activated");
        if (inputs.ArtActivated != CustomerOrderTriState.Yes) return Decide(CustomerOrderFulfillmentStatus.WaitingForUnknownInformation, "customer-order-art-activation-unknown");
        if (inputs.ArtRecipeKnown == CustomerOrderTriState.No) return Decide(CustomerOrderFulfillmentStatus.NoAction, "customer-order-art-recipe-unavailable");
        if (inputs.ArtRecipeKnown != CustomerOrderTriState.Yes) return Decide(CustomerOrderFulfillmentStatus.WaitingForUnknownInformation, "customer-order-art-recipe-unknown");
        if (inputs.MaterialsSufficient == CustomerOrderTriState.No) return Decide(CustomerOrderFulfillmentStatus.WaitingForMaterials, "customer-order-materials-insufficient");
        if (inputs.MaterialsSufficient != CustomerOrderTriState.Yes) return Decide(CustomerOrderFulfillmentStatus.WaitingForUnknownInformation, "customer-order-materials-unknown");
        return Decide(CustomerOrderFulfillmentStatus.MakeArtCandidate, "customer-order-make-art-candidate");
    }

    private static CustomerOrderFulfillmentDecision Decide(CustomerOrderFulfillmentStatus status, string reason) => new(status, reason);
}
