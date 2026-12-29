using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

/// <summary>Contract tests for the <see cref="IAtomicLedgerStorage"/> boundary: the
/// exclusive-lock entry contract (blank paths are rejected before any file-system
/// access instead of degenerating into a current-directory <c>.lock</c>) and the
/// directory-target write rejection. The in-memory substitute below pins the
/// contract at unit level only; it does not replace file integration tests
/// against the real <see cref="FileSystemLedgerStorage"/>.</summary>
public sealed class FileSystemLedgerStorageContractTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-contract-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Lock_rejects_null_and_blank_paths_before_touching_the_file_system()
    {
        var storage = new FileSystemLedgerStorage();
        var cwdLock = Path.Combine(Directory.GetCurrentDirectory(), ".lock");
        var existedBefore = File.Exists(cwdLock);
        Assert.Throws<ArgumentException>(() => storage.TryAcquireExclusiveLock(null!, "engine", out _));
        Assert.Throws<ArgumentException>(() => storage.TryAcquireExclusiveLock(string.Empty, "engine", out _));
        Assert.Throws<ArgumentException>(() => storage.TryAcquireExclusiveLock("   ", "engine", out _));
        // A blank path must never degenerate into locking a ".lock" in the current directory.
        Assert.Equal(existedBefore, File.Exists(cwdLock));
    }

    [Fact]
    public void Lock_returns_unavailable_for_a_read_only_lock_file_and_release_keeps_the_lock_file()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            Directory.CreateDirectory(dir);
            var lockPath = path + ".lock";
            File.WriteAllText(lockPath, "");
            File.SetAttributes(lockPath, FileAttributes.ReadOnly);
            var storage = new FileSystemLedgerStorage();
            var unavailable = storage.TryAcquireExclusiveLock(path, "engine", out var error);
            Assert.Null(unavailable);
            Assert.Equal("engine-lock-unavailable", error);
            File.SetAttributes(lockPath, FileAttributes.Normal);
            var lease = storage.TryAcquireExclusiveLock(path, "engine", out var acquireError);
            Assert.NotNull(lease);
            Assert.Null(acquireError);
            lease!.Dispose();
            // Releasing closes the handle but never deletes the persistent lock file.
            Assert.True(File.Exists(lockPath));
        }
        finally
        {
            if (File.Exists(path + ".lock")) File.SetAttributes(path + ".lock", FileAttributes.Normal);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Directory_target_write_is_rejected_by_real_storage_and_substitute_equally()
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(dir);
            var storage = new FileSystemLedgerStorage();
            var substitute = new DirectoryAwareInMemoryLedgerStorage();
            // The Store layer no longer pre-checks Directory.Exists: both implementations
            // reject a directory target through TryWriteTextAtomic itself.
            Assert.False(storage.TryWriteTextAtomic(dir, "x"));
            Assert.False(substitute.TryWriteTextAtomic(dir, "x"));
            var filePath = Path.Combine(dir, "ledger.json");
            Assert.True(storage.TryWriteTextAtomic(filePath, "x"));
            Assert.True(substitute.TryWriteTextAtomic(filePath, "x"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Substitute_normalize_path_rejects_blank_paths_like_the_real_storage()
    {
        Assert.Throws<ArgumentException>(() => new DirectoryAwareInMemoryLedgerStorage().NormalizePath("  "));
        Assert.Throws<ArgumentException>(() => new FileSystemLedgerStorage().NormalizePath(string.Empty));
    }

    /// <summary>In-memory <see cref="IAtomicLedgerStorage"/> substitute that mirrors the
    /// directory-target rejection of the real implementation. Unit-level contract pin only.</summary>
    private sealed class DirectoryAwareInMemoryLedgerStorage : IAtomicLedgerStorage
    {
        private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);

        public string NormalizePath(string path, string paramName = "path")
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Path must not be blank.", paramName);
            return Path.GetFullPath(path);
        }

        public LedgerFileReadKind TryReadText(string path, out string? text)
        {
            if (_files.TryGetValue(NormalizePath(path), out var stored))
            {
                text = stored;
                return LedgerFileReadKind.Ok;
            }
            text = null;
            return LedgerFileReadKind.Missing;
        }

        public bool TryWriteTextAtomic(string path, string text)
        {
            var normalized = NormalizePath(path);
            if (Directory.Exists(normalized)) return false;
            _files[normalized] = text;
            return true;
        }

        public ILedgerLease? TryAcquireExclusiveLock(string path, string errorPrefix, out string? errorMessage)
        {
            NormalizePath(path);
            errorMessage = null;
            return new InMemoryLedgerLease();
        }

        private sealed class InMemoryLedgerLease : ILedgerLease
        {
            public void Dispose() { }
        }
    }
}
