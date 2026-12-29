using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.Persistence;

/// <summary>Opaque cooperative exclusive lease returned by the persistence port. Disposing releases it.</summary>
public interface ILedgerLease : IDisposable { }

/// <summary>High-level persistence port consumed by ledger stores. Concrete file-system mechanics implement this
/// contract; stores must not reference the implementation or any static storage engine directly.</summary>
public interface IAtomicLedgerStorage
{
    /// <summary>Rejects blank paths and returns the normalized absolute path.</summary>
    string NormalizePath(string path, string paramName = "path");

    /// <summary>Reads UTF-8 text. Missing means only the target/directory does not exist; all other expected
    /// IO or permission failures are Invalid and must not be treated as an empty ledger.</summary>
    LedgerFileReadKind TryReadText(string path, out string? text);

    /// <summary>Durably and atomically replaces the target while preserving the existing rollback/read-back
    /// contract. Expected IO, permission, argument or verification failures return false.</summary>
    bool TryWriteTextAtomic(string path, string text);

    /// <summary>Acquires a cross-process cooperative exclusive lock for the path. Busy or unavailable returns null
    /// with an error; releasing the returned lease must not delete the persistent lock file.</summary>
    ILedgerLease? TryAcquireExclusiveLock(string path, string errorPrefix, out string? errorMessage);
}