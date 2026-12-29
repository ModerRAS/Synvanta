using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Game.CustomerOrders;

/// <summary>Read-only consumer-owned port for the customer-order submit attempt file.</summary>
public interface ICustomerOrderSubmitAttemptStoreRead
{
    CustomerOrderSubmitAttemptFileRead Read();
}
