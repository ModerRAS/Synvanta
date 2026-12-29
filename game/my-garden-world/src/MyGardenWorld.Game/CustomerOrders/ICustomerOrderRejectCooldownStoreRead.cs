using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Game.CustomerOrders;

/// <summary>Read-only consumer-owned port for the customer-order reject cooldown file: read plus the read-only-file probe.
/// The probe encapsulates the file-attribute check so consumers never touch System.IO or the store path.</summary>
public interface ICustomerOrderRejectCooldownStoreRead
{
    CustomerOrderRejectCooldownFileRead Read();
    bool IsExistingReadOnlyFile();
}
