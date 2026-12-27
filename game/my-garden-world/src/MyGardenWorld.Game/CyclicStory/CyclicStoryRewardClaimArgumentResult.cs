using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicStoryRewardClaimArgumentStatus { Ready = 0, Rejected = 1, Unavailable = 2 }

/// <summary>Inert documented recvOrderRwd argument fields for one actual local InFlight attempt. No authority or signature.</summary>
public sealed record CyclicStoryRewardClaimArgument(long BatchId, long OrderIdx);

public sealed record CyclicStoryRewardClaimArgumentResult(
    CyclicStoryRewardClaimArgumentStatus Status,
    string Reason,
    CyclicStoryRewardClaimArgument? Argument,
    CyclicStoryAttemptLedger? Ledger);