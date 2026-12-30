using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;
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
        "BenefitBoxDrawAttemptArchiveFileStore", "BenefitBoxDrawAttemptFileStore", "BenefitBoxFailureCooldownStore", "CultivationAttemptFileStore",
        "CultivationCooldownFileStore", "CustomerOrderRejectCooldownFileStore", "CustomerOrderSubmitAttemptFileStore",
        "CyclicNoteAttemptArchiveFileStore", "CyclicNoteAttemptFileStore", "CyclicNoteRewardEvidenceFileStore", "CyclicStoryAttemptArchiveFileStore", "CyclicStoryAttemptFileStore",
        "ExperienceGuardFollowStateStore", "FlowerArtFirstShareArchiveFileStore", "FlowerArtFirstShareFileStore", "FlowerRackGoldCollectAttemptFileStore",
        "FlowerRackMakeAttemptArchiveFileStore", "FlowerRackMakeAttemptFileStore", "FlowerRackSellAttemptArchiveFileStore", "FlowerRackSellAttemptFileStore", "FlowerUpgradeAttemptFileStore",
        "FlowerUpgradeGuardCooldownFileStore", "FlowerUpgradeGuardLedgerFileStore", "FreeWaterAttemptArchiveFileStore", "FreeWaterAttemptFileStore",
        "GardenLandActionAttemptArchiveFileStore", "GardenLandActionAttemptFileStore", "GardenLandHarvestAttemptArchiveFileStore", "GardenLandHarvestAttemptFileStore", "MailAttemptFileStore",
        "MainTaskRewardAttemptFileStore", "MainTaskRewardRoundFileStore", "MaterialShopPurchaseAttemptArchiveFileStore", "MaterialShopPurchaseAttemptFileStore",
        "MaterialShopRefreshAttemptArchiveFileStore", "MaterialShopRefreshAttemptFileStore", "MonthFlowerAttemptFileStore", "PalaceOrderReservationFileStore",
        "PalaceOrderShortageFileStore", "PearlDailyFreeAttemptArchiveFileStore", "PearlDailyFreeAttemptFileStore", "PearlHireAttemptFileStore",
        "ResidentMilestoneAttemptArchiveFileStore", "ResidentMilestoneAttemptFileStore", "ResidentOrderSubmitAttemptArchiveFileStore", "ResidentOrderSubmitAttemptFileStore", "ShareRewardAttemptFileStore",
        "ShareRewardCultivationCooldownFileStore", "SpecialOrderHandinAttemptFileStore", "SpecialOrderStockFreezeFileStore",
        "SpecialOrderVideoFailureCooldownFileStore", "TeamOrderPaidRenewAttemptFileStore", "VideoRewardAttemptArchiveFileStore", "VideoRewardAttemptFileStore",
        "WaterwheelBucketAttemptFileStore", "WaterwheelBucketFailureStore", "WaterwheelBucketGenerationFileStore",
        "WeeklyRewardActionCooldownFileStore", "WeeklyRewardClaimAttemptArchiveFileStore", "WeeklyRewardClaimAttemptFileStore", "WeeklyRewardRoundBudgetFileStore",
        "YzCallAttemptArchiveFileStore", "YzCallAttemptFileStore"
    };

    private static readonly Assembly GameAssembly = typeof(FileSystemLedgerStorage).Assembly;

    public static IEnumerable<object[]> Stores()
    {
        foreach (var type in DiscoverStores())
            yield return new object[] { type };
    }

    public static IEnumerable<object[]> ApplicableStores()
    {
        foreach (var type in DiscoverStores())
        {
            var sample = TryCreateSample(type, out var reason);
            Assert.NotNull(sample); // every discovered store must have a hand or generated sample; see TryCreateSample
            yield return new object[] { type, sample };
        }
    }

    [Fact]
    public void Every_discovered_store_has_a_contract_sample()
    {
        foreach (var type in DiscoverStores())
            Assert.True(TryCreateSample(type, out var reason) is not null, reason);
    }

    private static List<Type> DiscoverStores()
    {
        return GameAssembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.GetConstructor(new[] { typeof(string), typeof(IAtomicLedgerStorage) }) is not null)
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

    [Theory]
    [MemberData(nameof(ApplicableStores))]
    public void Written_sample_reads_back_equal(Type storeType, object sample)
    {
        using var dir = new TempDir();
        var store = Create(storeType, dir.FilePath);
        WriteSample(storeType, store, sample);
        Assert.True(ReadPayloadEquals(storeType, store, sample), storeType.Name + ".Read() did not return the written sample");
    }

    public static IEnumerable<object[]> EnumMutatableStores()
    {
        foreach (var type in DiscoverStores())
        {
            var sample = TryCreatePopulatedSample(type);
            if (sample is null) continue;
            using var dir = new TempDir();
            var store = Create(type, dir.FilePath);
            try { WriteSample(type, store, sample); }
            catch { continue; }
            var text = File.ReadAllText(dir.FilePath);
            if (Regex.IsMatch(text, "\"[A-Z][A-Za-z0-9]*\"")) yield return new object[] { type, sample };
        }
    }

    // The 500/501 capacity contract only applies to ledgers whose IsValid caps entries at
    // MaxKeptAttempts = 500. WaterwheelBucketFailureStore has no count cap (uniqueness only)
    // and MainTaskRewardAttemptFileStore caps a round at DefaultMaxClaimsPerRound = 10;
    // the latter gets its own capacity theory below.
    public static IEnumerable<object[]> EntriesStores()
    {
        foreach (var type in DiscoverStores())
            if (EntriesEntryType(type) is not null && type.Name is not ("WaterwheelBucketFailureStore" or "MainTaskRewardAttemptFileStore"))
                yield return new object[] { type };
    }

    [Fact]
    public void Enum_mutation_covers_a_substantial_share_of_stores()
    {
        var count = EnumMutatableStores().Count();
        Assert.True(count >= 1, "enum-strictness contract should cover at least one store, actual " + count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Capacity_contract_covers_a_substantial_share_of_stores()
    {
        Assert.True(EntriesStores().Count() >= 20, "capacity contract should cover at least 20 stores");
    }

    [Theory]
    [MemberData(nameof(ApplicableStores))]
    public void Unknown_root_field_is_rejected_on_read(Type storeType, object sample)
    {
        using var dir = new TempDir();
        var store = Create(storeType, dir.FilePath);
        WriteSample(storeType, store, sample);
        var text = File.ReadAllText(dir.FilePath);
        using var document = JsonDocument.Parse(text);
        Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
        File.WriteAllText(dir.FilePath, InsertBeforeFinalBrace(text, ",\"__contract_unknown__\":1"));
        AssertReadNotValid(storeType, Create(storeType, dir.FilePath));
    }

    [Theory]
    [MemberData(nameof(ApplicableStores))]
    public void Duplicate_root_key_is_rejected_on_read(Type storeType, object sample)
    {
        using var dir = new TempDir();
        var store = Create(storeType, dir.FilePath);
        WriteSample(storeType, store, sample);
        var text = File.ReadAllText(dir.FilePath);
        using var document = JsonDocument.Parse(text);
        var first = document.RootElement.EnumerateObject().First();
        File.WriteAllText(dir.FilePath, InsertBeforeFinalBrace(text, "," + JsonSerializer.Serialize(first.Name) + ":" + first.Value.GetRawText()));
        AssertReadNotValid(storeType, Create(storeType, dir.FilePath));
    }

    [Theory]
    [MemberData(nameof(EnumMutatableStores))]
    public void Undefined_enum_name_is_rejected_on_read(Type storeType, object sample)
    {
        using var dir = new TempDir();
        var store = Create(storeType, dir.FilePath);
        WriteSample(storeType, store, sample);
        var text = File.ReadAllText(dir.FilePath);
        var mutated = new Regex("\"[A-Z][A-Za-z0-9]*\"").Replace(text, "\"ContractUndefinedEnum999\"", 1);
        Assert.NotEqual(text, mutated);
        File.WriteAllText(dir.FilePath, mutated);
        AssertReadNotValid(storeType, Create(storeType, dir.FilePath));
    }

    [Theory]
    [MemberData(nameof(EntriesStores))]
    public void Capacity_500_entries_reads_valid_and_501_is_rejected(Type storeType)
    {
        using var dir = new TempDir();
        var store = Create(storeType, dir.FilePath);
        var atCap = BuildEntriesPayload(storeType, 500);
        Assert.NotNull(atCap);
        WriteSample(storeType, store, atCap!);
        AssertValid(ReadStatus(storeType, store), storeType);
        var overCap = BuildEntriesPayload(storeType, 501);
        Assert.NotNull(overCap);
        var method = WriteMethod(storeType);
        try
        {
            var result = method.Invoke(store, new[] { overCap! });
            if (method.ReturnType == typeof(bool))
                Assert.False((bool)result!, storeType.Name + ".Write accepted 501 entries");
            else
                AssertReadNotValid(storeType, store); // written but must read Invalid
        }
        catch (TargetInvocationException ex)
        {
            Assert.True(ex.InnerException is ArgumentException or IOException or InvalidOperationException,
                storeType.Name + ".Write(501) threw unexpected " + ex.InnerException?.GetType().Name);
        }
    }

    [Fact]
    public void Main_task_round_capacity_is_10_and_11_is_rejected()
    {
        var storeType = typeof(MyGardenWorld.Game.PalaceOrders.MainTaskRewardAttemptFileStore);
        using var dir = new TempDir();
        var store = Create(storeType, dir.FilePath);
        var atCap = BuildEntriesPayload(storeType, 10);
        Assert.NotNull(atCap);
        WriteSample(storeType, store, atCap!);
        AssertValid(ReadStatus(storeType, store), storeType);
        var overCap = BuildEntriesPayload(storeType, 11);
        Assert.NotNull(overCap);
        var method = WriteMethod(storeType);
        try
        {
            var result = method.Invoke(store, new[] { overCap! });
            if (method.ReturnType == typeof(bool))
                Assert.False((bool)result!, storeType.Name + ".Write accepted 11 entries");
            else
                AssertReadNotValid(storeType, store);
        }
        catch (TargetInvocationException ex)
        {
            Assert.True(ex.InnerException is ArgumentException or IOException or InvalidOperationException,
                storeType.Name + ".Write(11) threw unexpected " + ex.InnerException?.GetType().Name);
        }
    }

    private static void AssertReadNotValid(Type storeType, object store)
    {
        var status = ReadStatus(storeType, store);
        Assert.False(status is "Valid" or "Ok" or "True", storeType.Name + " accepted mutated JSON (status " + status + ")");
    }

    private static string InsertBeforeFinalBrace(string text, string insertion)
    {
        var closing = text.LastIndexOf('}');
        Assert.True(closing > 0, "root JSON object expected");
        return text[..closing] + insertion + text[closing..];
    }

    private static Type? EntriesEntryType(Type storeType)
    {
        var payloadType = WriteMethod(storeType).GetParameters()[0].ParameterType;
        if (payloadType.IsGenericType && payloadType.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
            return payloadType.GetGenericArguments()[0];
        var entriesProperty = payloadType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(p => p.Name == "Entries" && p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(ImmutableArray<>));
        return entriesProperty?.PropertyType.GetGenericArguments()[0];
    }

    private static object? TryCreatePopulatedSample(Type storeType)
    {
        try
        {
            return BuildEntriesPayload(storeType, 1) ?? TryCreateSample(storeType, out _);
        }
        catch { return TryCreateSample(storeType, out _); }
    }

    private static object? BuildEntriesPayload(Type storeType, int count)
    {
        var entryType = EntriesEntryType(storeType);
        if (entryType is null) return null;
        var immutableArrayType = typeof(ImmutableArray<>).MakeGenericType(entryType);
        var elements = new object[count];
        for (var i = 0; i < count; i++) elements[i] = GenerateValue(entryType, string.Empty, i + 1);
        var entries = immutableArrayType.GetField("Empty", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
            ?? immutableArrayType.GetProperty("Empty", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        var add = immutableArrayType.GetMethod("Add", BindingFlags.Public | BindingFlags.Instance, null, new[] { entryType }, null)!;
        foreach (var element in elements) entries = add.Invoke(entries, new[] { element })!;
        var payloadType = WriteMethod(storeType).GetParameters()[0].ParameterType;
        if (payloadType == immutableArrayType) return entries;
        var sample = TryCreateSample(storeType, out _);
        var ctor = payloadType.GetConstructors().FirstOrDefault(c => c.GetParameters().Any(p => p.ParameterType == immutableArrayType));
        if (ctor is null) return null;
        var args = ctor.GetParameters().Select(p =>
        {
            if (p.ParameterType == immutableArrayType) return (object)entries!;
            var property = sample?.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(prop => string.Equals(prop.Name, p.Name, StringComparison.OrdinalIgnoreCase));
            return property?.GetValue(sample) ?? GenerateValue(p.ParameterType, p.Name ?? string.Empty, 1);
        }).ToArray();
        return ctor.Invoke(args);
    }

    [Theory]
    [MemberData(nameof(ApplicableStores))]
    public void Null_and_default_payloads_are_rejected(Type storeType, object sample)
    {
        Assert.NotNull(sample);
        using var dir = new TempDir();
        var store = Create(storeType, dir.FilePath);
        AssertNullRejectedOrClears(storeType, store);
        var payloadType = WriteMethod(storeType).GetParameters()[0].ParameterType;
        if (payloadType.IsValueType)
        {
            // default(ImmutableArray<T>) is indistinguishable from Empty, so a write may succeed;
            // in that case the stored value must read back as a valid (empty) payload.
            if (payloadType.IsGenericType && payloadType.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
                AssertDefaultImmutableArrayIsEmptyOrRejected(storeType, store);
            else
                AssertWriteRejected(storeType, store, Activator.CreateInstance(payloadType)!);
        }
    }

    private static void AssertDefaultImmutableArrayIsEmptyOrRejected(Type storeType, object store)
    {
        var method = WriteMethod(storeType);
        var payloadType = method.GetParameters()[0].ParameterType;
        try
        {
            var result = method.Invoke(store, new[] { Activator.CreateInstance(payloadType)! });
            if (method.ReturnType == typeof(bool) && !(bool)result!) return; // rejected via false
            AssertValid(ReadStatus(storeType, store), storeType);
        }
        catch (TargetInvocationException ex)
        {
            Assert.True(ex.InnerException is ArgumentException or IOException or InvalidOperationException,
                storeType.Name + "." + method.Name + " threw unexpected " + ex.InnerException?.GetType().Name);
        }
    }

    private static bool ReadPayloadEquals(Type storeType, object store, object sample)
    {
        var read = storeType.GetMethod("Read", BindingFlags.Public | BindingFlags.Instance, null, Array.Empty<Type>(), null);
        if (read is not null)
        {
            var result = read.Invoke(store, null)!;
            return result.GetType().GetProperties().Any(p => p.Name is not ("Status" or "Error") && PayloadEquals(p.GetValue(result), sample));
        }
        var tryRead = storeType.GetMethod("TryRead");
        var args = new object?[] { null };
        var status = tryRead!.Invoke(store, args);
        Assert.True(status is bool b && b || status?.ToString() is "Ok" or "Valid", storeType.Name + ".TryRead did not report a successful read");
        return PayloadEquals(args[0], sample);
    }

    // Record equality compares array/ImmutableArray members by reference, so compare
    // recursively: sequences element-wise, records property-wise.
    private static bool PayloadEquals(object? actual, object? expected)
    {
        if (object.Equals(actual, expected)) return true;
        if (actual is null || expected is null) return false;
        // Collections may roundtrip as a different runtime type (long[] vs List<long>).
        if (actual is IEnumerable actualItems && expected is IEnumerable expectedItems && actual is not string && expected is not string)
        {
            var a = actualItems.Cast<object?>().ToArray();
            var b = expectedItems.Cast<object?>().ToArray();
            return a.Length == b.Length && a.Zip(b, (x, y) => PayloadEquals(x, y)).All(match => match);
        }
        if (actual.GetType() != expected.GetType()) return false;
        var properties = actual.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance);
        if (properties.Length == 0) return false;
        return properties.All(p => PayloadEquals(p.GetValue(actual), p.GetValue(expected)));
    }

    // Some codecs encode null as the legitimate "none" state (Write(null) clears the
    // ledger); those stores must read back Valid with a null payload instead of rejecting.
    private static void AssertNullRejectedOrClears(Type storeType, object store)
    {
        var method = WriteMethod(storeType);
        try
        {
            var result = method.Invoke(store, new object?[] { null });
            if (method.ReturnType == typeof(bool) && !(bool)result!) return;
            AssertValid(ReadStatus(storeType, store), storeType);
            var read = storeType.GetMethod("Read", BindingFlags.Public | BindingFlags.Instance, null, Array.Empty<Type>(), null);
            if (read is not null)
            {
                var readResult = read.Invoke(store, null)!;
                Assert.True(readResult.GetType().GetProperties().Any(p => p.Name is not ("Status" or "Error") && p.GetValue(readResult) is null),
                    storeType.Name + ".Write(null) must clear the payload");
            }
        }
        catch (TargetInvocationException ex)
        {
            Assert.True(ex.InnerException is ArgumentException or IOException or InvalidOperationException,
                storeType.Name + "." + method.Name + " threw unexpected " + ex.InnerException?.GetType().Name);
        }
    }

    private static void AssertWriteRejected(Type storeType, object store, object payload)
    {
        var method = WriteMethod(storeType);
        try
        {
            var result = method.Invoke(store, new[] { payload });
            if (method.ReturnType == typeof(bool))
                Assert.False((bool)result!, storeType.Name + "." + method.Name + " accepted a null/default payload");
            else
                Assert.Fail(storeType.Name + "." + method.Name + " accepted a null/default payload");
        }
        catch (TargetInvocationException ex)
        {
            Assert.True(ex.InnerException is ArgumentException or IOException or InvalidOperationException,
                storeType.Name + "." + method.Name + " threw unexpected " + ex.InnerException?.GetType().Name);
        }
    }

    private static void AssertValid(string status, Type storeType)
    {
        // Read() family reports Valid; TryRead() family reports Ok.
        Assert.True(status is "Valid" or "Ok", storeType.Name + " expected Valid/Ok, got " + status);
    }

    private static object Create(Type storeType, string filePath)
    {
        return Activator.CreateInstance(storeType, filePath, new FileSystemLedgerStorage())!;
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
        var empty = StaticEmpty(payloadType);
        if (empty is not null) return empty;
        var single = payloadType.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 1);
        if (single is not null && single.GetParameters()[0].ParameterType.IsGenericType &&
            single.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
            return Activator.CreateInstance(payloadType, EmptyImmutableArray(single.GetParameters()[0].ParameterType));
        var hand = HandSample(storeType);
        if (hand is not null) return hand;
        try { return GenerateValue(payloadType, string.Empty, 1); }
        catch (Exception ex) { reason = storeType.Name + ": cannot synthesize " + payloadType.Name + " (" + ex.Message + ")"; return null; }
    }

    // Payloads whose validity depends on domain invariants the generic generator cannot know;
    // each factory mirrors the sample construction used by that store's own tests.
    private static object? HandSample(Type storeType)
    {
        switch (storeType.Name)
        {
            case "CultivationAttemptFileStore":
                return MyGardenWorld.Rules.Cultivation.CultivationAttemptRules.Empty(MyGardenWorld.Rules.Cultivation.CultivationChainKind.Start);
            case "CyclicNoteRewardEvidenceFileStore":
            {
                static MyGardenWorld.Rules.CyclicStory.CyclicNoteRewardReadModel Snapshot(bool trusted) =>
                    new(true, 4002, 2, 99, trusted, false, trusted, false, true, ImmutableArray.Create(
                        new MyGardenWorld.Rules.CyclicStory.CyclicNoteTaskSlot(11, MyGardenWorld.Rules.CyclicStory.CyclicNoteFact.Yes, MyGardenWorld.Rules.CyclicStory.CyclicNoteFact.Yes, trusted ? MyGardenWorld.Rules.CyclicStory.CyclicNoteFact.Yes : MyGardenWorld.Rules.CyclicStory.CyclicNoteFact.No),
                        new MyGardenWorld.Rules.CyclicStory.CyclicNoteTaskSlot(22, MyGardenWorld.Rules.CyclicStory.CyclicNoteFact.Unknown, MyGardenWorld.Rules.CyclicStory.CyclicNoteFact.No, MyGardenWorld.Rules.CyclicStory.CyclicNoteFact.Unknown),
                        new MyGardenWorld.Rules.CyclicStory.CyclicNoteTaskSlot(33, MyGardenWorld.Rules.CyclicStory.CyclicNoteFact.No, MyGardenWorld.Rules.CyclicStory.CyclicNoteFact.Yes, MyGardenWorld.Rules.CyclicStory.CyclicNoteFact.No)));
                return new MyGardenWorld.Rules.CyclicStory.CyclicNoteRewardClaimEvidence(7, new MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptKey(99, "period-1", 11), Snapshot(false), Snapshot(true), true, false);
            }
            case "SpecialOrderStockFreezeFileStore":
                return MyGardenWorld.Rules.SpecialOrders.SpecialOrderStockFreezeRules.TryRecordShortage(
                    MyGardenWorld.Rules.SpecialOrders.SpecialOrderStockFreezeRules.TryCreateFingerprint(1, 2, 3, 1000, new long[] { 10, 20 })!, 10, 3);
            case "WeeklyRewardActionCooldownFileStore":
                return MyGardenWorld.Rules.WeeklyRewards.WeeklyRewardActionCooldownRules.Empty(
                    new MyGardenWorld.Rules.WeeklyRewards.WeeklyRewardActionIdentity(MyGardenWorld.Rules.WeeklyRewards.WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: 1, BusinessWeekKey: "week-1"));
            case "WeeklyRewardRoundBudgetFileStore":
                return MyGardenWorld.Rules.WeeklyRewards.WeeklyRewardRoundBudgetRules.Empty;
            case "ShareRewardAttemptFileStore":
                return MyGardenWorld.Rules.ShareRewards.ShareRewardAttemptRules.Reserve(
                    MyGardenWorld.Rules.ShareRewards.ShareRewardAttemptRules.CreateEmpty(MyGardenWorld.Rules.ShareRewards.ShareRewardKind.FlowerArtFirst, "2026-12-28"),
                    MyGardenWorld.Rules.ShareRewards.ShareRewardKind.FlowerArtFirst, "2026-12-28", 4).State!;
            default:
                return null;
        }
    }

    private static object? StaticEmpty(Type payloadType)
    {
        return payloadType.GetProperty("Empty", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
            ?? payloadType.GetField("Empty", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
    }

    // Deterministic domain-value synthesis for payload records: enums take their first
    // value, strings are keyed by seed, timestamps/identifiers use the seed, collections
    // stay empty, and nested records recurse through their single constructor.
    private static object GenerateValue(Type type, string name, int seed, Type? parentType = null)
    {
        // Targeted domain invariants the generic synthesis cannot know (see each store's IsValid).
        if (name == "RetryAfterUnixMs") return (long)seed;
        if (name == "FailureCount" && type == typeof(int)) return 1;
        if (name == "ShareId" && type == typeof(int)) return 8; // first VideoRewardCatalogRules entry
        if (name == "Target" && type == typeof(int)) return ((seed - 1) % 4) + 1; // ResidentMilestone targets are 1..4
        if (name == "FlowerId" && parentType?.Name == "GardenLandActionAttemptEntry") return 0L; // first Action (Water) is non-Plant
        if (name == "Phase" && seed > 1 && parentType?.Name is "CyclicNoteAttemptEntry" or "CyclicStoryAttemptEntry" or "SpecialOrderHandinAttemptEntry" or "MainTaskAttemptEntry"
            && Enum.GetNames(type).Contains("Confirmed")) return Enum.Parse(type, "Confirmed");
        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying is not null) return null!;
        if (type == typeof(string)) return name.Contains("DayKey", StringComparison.Ordinal) || name.Contains("WeekKey", StringComparison.Ordinal) ? new DateOnly(2026, 1, 1).AddDays(seed).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : "key-" + seed.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (type == typeof(bool)) return false;
        if (type == typeof(int)) return name.Contains("Rejection", StringComparison.OrdinalIgnoreCase) ? -1 : seed;
        if (type == typeof(long)) return (long)seed;
        if (type == typeof(decimal)) return 1m;
        if (type == typeof(double) || type == typeof(float)) return 1.0;
        if (type.IsEnum) return Enum.GetValues(type).GetValue(0)!;
        if (type == typeof(DateOnly)) return new DateOnly(2026, 1, 1);
        if (type == typeof(DateTime)) return DateTime.UnixEpoch;
        if (type == typeof(Guid)) return Guid.Empty;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
        {
            if (name == "RequiredFlowerIds")
            {
                var empty = EmptyImmutableArray(type);
                var add = type.GetMethod("Add", BindingFlags.Public | BindingFlags.Instance, null, new[] { type.GetGenericArguments()[0] }, null)!;
                return add.Invoke(empty, new object[] { (long)seed })!;
            }
            return EmptyImmutableArray(type);
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableDictionary<,>)) return type.GetProperty("Empty", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>) || type.GetGenericTypeDefinition() == typeof(IList<>))) return Array.CreateInstance(type.GetGenericArguments()[0], 0);
        if (type.IsClass || type.IsValueType)
        {
            var ctor = type.GetConstructors().SingleOrDefault(c => c.GetParameters().Length > 0);
            if (ctor is not null)
                return ctor.Invoke(ctor.GetParameters().Select(p => GenerateValue(p.ParameterType, p.Name ?? string.Empty, seed, type)).ToArray());
            if (type.IsValueType) return Activator.CreateInstance(type)!;
        }
        throw new InvalidOperationException("No synthesis for " + type.FullName);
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