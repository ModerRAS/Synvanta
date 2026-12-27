using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicStoryRewardClaimArgumentStatus { Ready = 0, Rejected = 1, Unavailable = 2 }

/// <summary>Inert documented recvOrderRwd argument fields for one actual local InFlight attempt. No authority or signature.</summary>
public sealed record CyclicStoryRewardClaimArgument(long BatchId, long OrderIdx)
{
    /// <summary>Canonical inert JSON for the documented recvOrderRwd fields only; never sent by this assembly helper.</summary>
    public string ToDocumentedArgumentJson() => System.Text.Json.JsonSerializer.Serialize(new { batchId = BatchId, orderIdx = OrderIdx });
}

public sealed record CyclicStoryRewardClaimArgumentResult(
    CyclicStoryRewardClaimArgumentStatus Status,
    string Reason,
    CyclicStoryRewardClaimArgument? Argument,
    CyclicStoryAttemptLedger? Ledger);