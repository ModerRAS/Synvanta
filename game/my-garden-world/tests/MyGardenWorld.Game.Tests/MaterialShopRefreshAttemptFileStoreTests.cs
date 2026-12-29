using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Rules.MaterialShop;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class MaterialShopRefreshAttemptFileStoreTests
{
[Fact]
public void Missing_reads_missing_and_write_round_trips_valid_ledger()
{
    var directory = Path.Combine(Path.GetTempPath(), "mygarden-refresh-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "refresh.json");
    try
    {
        var store = new MaterialShopRefreshAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.Equal(MaterialShopRefreshAttemptFileStoreReadStatus.Missing, store.TryRead(out var missing));
        Assert.Equal(MaterialShopRefreshAttemptLedger.Empty, missing);
        Assert.True(store.TryWrite(MaterialShopRefreshAttemptLedger.Empty));
        Assert.Equal(MaterialShopRefreshAttemptFileStoreReadStatus.Ok, new MaterialShopRefreshAttemptFileStore(path, new FileSystemLedgerStorage()).TryRead(out var ledger));
        Assert.Equal(MaterialShopRefreshAttemptLedger.Empty, ledger);
    }
    finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
}

[Fact]
public void Directory_target_is_invalid_never_missing_and_write_returns_false()
{
    var directory = Path.Combine(Path.GetTempPath(), "mygarden-refresh-dir-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "refresh.json");
    try
    {
        Directory.CreateDirectory(path);
        var store = new MaterialShopRefreshAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.Equal(MaterialShopRefreshAttemptFileStoreReadStatus.Invalid, store.TryRead(out _));
        Assert.False(store.TryWrite(MaterialShopRefreshAttemptLedger.Empty));
        Assert.True(Directory.Exists(path)); Assert.False(File.Exists(path));
    }
    finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
}

[Fact]
public void Unreadable_existing_file_is_invalid_and_failed_write_leaves_bytes_unchanged()
{
    var directory = Path.Combine(Path.GetTempPath(), "mygarden-refresh-locked-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "refresh.json");
    try
    {
        var store = new MaterialShopRefreshAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.True(store.TryWrite(MaterialShopRefreshAttemptLedger.Empty));
        var bytes = File.ReadAllBytes(path);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(MaterialShopRefreshAttemptFileStoreReadStatus.Invalid, store.TryRead(out _));
            Assert.False(store.TryWrite(MaterialShopRefreshAttemptLedger.Empty));
        }
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(MaterialShopRefreshAttemptFileStoreReadStatus.Ok, store.TryRead(out _));
    }
    finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
}
}
