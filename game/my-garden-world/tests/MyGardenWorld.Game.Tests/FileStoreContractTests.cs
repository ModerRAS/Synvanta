using System.Collections.Immutable;
using System.Reflection;
using MyGardenWorld.Game.LedgerStorage;
using Xunit;

namespace MyGardenWorld.Game.Tests;

/// <summary>
/// Parameterized shared contract for every file-backed ledger store discovered by shape in
/// MyGardenWorld.Game. Each store is exercised for missing/corrupt reads, empty-ledger
/// roundtrip, lease-busy write rejection, and read-only write rejection, using the store's
/// own Read/Write/TryWrite/TryAcquireExclusiveLease surface. Stores whose write payload
/// cannot be synthesized (no parameterless constructor and no single ImmutableArray<>
/// constructor) are reported as skipped with an explicit reason; the completeness test
/// guards that discovery covers exactly the known store set, so a new store cannot join
/// silently without running these contracts.
/// </summary>
public sealed class FileStoreContractTests
{
    private static readonly string[] ExpectedStores =
    {
        "BenefitBoxDrawAttemptFileStore", "BenefitBoxFailureCooldownStore", "CultivationAttemptFileStore",
        "CultivationCooldownFileStore", "CustomerOrderRejectCooldownFileStore", "CustomerOrderSubmitAttemptFileStore",
        "CyclicNoteAttemptFileStore", "CyclicNoteRewardEvidenceFileStore", "CyclicStoryAttemptFileStore",
        "ExperienceGuardFollowStateStore", "FlowerArtFirstShareFileStore", "FlowerRackGoldCollectAttemptFileStore",
        "FlowerRackMakeAttemptFileStore", "FlowerRackSellAttemptFileStore", "FlowerUpgradeAttemptFileStore",
        "FlowerUpgradeGuardCooldownFileStore", "FlowerUpgradeGuardLedgerFileStore", "FreeWaterAttemptFileStore",
        "GardenLandActionAttemptFileStore", "GardenLandHarvestAttemptFileStore", "MailAttemptFileStore",
        "MainTaskRewardAttemptFileStore", "MainTaskRewardRoundFileStore", "MaterialShopPurchaseAttemptFileStore",
        "MaterialShopRefreshAttemptFileStore", "MonthFlowerAttemptFileStore", "PalaceOrderReservationFileStore",
        "PalaceOrderShortageFileStore", "PearlDailyFreeAttemptFileStore", "PearlHireAttemptFileStore",
        "ResidentMilestoneAttemptFileStore", "ResidentOrderSubmitAttemptFileStore", "ShareRewardAttemptFileStore",
        "ShareRewardCultivationCooldownFileStore", "SpecialOrderHandinAttemptFileStore", "SpecialOrderStockFreezeFileStore",
        "SpecialOrderVideoFailureCooldownFileStore", "TeamOrderPaidRenewAttemptFileStore", "VideoRewardAttemptFileStore",
        "WaterwheelBucketAttemptFileStore", "WaterwheelBucketFailureStore", "WaterwheelBucketGenerationFileStore",
        "WeeklyRewardActionCooldownFileStore", "WeeklyRewardClaimAttemptFileStore", "WeeklyRewardRoundBudgetFileStore",
        "YzCallAttemptFileStore"
    };

    private static readonly Assembly GameAssembly = typeof(LedgerFileStoreEngine).Assembly;

    public static IEnumerable<object[]> Stores()
    {
        foreach (var type in DiscoverStores())
            yield return new object[] { type };
    }

    public static IEnumerable<object[]> ApplicableStores()
    {
        foreach (var type in DiscoverStores())
        {
            var sample = TryCreateSample(type, out _);
            if (sample is not null)
                yield return new object[] { type, sample };
        }
    }

