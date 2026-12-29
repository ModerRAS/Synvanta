using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Game.CustomerOrders;

/// <summary>Consumer-owned narrow port for the customer-order reject cooldown workflow: lease, read and write only.</summary>
public interface ICustomerOrderRejectCooldownStore : ICustomerOrderRejectCooldownStoreRead
{
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(CustomerOrderRejectCooldownSnapshot snapshot);
}
