using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Game.CustomerOrders;

/// <summary>Consumer-owned narrow port for the customer-order submit attempt workflow: lease, read and write only.</summary>
public interface ICustomerOrderSubmitAttemptStore : ICustomerOrderSubmitAttemptStoreRead
{
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(CustomerOrderSubmitAttemptLedger ledger);
}
