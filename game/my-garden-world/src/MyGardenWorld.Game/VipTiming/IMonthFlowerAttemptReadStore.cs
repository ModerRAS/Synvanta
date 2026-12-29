using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Game.VipTiming;

/// <summary>Consumer-owned read-only port for the month-flower purchase preflight. It exposes only the
/// read operation the preflight actually uses; concrete file/memory implementations depend on this
/// contract rather than the preflight depending on an implementation.</summary>
public interface IMonthFlowerAttemptReadStore
{
    MonthFlowerAttemptFileRead Read();
}

/// <summary>Read port extended with exclusive-lease acquisition for the under-lease preflight variant.</summary>
public interface IMonthFlowerAttemptLeasedReadStore : IMonthFlowerAttemptReadStore
{
    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
}

/// <summary>Write port for the month-flower attempt coordinator: leased read plus durable write of the
/// next attempt state. The coordinator depends only on this contract, never on a concrete file store.</summary>
public interface IMonthFlowerAttemptStore : IMonthFlowerAttemptLeasedReadStore
{
    void Write(MonthFlowerAttemptState state);
}
