using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class CustomerOrderFulfillmentRulesTests
{
    private static CustomerOrderFulfillmentInputs Ready() => new(true, CustomerOrderTriState.Yes, 2, CustomerOrderTriState.Yes, 2);

    [Fact]
    public void Release_validity_and_fresh_known_finished_stock_are_required_before_ready_candidate()
    {
        Assert.Equal("customer-order-not-released", CustomerOrderFulfillmentRules.Evaluate(null).Reason);
        Assert.Equal("customer-order-not-released", CustomerOrderFulfillmentRules.Evaluate(Ready() with { RewardReleasedForInventoryChecks = false }).Reason);
        Assert.Equal("customer-order-validity-unknown", CustomerOrderFulfillmentRules.Evaluate(Ready() with { OrderValidity = CustomerOrderTriState.Unknown }).Reason);
        Assert.Equal("customer-order-invalid-no-action", CustomerOrderFulfillmentRules.Evaluate(Ready() with { OrderValidity = CustomerOrderTriState.No }).Reason);
        Assert.Equal("customer-order-required-quantity-invalid", CustomerOrderFulfillmentRules.Evaluate(Ready() with { RequiredQuantity = 0 }).Reason);
        Assert.Equal("customer-order-finished-inventory-not-fresh", CustomerOrderFulfillmentRules.Evaluate(Ready() with { FinishedInventoryFresh = CustomerOrderTriState.Unknown }).Reason);
        Assert.Equal("customer-order-finished-inventory-not-fresh", CustomerOrderFulfillmentRules.Evaluate(Ready() with { FinishedQuantity = null }).Reason);
        Assert.Equal("customer-order-finished-quantity-invalid", CustomerOrderFulfillmentRules.Evaluate(Ready() with { FinishedQuantity = -1 }).Reason);
        var ready = CustomerOrderFulfillmentRules.Evaluate(Ready()); Assert.Equal(CustomerOrderFulfillmentStatus.ReadySubmitCandidate, ready.Status); Assert.Equal("customer-order-ready-submit-candidate", ready.Reason);
        var enough = CustomerOrderFulfillmentRules.Evaluate(Ready() with { FinishedQuantity = 5 }); Assert.Equal(CustomerOrderFulfillmentStatus.ReadySubmitCandidate, enough.Status);
        var craftedNotSynced = CustomerOrderFulfillmentRules.Evaluate(Ready() with { FinishedInventoryFresh = CustomerOrderTriState.Unknown, FinishedQuantity = 0 });
        Assert.Equal(CustomerOrderFulfillmentStatus.WaitingForInventorySync, craftedNotSynced.Status);
    }

    [Fact]
    public void Short_inventory_making_is_only_a_candidate_when_activation_recipe_and_materials_are_explicitly_yes()
    {
        var make = CustomerOrderFulfillmentRules.Evaluate(Ready() with { FinishedQuantity = 1, ArtActivated = CustomerOrderTriState.Yes, ArtRecipeKnown = CustomerOrderTriState.Yes, MaterialsSufficient = CustomerOrderTriState.Yes });
        Assert.Equal(CustomerOrderFulfillmentStatus.MakeArtCandidate, make.Status); Assert.Equal("customer-order-make-art-candidate", make.Reason);
        Assert.Equal("customer-order-art-not-activated", CustomerOrderFulfillmentRules.Evaluate(Ready() with { FinishedQuantity = 1, ArtActivated = CustomerOrderTriState.No }).Reason);
        Assert.Equal("customer-order-art-activation-unknown", CustomerOrderFulfillmentRules.Evaluate(Ready() with { FinishedQuantity = 1, ArtActivated = CustomerOrderTriState.Unknown }).Reason);
        Assert.Equal("customer-order-art-recipe-unavailable", CustomerOrderFulfillmentRules.Evaluate(Ready() with { FinishedQuantity = 1, ArtActivated = CustomerOrderTriState.Yes, ArtRecipeKnown = CustomerOrderTriState.No }).Reason);
        Assert.Equal("customer-order-art-recipe-unknown", CustomerOrderFulfillmentRules.Evaluate(Ready() with { FinishedQuantity = 1, ArtActivated = CustomerOrderTriState.Yes, ArtRecipeKnown = CustomerOrderTriState.Unknown }).Reason);
        Assert.Equal("customer-order-materials-insufficient", CustomerOrderFulfillmentRules.Evaluate(Ready() with { FinishedQuantity = 1, ArtActivated = CustomerOrderTriState.Yes, ArtRecipeKnown = CustomerOrderTriState.Yes, MaterialsSufficient = CustomerOrderTriState.No }).Reason);
        Assert.Equal("customer-order-materials-unknown", CustomerOrderFulfillmentRules.Evaluate(Ready() with { FinishedQuantity = 1, ArtActivated = CustomerOrderTriState.Yes, ArtRecipeKnown = CustomerOrderTriState.Yes, MaterialsSufficient = CustomerOrderTriState.Unknown }).Reason);
    }

    [Fact]
    public void Default_unknown_facts_never_create_candidates_and_waiting_states_are_not_terminal_actions()
    {
        var minimal = new CustomerOrderFulfillmentInputs(true, CustomerOrderTriState.Yes, 1, CustomerOrderTriState.Yes, 0);
        Assert.Equal(CustomerOrderFulfillmentStatus.WaitingForUnknownInformation, CustomerOrderFulfillmentRules.Evaluate(minimal).Status);
        Assert.Equal(CustomerOrderFulfillmentStatus.WaitingForUnknownInformation, CustomerOrderFulfillmentRules.Evaluate(minimal with { ArtActivated = CustomerOrderTriState.Yes }).Status);
        Assert.Equal(CustomerOrderFulfillmentStatus.WaitingForUnknownInformation, CustomerOrderFulfillmentRules.Evaluate(minimal with { ArtActivated = CustomerOrderTriState.Yes, ArtRecipeKnown = CustomerOrderTriState.Yes }).Status);
        var unknownEnum = CustomerOrderFulfillmentRules.Evaluate(minimal with { OrderValidity = (CustomerOrderTriState)99 });
        Assert.Equal(CustomerOrderFulfillmentStatus.WaitingForUnknownInformation, unknownEnum.Status); Assert.Equal("customer-order-validity-unknown", unknownEnum.Reason);
    }
}
