namespace Synvanta.Automation.FakeAdapter;

/// <summary>Injectable fictional outcomes for a single DispatchAsync call. NextActionBehavior stays set until changed.</summary>
public enum FakeActionBehavior
{
    Succeed = 0,
    RejectWithoutEffect = 1,
    ExecuteButReject = 2,
    LoseResponseAfterApply = 3,
    TimeoutAfterApply = 4,
    TimeoutWithoutApplying = 5,
    SucceedWithoutCausalProof = 6,
    EventOnlyThenState = 7,
    SucceedWithBonus = 8,
}