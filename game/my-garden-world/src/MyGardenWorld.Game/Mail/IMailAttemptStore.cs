using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Game.Mail;

/// <summary>Consumer-owned narrow port for the mail coordination workflow. Extends the read-only role with
/// the exclusive lease and write operations the coordinator and lease-holding read-only evaluators use;
/// concrete file/memory implementations depend on this contract rather than consumers depending on an
/// implementation.</summary>
public interface IMailAttemptStore : IReadOnlyMailAttemptStore
{
    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);

    void Write(MailAttemptLedger ledger);
}
