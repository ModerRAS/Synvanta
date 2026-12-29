using MyGardenWorld.Rules.CustomerOrders;

using MyGardenWorld.Game.LedgerStorage;



namespace MyGardenWorld.Game.CustomerOrders;



public enum CustomerOrderRejectCooldownFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record CustomerOrderRejectCooldownFileRead(

    CustomerOrderRejectCooldownFileStatus Status,

    CustomerOrderRejectCooldownSnapshot? Snapshot,

    string? Error);



/// <summary>

/// Explicit-path storage for the account-scoped NPC rejection-failure cooldown snapshot. It never records a

/// failure, executes a rejection, clears expired entries or claims a dispatch. Optional leases are cooperative

/// only; Read and Write never acquire one automatically.

/// </summary>

public sealed class CustomerOrderRejectCooldownFileStore

{

    private readonly string _path;

    private readonly object _gate = new();



    public CustomerOrderRejectCooldownFileStore(string path)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit customer-order reject cooldown path is required.");

        _path = Path.GetFullPath(path);

    }



    public string FullPath => _path;



    public CustomerOrderRejectCooldownFileRead Read()

    {

        lock (_gate)

        {

            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(CustomerOrderRejectCooldownFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(CustomerOrderRejectCooldownFileStatus.Invalid, null, "customer-order-cooldown-file-read-failed");

                default:

                    return CustomerOrderRejectCooldownCodec.TryDeserialize(text!, out var Snapshot, out var error)

                        ? new(CustomerOrderRejectCooldownFileStatus.Valid, Snapshot, null)

                        : new(CustomerOrderRejectCooldownFileStatus.Invalid, null, error ?? "customer-order-cooldown-file-invalid");

            }

        }

    }



    public void Write(CustomerOrderRejectCooldownSnapshot snapshot)

    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var json = CustomerOrderRejectCooldownCodec.Serialize(snapshot);

        lock (_gate)

        {

            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");

            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");

        }

    }



    public CustomerOrderRejectCooldownFileLease? TryAcquireExclusiveLease(out string? error)

    {

        lock (_gate)

        {

            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "customer-order-cooldown-file", out error);

            return stream is null ? null : new CustomerOrderRejectCooldownFileLease(stream);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class CustomerOrderRejectCooldownFileLease : IDisposable

{

    private FileStream? _stream;

    internal CustomerOrderRejectCooldownFileLease(FileStream stream) => _stream = stream;

    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();

}

