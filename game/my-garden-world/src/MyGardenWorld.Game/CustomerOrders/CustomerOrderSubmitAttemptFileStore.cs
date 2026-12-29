using MyGardenWorld.Rules.CustomerOrders;
using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.CustomerOrders;

public enum CustomerOrderSubmitAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record CustomerOrderSubmitAttemptFileRead(CustomerOrderSubmitAttemptFileStatus Status, CustomerOrderSubmitAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure customer-order submit attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class CustomerOrderSubmitAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public CustomerOrderSubmitAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit customer-order submit attempt path is required.");
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public CustomerOrderSubmitAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(CustomerOrderSubmitAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(CustomerOrderSubmitAttemptFileStatus.Invalid, null, "customer-order-submit-attempt-file-read-failed");
                default:
                    return CustomerOrderSubmitAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)
                        ? new(CustomerOrderSubmitAttemptFileStatus.Valid, Ledger, null)
                        : new(CustomerOrderSubmitAttemptFileStatus.Invalid, null, error ?? "customer-order-submit-attempt-file-invalid");
            }
        }
    }

    public void Write(CustomerOrderSubmitAttemptLedger ledger)
    {
        var json = CustomerOrderSubmitAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

    public CustomerOrderSubmitAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "customer-order-submit-attempt-file", out error);
            return stream is null ? null : new CustomerOrderSubmitAttemptFileLease(stream);
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class CustomerOrderSubmitAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal CustomerOrderSubmitAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
