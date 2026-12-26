namespace Synvanta.Automation.FakeAdapter;

/// <summary>The entire fictional external world. These fields are intentionally absent from Contracts and Core.</summary>
public sealed record FakeWorldState(long AccountBalance, long ItemCount, long PlayerLevel);

public enum FakeWorldField
{
    AccountBalance = 0,
    ItemCount = 1,
    PlayerLevel = 2,
}

public enum FakeDeltaOperation
{
    Add = 0,
    Subtract = 1,
}
