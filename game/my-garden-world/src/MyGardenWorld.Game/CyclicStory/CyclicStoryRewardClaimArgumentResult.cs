using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicStoryRewardClaimArgumentStatus { Ready = 0, Rejected = 1, Unavailable = 2 }

/// <summary>Inert documented recvOrderRwd argument fields for one actual local InFlight attempt. No authority or signature.</summary>
public sealed record CyclicStoryRewardClaimArgument
{
    public CyclicStoryRewardClaimArgument(long batchId, long orderIdx)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchId);
        ArgumentOutOfRangeException.ThrowIfNegative(orderIdx);
        _batchId = batchId; _orderIdx = orderIdx;
    }

    private readonly long _batchId;
    private readonly long _orderIdx;
    public long BatchId { get => _batchId; init { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(BatchId)); _batchId = value; } }
    public long OrderIdx { get => _orderIdx; init { ArgumentOutOfRangeException.ThrowIfNegative(value, nameof(OrderIdx)); _orderIdx = value; } }

    public void Deconstruct(out long batchId, out long orderIdx)
    {
        batchId = BatchId; orderIdx = OrderIdx;
    }

    /// <summary>Canonical inert JSON for the documented recvOrderRwd fields only; never sent by this assembly helper.</summary>
    public string ToDocumentedArgumentJson() => CyclicStoryRewardClaimArgumentCodec.SerializeDocumentedArgumentJson(this);
}

public sealed record CyclicStoryRewardClaimArgumentResult(
    CyclicStoryRewardClaimArgumentStatus Status,
    string Reason,
    CyclicStoryRewardClaimArgument? Argument,
    CyclicStoryAttemptLedger? Ledger);