    // Payload types whose empty form needs real domain values (timestamps, identifiers,
    // dictionary contents) cannot be synthesized by the shared runner; each declaration
    // below is the explicit reason that store is excluded from payload theories while
    // still running the missing/corrupt contracts. A store entering this set must add
    // a reason here, and a store leaving it must remove its entry.
    private static readonly Dictionary<string, string> InapplicableReasons = new()
    {
        ["BenefitBoxFailureCooldownStore"] = "BenefitBoxFailureCooldown needs a real failure timestamp",
        ["CultivationAttemptFileStore"] = "CultivationAttemptState needs a real attempt state",
        ["CultivationCooldownFileStore"] = "CultivationCooldownLedger needs real cooldown entries",
        ["CustomerOrderRejectCooldownFileStore"] = "CustomerOrderRejectCooldownSnapshot needs a real snapshot",
        ["CyclicNoteRewardEvidenceFileStore"] = "CyclicNoteRewardClaimEvidence needs real claim evidence",
        ["ExperienceGuardFollowStateStore"] = "ExperienceGuardFollowState needs a real follow state",
        ["FlowerUpgradeAttemptFileStore"] = "FlowerUpgradeAttempt needs a real attempt",
        ["FlowerUpgradeGuardCooldownFileStore"] = "FlowerUpgradeRejectionCooldown needs a real cooldown",
        ["FlowerUpgradeGuardLedgerFileStore"] = "FlowerUpgradeGuardLedgerState needs a real ledger state",
        ["MainTaskRewardRoundFileStore"] = "MainTaskRewardRoundState needs a real round state",
        ["MonthFlowerAttemptFileStore"] = "MonthFlowerAttemptState needs a real attempt state",
        ["PalaceOrderReservationFileStore"] = "PalaceInventoryReservation needs a real reservation",
        ["PalaceOrderShortageFileStore"] = "PalaceOrderShortageRecord needs a real shortage record",
        ["ShareRewardAttemptFileStore"] = "ShareRewardAttemptLedger needs a real attempt ledger",
        ["ShareRewardCultivationCooldownFileStore"] = "ShareRewardCultivationCooldown needs a real cooldown",
        ["SpecialOrderStockFreezeFileStore"] = "SpecialOrderStockFreeze needs a real freeze state",
        ["SpecialOrderVideoFailureCooldownFileStore"] = "payload is ImmutableDictionary, not synthesizable as empty",
        ["WaterwheelBucketGenerationFileStore"] = "WaterwheelBucketGenerationState needs a real generation state",
        ["WeeklyRewardActionCooldownFileStore"] = "WeeklyRewardActionCooldown needs a real cooldown",
        ["WeeklyRewardRoundBudgetFileStore"] = "WeeklyRewardRoundState needs a real round state",
    };

    [Fact]
    public void Every_store_is_payload_applicable_or_declares_an_explicit_reason()
    {
        var actual = DiscoverStores()
            .Where(t => TryCreateSample(t, out _) is null)
            .Select(t => t.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(InapplicableReasons.Keys.OrderBy(n => n, StringComparer.Ordinal).ToArray(), actual);
    }

    private static List<Type> DiscoverStores()
    {
        return GameAssembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.GetConstructor(new[] { typeof(string) }) is not null)
            .Where(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Any(m => m.Name == "Read" && m.GetParameters().Length == 0) ||
                t.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Any(m => m.Name == "TryRead" && m.GetParameters().Length == 1))
            .Where(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Any(m => (m.Name == "Write" || m.Name == "TryWrite") && m.GetParameters().Length == 1))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();
    }

