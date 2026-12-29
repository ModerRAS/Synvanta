using System.Collections.Concurrent;
using System.Collections.Immutable;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.Tests;

/// <summary>
/// Substitute <see cref="IAtomicLedgerStorage"/> implementations used to prove stores depend on the
/// port rather than the file-system adapter: an in-memory store and a fault decorator over the real
/// <see cref="FileSystemLedgerStorage"/>.
/// </summary>
public sealed class InMemoryLedgerStorage : IAtomicLedgerStorage
{
    private readonly ConcurrentDictionary<string, string> _files = new(StringComparer.Ordinal);
    private readonly HashSet<string> _locks = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public string NormalizePath(string path, string paramName = "path")
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit path is required.", paramName);
        return Path.GetFullPath(path);
    }

    public LedgerFileReadKind TryReadText(string path, out string? text)
    {
        if (_files.TryGetValue(path, out var value)) { text = value; return LedgerFileReadKind.Ok; }
        text = null; return LedgerFileReadKind.Missing;
    }

    public bool TryWriteTextAtomic(string path, string text)
    {
        lock (_gate) { _files[path] = text; return true; }
    }

    public ILedgerLease? TryAcquireExclusiveLock(string path, string errorPrefix, out string? errorMessage)
    {
        lock (_gate)
        {
            if (!_locks.Add(path)) { errorMessage = $"{errorPrefix}-lock-busy"; return null; }
            errorMessage = null; return new InMemoryLedgerLease(this, path); 
        }
    }

    private sealed class InMemoryLedgerLease : ILedgerLease
    {
        private readonly InMemoryLedgerStorage _owner;
        private readonly string _path;
        private int _released;
        internal InMemoryLedgerLease(InMemoryLedgerStorage owner, string path) { _owner = owner; _path = path; }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) { lock (_owner._gate) { _owner._locks.Remove(_path); } }
        }
    }
}

public sealed class FaultingLedgerStorage : IAtomicLedgerStorage
{
    private readonly IAtomicLedgerStorage _inner;
    public bool FailWrites { get; set; }
    public bool FailReads { get; set; }
    public FaultingLedgerStorage(IAtomicLedgerStorage inner) => _inner = inner;
    public string NormalizePath(string path, string paramName = "path") => _inner.NormalizePath(path, paramName);
    public LedgerFileReadKind TryReadText(string path, out string? text)
    {
        if (FailReads) { text = null; return LedgerFileReadKind.Invalid; }
        return _inner.TryReadText(path, out text);
    }
    public bool TryWriteTextAtomic(string path, string text) => !FailWrites && _inner.TryWriteTextAtomic(path, text);
    public ILedgerLease? TryAcquireExclusiveLock(string path, string errorPrefix, out string? errorMessage)
        => _inner.TryAcquireExclusiveLock(path, errorPrefix, out errorMessage);
}

public sealed class AtomicLedgerStorageSubstituteTests
{
    private static FlowerRackMakeAttemptLedger EmptyLedger() => new(ImmutableArray<FlowerRackMakeAttemptEntry>.Empty);

    [Fact]
    public void Store_round_trips_through_in_memory_storage()
    {
        var store = new FlowerRackMakeAttemptFileStore("attempts.json", new InMemoryLedgerStorage());
        Assert.Equal(FlowerRackMakeAttemptFileStatus.Missing, store.Read().Status);
        store.Write(EmptyLedger());
        var read = store.Read();
        Assert.Equal(FlowerRackMakeAttemptFileStatus.Valid, read.Status);
        Assert.Empty(read.Ledger!.Entries);
    }

    [Fact]
    public void In_memory_lock_is_exclusive_and_released_on_dispose()
    {
        var store = new FlowerRackMakeAttemptFileStore("attempts.json", new InMemoryLedgerStorage());
        var first = store.TryAcquireExclusiveLease(out var firstError);
        Assert.NotNull(first); Assert.Null(firstError);
        Assert.Null(store.TryAcquireExclusiveLease(out var busyError));
        Assert.Equal("flower-rack-make-attempt-file-lock-busy", busyError);
        first!.Dispose();
        Assert.NotNull(store.TryAcquireExclusiveLease(out _));
    }

    [Fact]
    public void Fault_decorator_write_failure_throws_and_preserves_existing_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "attempts.json");
            var storage = new FaultingLedgerStorage(new FileSystemLedgerStorage());
            var store = new FlowerRackMakeAttemptFileStore(path, storage);
            store.Write(EmptyLedger());
            var before = File.ReadAllText(path);
            storage.FailWrites = true;
            Assert.Throws<IOException>(() => store.Write(EmptyLedger()));
            Assert.Equal(before, File.ReadAllText(path));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Fault_decorator_read_failure_maps_to_invalid()
    {
        var storage = new FaultingLedgerStorage(new FileSystemLedgerStorage()) { FailReads = true };
        var store = new FlowerRackMakeAttemptFileStore("attempts.json", storage);
        var read = store.Read();
        Assert.Equal(FlowerRackMakeAttemptFileStatus.Invalid, read.Status);
        Assert.Equal("flower-rack-make-attempt-file-read-failed", read.Error);
    }

    [Fact]
    public void Store_rejects_null_storage()
    {
        Assert.Throws<ArgumentNullException>(() => new FlowerRackMakeAttemptFileStore("attempts.json", null!));
    }
}
