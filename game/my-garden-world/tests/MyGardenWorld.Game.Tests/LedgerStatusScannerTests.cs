using System.Collections.Immutable;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Game.ExperienceGuard;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Game.Waterwheel;
using MyGardenWorld.Rules.ActivityRewards;
using MyGardenWorld.Rules.BenefitBox;
using MyGardenWorld.Rules.ExperienceGuard;
using MyGardenWorld.Rules.MaterialShop;
using MyGardenWorld.Rules.GardenWater;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class LedgerStatusScannerTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-ledger-scan-" + Guid.NewGuid().ToString("N"));

    private static LedgerCatalogEntry CatalogEntry(string name)
        => Assert.Single(LedgerStatusScanner.Catalog, entry => entry.Name == name);

    [Fact]
    public void Scan_reports_valid_yzcall_entry_with_entry_count()
    {
        var yzcall = CatalogEntry("YzCallAttempt");
        var store = new YzCallAttemptFileStore(Path.Combine(_directory, yzcall.FileName), new FileSystemLedgerStorage());
        store.Write(new YzCallAttemptLedger(ImmutableArray.Create(
            new YzCallAttemptEntry(1, new YzCallAttemptKey(5801, new DateOnly(2026, 12, 28)), YzCallAttemptPhase.Reserved))));

        var entry = Assert.Single(LedgerStatusScanner.Scan(_directory), scanned => scanned.Name == "YzCallAttempt");
        Assert.Equal(yzcall.FileName, entry.FileName);
        Assert.Equal("Valid", entry.Status);
        Assert.Equal(1, entry.EntryCount);
        Assert.Null(entry.Error);
    }

    [Fact]
    public void Scan_reports_invalid_for_corrupt_json()
    {
        var yzcall = CatalogEntry("YzCallAttempt");
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, yzcall.FileName), "{not-json");

        var entry = Assert.Single(LedgerStatusScanner.Scan(_directory), scanned => scanned.Name == "YzCallAttempt");
        Assert.Equal("Invalid", entry.Status);
        Assert.Null(entry.EntryCount);
        Assert.NotNull(entry.Error);
    }

    [Fact]
    public void Scan_creates_no_files_in_empty_directory()
    {
        Directory.CreateDirectory(_directory);
        var results = LedgerStatusScanner.Scan(_directory);
        Assert.Equal(LedgerStatusScanner.Catalog.Count, results.Count);
        Assert.Empty(Directory.GetFileSystemEntries(_directory).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)).ToArray());
    }

    [Fact]
    public void Scan_reports_tryread_store_missing_then_valid()
    {
        var refresh = CatalogEntry("MaterialShopRefreshAttempt");
        var missing = Assert.Single(LedgerStatusScanner.Scan(_directory), scanned => scanned.Name == "MaterialShopRefreshAttempt");
        Assert.Equal("Missing", missing.Status);

        var store = new MaterialShopRefreshAttemptFileStore(Path.Combine(_directory, refresh.FileName), new FileSystemLedgerStorage());
        Assert.True(store.TryWrite(MaterialShopRefreshAttemptLedger.Empty));
        var valid = Assert.Single(LedgerStatusScanner.Scan(_directory), scanned => scanned.Name == "MaterialShopRefreshAttempt");
        Assert.Equal("Valid", valid.Status);
        Assert.Equal(0, valid.EntryCount);
    }

    [Fact]
    public void Catalog_covers_all_46_stores_with_unique_file_names()
    {
        Assert.Equal(46, LedgerStatusScanner.Catalog.Count);
        Assert.Equal(46, LedgerStatusScanner.Catalog.Select(entry => entry.FileName).Distinct().Count());
        Assert.Equal(46, LedgerStatusScanner.Catalog.Select(entry => entry.Name).Distinct().Count());
        Assert.All(LedgerStatusScanner.Catalog, entry => Assert.EndsWith(".json", entry.FileName));
    }

    [Fact]
    public void Scan_reports_benefit_box_cooldown_missing_then_valid_in_custom_state_directory()
    {
        var cooldown = CatalogEntry("BenefitBoxFailureCooldown");
        var missing = Assert.Single(LedgerStatusScanner.Scan(_directory), scanned => scanned.Name == "BenefitBoxFailureCooldown");
        Assert.Equal("Missing", missing.Status);
        Assert.Null(missing.EntryCount);
        new BenefitBoxFailureCooldownStore(Path.Combine(_directory, cooldown.FileName), new FileSystemLedgerStorage()).Write(new BenefitBoxFailureCooldown(1_700_000_600_000L));
        var valid = Assert.Single(LedgerStatusScanner.Scan(_directory), scanned => scanned.Name == "BenefitBoxFailureCooldown");
        Assert.Equal(cooldown.FileName, valid.FileName);
        Assert.Equal("Valid", valid.Status);
        Assert.Equal(1, valid.EntryCount);
        Assert.Null(valid.Error);
    }

    [Fact]
    public void Scan_reports_experience_guard_follow_state_valid_in_custom_state_directory()
    {
        var follow = CatalogEntry("ExperienceGuardFollowState");
        new ExperienceGuardFollowStateStore(Path.Combine(_directory, follow.FileName), new FileSystemLedgerStorage()).Write(new ExperienceGuardFollowState(12, false, null, 12, 340.5m));
        var valid = Assert.Single(LedgerStatusScanner.Scan(_directory), scanned => scanned.Name == "ExperienceGuardFollowState");
        Assert.Equal(follow.FileName, valid.FileName);
        Assert.Equal("Valid", valid.Status);
        Assert.Equal(1, valid.EntryCount);
        Assert.Null(valid.Error);
    }

    [Fact]
    public void Scan_reports_waterwheel_bucket_failure_entry_count_in_custom_state_directory()
    {
        var failures = CatalogEntry("WaterwheelBucketFailure");
        new WaterwheelBucketFailureStore(Path.Combine(_directory, failures.FileName), new FileSystemLedgerStorage()).Write(ImmutableArray.Create(
            new WaterwheelBucketFailureState("2026-12-28", 1, 1, 1_735_000_000_000L),
            new WaterwheelBucketFailureState("2026-12-28", 2, 3, null)));
        var valid = Assert.Single(LedgerStatusScanner.Scan(_directory), scanned => scanned.Name == "WaterwheelBucketFailure");
        Assert.Equal(failures.FileName, valid.FileName);
        Assert.Equal("Valid", valid.Status);
        Assert.Equal(2, valid.EntryCount);
        Assert.Null(valid.Error);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