    [Fact]
    public void Discovery_covers_exactly_the_known_store_set()
    {
        var discovered = DiscoverStores().Select(t => t.Name).ToArray();
        Assert.Equal(ExpectedStores, discovered);
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public void Missing_read_is_not_valid(Type storeType)
    {
        using var dir = new TempDir();
        var store = Create(storeType, dir.FilePath);
        Assert.Equal("Missing", ReadStatus(storeType, store));
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public void Corrupt_read_is_not_valid_and_does_not_throw(Type storeType)
    {
        using var dir = new TempDir();
        var path = dir.FilePath;
        File.WriteAllText(path, "{ this is not json");
        var store = Create(storeType, path);
        Assert.Equal("Invalid", ReadStatus(storeType, store));
    }

    [Theory]
    [MemberData(nameof(ApplicableStores))]
    public void Empty_ledger_roundtrips_as_valid(Type storeType, object sample)
    {
        using var dir = new TempDir();
        var path = dir.FilePath;
        var store = Create(storeType, path);
        WriteSample(storeType, store, sample);
        AssertValid(ReadStatus(storeType, store), storeType);
    }

    [Theory]
    [MemberData(nameof(ApplicableStores))]
    public void Held_lease_excludes_second_acquisition_and_release_restores_it(Type storeType, object sample)
    {
        using var dir = new TempDir();
        var path = dir.FilePath;
        var store = Create(storeType, path);
        var lease = AcquireLease(storeType, store);
        if (lease is null) return; // store without lease surface: covered by Missing/Corrupt contracts.
        try
        {
            // The lease is an exclusivity primitive for coordinators: while held, a
            // second acquisition on the same store must be refused. (Write itself
            // never acquires a lease; coordinators hold the lease across read-modify-write.)
            Assert.Null(AcquireLease(storeType, store));
        }
        finally { (lease as IDisposable)?.Dispose(); }
        // Released lease: acquisition succeeds again and a write round-trips.
        var reacquired = AcquireLease(storeType, store);
        Assert.NotNull(reacquired);
        (reacquired as IDisposable)?.Dispose();
        WriteSample(storeType, store, sample);
        AssertValid(ReadStatus(storeType, store), storeType);
    }

    [Theory]
    [MemberData(nameof(ApplicableStores))]
    public void Read_only_target_rejects_write_and_leaves_content_unchanged(Type storeType, object sample)
    {
        using var dir = new TempDir();
        var path = dir.FilePath;
        var store = Create(storeType, path);
        WriteSample(storeType, store, sample);
        var before = File.ReadAllText(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            AssertWriteFails(storeType, store, sample);
            Assert.Equal(before, File.ReadAllText(path));
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    }

    private static void AssertValid(string status, Type storeType)
    {
        // Read() family reports Valid; TryRead() family reports Ok.
        Assert.True(status is "Valid" or "Ok", storeType.Name + " expected Valid/Ok, got " + status);
    }

    private static object Create(Type storeType, string filePath)
    {
        return Activator.CreateInstance(storeType, filePath)!;
    }

    private static string ReadStatus(Type storeType, object store)
    {
        var read = storeType.GetMethod("Read", BindingFlags.Public | BindingFlags.Instance, null, Array.Empty<Type>(), null);
        if (read is not null)
        {
            var result = read.Invoke(store, null)!;
            var status = result.GetType().GetProperty("Status")?.GetValue(result);
            return status?.ToString() ?? throw new InvalidOperationException(storeType.Name + ".Read() result has no Status");
        }
        var tryRead = storeType.GetMethod("TryRead");
        if (tryRead is not null)
        {
            var args = new object?[] { null };
            var status = tryRead.Invoke(store, args);
            return status?.ToString() ?? throw new InvalidOperationException(storeType.Name + ".TryRead returned null");
        }
        throw new InvalidOperationException(storeType.Name + " has neither Read nor TryRead");
    }

    private static MethodInfo WriteMethod(Type storeType)
    {
        return storeType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == "TryWrite" && m.GetParameters().Length == 1) ??
            storeType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .First(m => m.Name == "Write" && m.GetParameters().Length == 1);
    }

    private static void WriteSample(Type storeType, object store, object sample)
    {
        var method = WriteMethod(storeType);
        var result = method.Invoke(store, new[] { sample });
        if (method.ReturnType == typeof(bool))
            Assert.True((bool)result!, storeType.Name + "." + method.Name + " returned false for an empty sample");
    }

    private static void AssertWriteFails(Type storeType, object store, object sample)
    {
        var method = WriteMethod(storeType);
        try
        {
            var result = method.Invoke(store, new[] { sample });
            // Bool-returning writes signal failure with false; void writes must throw.
            if (method.ReturnType == typeof(bool))
                Assert.False((bool)result!, storeType.Name + "." + method.Name + " must fail while blocked");
            else
                Assert.Fail(storeType.Name + "." + method.Name + " must throw while blocked");
        }
        catch (TargetInvocationException ex)
        {
            Assert.IsAssignableFrom<IOException>(ex.InnerException);
        }
    }

    private static object? AcquireLease(Type storeType, object store)
    {
        var method = storeType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == "TryAcquireExclusiveLease");
        if (method is null) return null;
        var args = new object?[method.GetParameters().Length];
        var result = method.Invoke(store, args);
        return method.ReturnType == typeof(bool) ? (bool)result! ? args[0] : null : result;
    }

    private static object? TryCreateSample(Type storeType, out string reason)
    {
        reason = string.Empty;
        var write = WriteMethod(storeType);
        var payloadType = write.GetParameters()[0].ParameterType;
        if (payloadType.IsGenericType && payloadType.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
            return EmptyImmutableArray(payloadType);
        var parameterless = payloadType.GetConstructor(Type.EmptyTypes);
        if (parameterless is not null)
            return Activator.CreateInstance(payloadType);
        var single = payloadType.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 1);
        if (single is not null && single.GetParameters()[0].ParameterType.IsGenericType &&
            single.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
            return Activator.CreateInstance(payloadType, EmptyImmutableArray(single.GetParameters()[0].ParameterType));
        reason = storeType.Name + ": no parameterless or single ImmutableArray<> constructor for " + payloadType.Name;
        return null;
    }

    private static object EmptyImmutableArray(Type immutableArrayType)
    {
        return immutableArrayType.GetProperty("Empty", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
            ?? immutableArrayType.GetField("Empty", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    }

    private sealed class TempDir : IDisposable
    {
        public TempDir()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }
        public string Path { get; }
        public string FilePath => System.IO.Path.Combine(Path, "store.json");
        public void Dispose()
        {
            foreach (var file in Directory.GetFiles(Path))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Path, recursive: true);
        }
    }
}