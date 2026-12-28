namespace MyGardenWorld.Rules.FlowerRack;

public enum FlowerRackMakeReceiptVerdict
{
    Confirmed = 0,
    Indeterminate = 1,
    Failed = 2,
}

public sealed record FlowerRackMakeReceipt(FlowerRackMakeReceiptVerdict Verdict, string Reason);

/// <summary>
/// Pure receipt evaluation for one flower-art make (R-12). A successful response only proves
/// the request was received: confirmation needs every recipe material to drop by exactly its
/// required amount and the target art inventory to increase. Partial, unknown or mismatched
/// evidence stays indeterminate (never resend: materials may already be consumed).
/// </summary>
public static class FlowerRackMakeReceiptRules
{
    public const string ReasonConfirmed = "flower-rack-make-confirmed";
    public const string ReasonIndeterminate = "flower-rack-make-indeterminate";
    public const string ReasonFailed = "flower-rack-make-failed";

    public static FlowerRackMakeReceipt Evaluate(
        IReadOnlyList<FlowerRackMaterialCost> recipe,
        IReadOnlyDictionary<long, long> inventoryBefore,
        IReadOnlyDictionary<long, long> inventoryAfter,
        long targetArtId,
        long? artCountBefore,
        long? artCountAfter)
    {
        if (recipe is null || recipe.Count == 0 || inventoryBefore is null || inventoryAfter is null
            || targetArtId <= 0 || artCountBefore is null || artCountAfter is null)
            return new(FlowerRackMakeReceiptVerdict.Indeterminate, ReasonIndeterminate);
        if (artCountAfter.Value <= artCountBefore.Value)
            return new(FlowerRackMakeReceiptVerdict.Indeterminate, ReasonIndeterminate);
        var seen = new HashSet<long>();
        foreach (var cost in recipe)
        {
            if (cost is null || cost.MaterialId <= 0 || cost.Required <= 0 || !seen.Add(cost.MaterialId))
                return new(FlowerRackMakeReceiptVerdict.Indeterminate, ReasonIndeterminate);
            var before = inventoryBefore.TryGetValue(cost.MaterialId, out var b) ? b : 0;
            var after = inventoryAfter.TryGetValue(cost.MaterialId, out var a) ? a : 0;
            if (before < cost.Required || after < 0 || before - after != cost.Required)
                return new(FlowerRackMakeReceiptVerdict.Indeterminate, ReasonIndeterminate);
        }
        return new(FlowerRackMakeReceiptVerdict.Confirmed, ReasonConfirmed);
    }

    /// <summary>Business failure is the only definitive negative verdict; anything else is pending.</summary>
    public static FlowerRackMakeReceipt Failed(string reason) => new(FlowerRackMakeReceiptVerdict.Failed, reason);
}