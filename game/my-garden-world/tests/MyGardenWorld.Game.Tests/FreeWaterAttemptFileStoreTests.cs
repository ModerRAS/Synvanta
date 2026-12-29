using MyGardenWorld.Game.GardenWater;
using MyGardenWorld.Rules.GardenWater;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class FreeWaterAttemptFileStoreTests
{
[Fact]
public void Missing_reads_missing_and_write_round_trips_valid_ledger()
{
    var directory = Path.Combine(Path.GetTempPath(), "mygarden-free-water-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "attempts.json");
    try
    {
        var store = new FreeWaterAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.Equal(FreeWaterAttemptFileStatus.Missing, store.Read().Status);
        Assert.True(store.Write(FreeWaterAttemptLedger.Empty));
        var read = new FreeWaterAttemptFileStore(path, new FileSystemLedgerStorage()).Read();
        Assert.Equal(FreeWaterAttemptFileStatus.Valid, read.Status); Assert.Null(read.Error);
        Assert.Equal(FreeWaterAttemptLedger.Empty, read.Ledger);
    }
    finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
}

[Fact]
public void Directory_target_is_invalid_never_missing_and_write_returns_false()
{
    var directory = Path.Combine(Path.GetTempPath(), "mygarden-free-water-dir-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "attempts.json");
    try
    {
        Directory.CreateDirectory(path);
        var store = new FreeWaterAttemptFileStore(path, new FileSystemLedgerStorage());
        var read = store.Read();
        Assert.Equal(FreeWaterAttemptFileStatus.Invalid, read.Status); Assert.Equal("free-water-attempt-file-read-failed", read.Error); Assert.Null(read.Ledger);
        Assert.False(store.Write(FreeWaterAttemptLedger.Empty));
        Assert.True(Directory.Exists(path)); Assert.False(File.Exists(path));
    }
    finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
}

[Fact]
public void Unreadable_existing_file_is_invalid_and_failed_write_leaves_bytes_unchanged()
{
    var directory = Path.Combine(Path.GetTempPath(), "mygarden-free-water-locked-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "attempts.json");
    try
    {
        var store = new FreeWaterAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.True(store.Write(FreeWaterAttemptLedger.Empty));
        var bytes = File.ReadAllBytes(path);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(FreeWaterAttemptFileStatus.Invalid, store.Read().Status);
            Assert.False(store.Write(FreeWaterAttemptLedger.Empty));
        }
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(FreeWaterAttemptFileStatus.Valid, store.Read().Status);
    }
    finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
}
}
