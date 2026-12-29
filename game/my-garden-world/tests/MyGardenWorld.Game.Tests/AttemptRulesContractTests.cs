using System.Collections.Immutable;
using System.Reflection;
using System.Text;
using MyGardenWorld.Rules.Cultivation;
using MyGardenWorld.Rules.FlowerUpgrade;
using MyGardenWorld.Rules.MaterialShop;
using MyGardenWorld.Rules.PalaceOrders;
using MyGardenWorld.Rules.ShareRewards;
using MyGardenWorld.Rules.SpecialOrders;
using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Game.Tests;

/// <summary>
/// Shared behavioural contract for attempt ledgers. Collection ledgers are exercised through a reflection
/// adapter that drives the same invariants for every registered rules class: reserve acceptance, duplicate
/// non-increasing and invalid-key rejection, invalid-state rejection, phase/key/id invariants, lifecycle
/// transitions and the 500-entry capacity boundary. Ledgers whose reserve/transition surface does not fit
/// the generic shape are covered by the explicit hand adapters at the bottom; a rules class that is neither
/// generic nor hand-adapted fails <see cref="Every_attempt_rules_class_is_covered"/>.
/// </summary>
public sealed class AttemptRulesContractTests
{
    private static readonly HashSet<string> HandAdapted = new(StringComparer.Ordinal)
    {
        "MaterialShopRefreshAttemptRules", "MainTaskRewardAttemptRules", "CultivationAttemptRules",
        "FlowerUpgradeAttemptRules", "ShareRewardAttemptRules", "MonthFlowerAttemptRules",
        "SpecialOrderHandinAttemptRules"
    };

    public sealed class Adapter
    {
        public required Type Rules { get; init; }
        public required Type Ledger { get; init; }
        public required Type Entry { get; init; }
        public required MethodInfo IsValid { get; init; }
        public required MethodInfo Reserve { get; init; }
        public required PropertyInfo Entries { get; init; }
        public required Type ImmutableArrayOfEntry { get; init; }
        public MethodInfo[] Marks { get; init; } = Array.Empty<MethodInfo>();
        public int? Cap { get; init; }
    }

    private static readonly Lazy<Adapter[]> GenericAdapters = new(BuildGenericAdapters);
    private static readonly Lazy<Adapter[]> CappedAdapters = new(() => GenericAdapters.Value.Where(a => a.Cap.HasValue).ToArray());

    public static TheoryData<Adapter> GenericData => new(GenericAdapters.Value);
    public static TheoryData<Adapter> CappedData => new(CappedAdapters.Value);

    [Fact]
    public void Every_attempt_rules_class_is_covered()
    {
        var assembly = typeof(MyGardenWorld.Rules.ActivityRewards.YzCallAttemptRules).Assembly;
        var rules = assembly.GetTypes().Where(t => t.IsClass && t.IsAbstract && t.Name.EndsWith("AttemptRules", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(rules);
        var generic = GenericAdapters.Value.Select(a => a.Rules.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var type in rules)
            Assert.True(generic.Contains(type.Name) || HandAdapted.Contains(type.Name), $"{type.FullName} is neither generic nor hand-adapted.");
    }

    [Theory]
    [MemberData(nameof(GenericData))]
    public void Empty_ledger_is_valid_and_null_is_invalid(Adapter adapter)
    {
        Assert.True(CheckValid(adapter, EmptyLedger(adapter)));
        Assert.False(CheckValid(adapter, null));
    }

    [Theory]
    [MemberData(nameof(GenericData))]
    public void Reserve_valid_sample_is_accepted_and_result_is_valid(Adapter adapter)
    {
        var (accepted, state) = InvokeReserve(adapter, EmptyLedger(adapter), 1, 1);
        Assert.True(accepted);
        Assert.NotNull(state);
        Assert.True(CheckValid(adapter, state));
        Assert.Single(EntriesOf(adapter, state!));
    }

    [Theory]
    [MemberData(nameof(GenericData))]
    public void Reserve_duplicate_attempt_id_is_rejected(Adapter adapter)
    {
        var (_, state) = InvokeReserve(adapter, EmptyLedger(adapter), 1, 1);
        var (accepted, _) = InvokeReserve(adapter, state, 1, 2);
        Assert.False(accepted);
    }

    [Theory]
    [MemberData(nameof(GenericData))]
    public void Reserve_duplicate_business_key_is_rejected(Adapter adapter)
    {
        // Business keys are unique for most ledgers, but some cap repetitions per key (daily limit).
        // Reserving the same key repeatedly must eventually be rejected, well before the ledger cap.
        object? state = EmptyLedger(adapter);
        var rejected = false;
        for (var attemptId = 1; attemptId <= 32; attemptId++)
        {
            var (accepted, next) = InvokeReserve(adapter, state, attemptId, 1);
            if (!accepted) { rejected = true; break; }
            state = next;
        }
        Assert.True(rejected, $"{adapter.Rules.Name}: duplicate business key was never rejected.");
    }

    [Theory]
    [MemberData(nameof(GenericData))]
    public void Reserve_non_increasing_attempt_id_is_rejected(Adapter adapter)
    {
        var (_, state) = InvokeReserve(adapter, EmptyLedger(adapter), 2, 1);
        var (accepted, _) = InvokeReserve(adapter, state, 1, 2);
        Assert.False(accepted);
    }

    [Theory]
    [MemberData(nameof(GenericData))]
    public void Reserve_non_positive_attempt_id_is_rejected(Adapter adapter)
    {
        var (accepted, _) = InvokeReserve(adapter, EmptyLedger(adapter), 0, 1);
        Assert.False(accepted);
    }

    [Theory]
    [MemberData(nameof(GenericData))]
    public void Reserve_invalid_key_argument_is_rejected(Adapter adapter)
    {
        var (accepted, _) = InvokeReserveWithInvalidKey(adapter, EmptyLedger(adapter), 1);
        Assert.False(accepted);
    }

    [Theory]
    [MemberData(nameof(GenericData))]
    public void Reserve_on_invalid_state_is_rejected(Adapter adapter)
    {
        var invalid = LedgerFromArray(adapter, Activator.CreateInstance(adapter.ImmutableArrayOfEntry)!);
        Assert.False(CheckValid(adapter, invalid));
        var (accepted, _) = InvokeReserve(adapter, invalid, 1, 1);
        Assert.False(accepted);
    }

    [Theory]
    [MemberData(nameof(GenericData))]
    public void IsValid_rejects_undefined_phase(Adapter adapter)
    {
        var (_, state) = InvokeReserve(adapter, EmptyLedger(adapter), 1, 1);
        var entry = EntriesOf(adapter, state!)[0];
        var bad = LedgerFromEntries(adapter, new[] { EntryWithPhase(adapter, entry, 999) });
        Assert.False(CheckValid(adapter, bad));
    }

    [Theory]
    [MemberData(nameof(GenericData))]
    public void IsValid_rejects_duplicate_business_key_and_non_increasing_ids(Adapter adapter)
    {
        var (_, state) = InvokeReserve(adapter, EmptyLedger(adapter), 1, 1);
        var entry = EntriesOf(adapter, state!)[0];
        // Repeat the same business key well past any per-key daily limit (e.g. 20) so the ledger is invalid
        // even for ledgers that allow limited repetitions of a key.
        var duplicateKeyEntries = new List<object> { entry };
        for (var i = 2; i <= 21; i++) duplicateKeyEntries.Add(EntryWithAttemptId(adapter, entry, i));
        var duplicateKey = LedgerFromEntries(adapter, duplicateKeyEntries.ToArray());
        Assert.False(CheckValid(adapter, duplicateKey));
        var nonIncreasing = LedgerFromEntries(adapter, new[] { EntryWithAttemptId(adapter, entry, 2), entry });
        Assert.False(CheckValid(adapter, nonIncreasing));
    }

    [Theory]
    [MemberData(nameof(GenericData))]
    public void Lifecycle_transition_from_reserved_is_accepted_and_unknown_id_rejected(Adapter adapter)
    {
        Assert.NotEmpty(adapter.Marks);
        var (_, state) = InvokeReserve(adapter, EmptyLedger(adapter), 1, 1);
        var current = state!;
        var moved = false;
        foreach (var mark in adapter.Marks)
        {
            var (accepted, next) = InvokeMark(adapter, mark, current, 1);
            if (accepted)
            {
                Assert.NotNull(next);
                Assert.True(CheckValid(adapter, next));
                current = next!;
                moved = true;
            }
        }
        Assert.True(moved, $"{adapter.Rules.Name}: no Mark/Settle/Resolve transition accepted a reserved entry.");
        foreach (var mark in adapter.Marks)
        {
            var (accepted, _) = InvokeMark(adapter, mark, current, 999);
            Assert.False(accepted, $"{adapter.Rules.Name}.{mark.Name} accepted unknown attempt id 999.");
        }
        var invalid = LedgerFromArray(adapter, Activator.CreateInstance(adapter.ImmutableArrayOfEntry)!);
        var (acceptedOnInvalid, _) = InvokeMark(adapter, adapter.Marks[0], invalid, 1);
        Assert.False(acceptedOnInvalid);
    }

    [Theory]
    [MemberData(nameof(CappedData))]
    public void IsValid_rejects_over_cap_ledger(Adapter adapter)
    {
        var entries = new List<object>();
        for (var i = 1; i <= adapter.Cap!.Value + 1; i++) entries.Add(GenerateEntry(adapter, i, TerminalPhaseValue(adapter)));
        Assert.False(CheckValid(adapter, LedgerFromEntries(adapter, entries.ToArray())));
    }

    [Theory]
    [MemberData(nameof(CappedData))]
    public void Capacity_rejects_overflow_and_existing_entry_still_transitions_when_full(Adapter adapter)
    {
        object state = EmptyLedger(adapter);
        var filledByReserve = true;
        for (var i = 1; i <= adapter.Cap!.Value; i++)
        {
            var (accepted, next) = InvokeReserve(adapter, state, i, i);
            if (!accepted) { filledByReserve = false; break; }
            state = next!;
        }
        if (!filledByReserve)
        {
            // Some ledgers forbid reserving while an unresolved entry exists (or cap the business key space),
            // so a full ledger cannot be grown by Reserve alone. Build it directly: terminal entries plus one
            // still-unresolved entry with the highest id, then prove overflow rejection and transition.
            var entries = new List<object>();
            for (var i = 1; i < adapter.Cap.Value; i++) entries.Add(GenerateEntry(adapter, i, TerminalPhaseValue(adapter)));
            entries.Add(GenerateEntry(adapter, adapter.Cap.Value, ReservedPhaseValue(adapter)));
            state = LedgerFromEntries(adapter, entries.ToArray());
            Assert.True(CheckValid(adapter, state));
        }
        Assert.Equal(adapter.Cap.Value, EntriesOf(adapter, state).Length);
        var (overflowAccepted, _) = InvokeReserve(adapter, state, adapter.Cap.Value + 1, adapter.Cap.Value + 1);
        Assert.False(overflowAccepted);
        var current = state;
        var moved = false;
        foreach (var attemptId in new[] { 1L, (long)adapter.Cap.Value })
        {
            foreach (var mark in adapter.Marks)
            {
                var (accepted, next) = InvokeMark(adapter, mark, current, attemptId);
                if (accepted) { current = next!; moved = true; break; }
            }
            if (moved) break;
        }
        Assert.True(moved, $"{adapter.Rules.Name}: existing entry could not transition while ledger is full.");
        Assert.True(CheckValid(adapter, current));
    }
    // ---- generic adapter plumbing ----

    private static Adapter[] BuildGenericAdapters()
    {
        var assembly = typeof(MyGardenWorld.Rules.ActivityRewards.YzCallAttemptRules).Assembly;
        var adapters = new List<Adapter>();
        foreach (var type in assembly.GetTypes().Where(t => t.IsClass && t.IsAbstract && t.Name.EndsWith("AttemptRules", StringComparison.Ordinal)))
        {
            if (HandAdapted.Contains(type.Name)) continue;
            var isValid = type.GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(m => m.Name == "IsValid" && m.ReturnType == typeof(bool) && m.GetParameters().Length == 1);
            if (isValid is null) continue;
            var ledger = Nullable.GetUnderlyingType(isValid.GetParameters()[0].ParameterType) ?? isValid.GetParameters()[0].ParameterType;
            var reserve = type.GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(m => m.Name == "Reserve" && m.GetParameters().Length > 1 && m.GetParameters()[0].ParameterType == ledger);
            if (reserve is null) continue;
            var transition = reserve.ReturnType;
            var acceptedProp = transition.GetProperty("Accepted");
            var stateProp = transition.GetProperty("State");
            if (acceptedProp is null || stateProp is null || stateProp.PropertyType != ledger) continue;
            var entries = ledger.GetProperty("Entries");
            if (entries is null || entries.PropertyType.IsGenericType && entries.PropertyType.GetGenericTypeDefinition() != typeof(ImmutableArray<>)) continue;
            var entry = entries.PropertyType.GetGenericArguments()[0];
            var marks = type.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m =>
                (m.Name.StartsWith("Mark", StringComparison.Ordinal) || m.Name.StartsWith("Settle", StringComparison.Ordinal) || m.Name.StartsWith("Resolve", StringComparison.Ordinal)) &&
                m.GetParameters().Length >= 2 && m.GetParameters()[0].ParameterType == ledger && m.GetParameters()[1].ParameterType == typeof(long) &&
                m.ReturnType.GetProperty("Accepted") is not null && m.ReturnType.GetProperty("State")?.PropertyType == ledger).ToArray();
            if (marks.Length == 0) continue;
            int? cap = null;
            foreach (var fieldName in new[] { "MaxKeptAttempts", "MaxRetainedEntries" })
            {
                var field = type.GetField(fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (field is not null && field.IsLiteral && field.GetRawConstantValue() is int value) cap = value;
            }
            adapters.Add(new() { Rules = type, Ledger = ledger, Entry = entry, IsValid = isValid, Reserve = reserve, Entries = entries, ImmutableArrayOfEntry = entries.PropertyType, Marks = marks, Cap = cap });
        }
        return adapters.OrderBy(a => a.Rules.FullName, StringComparer.Ordinal).ToArray();
    }

    private static bool CheckValid(Adapter adapter, object? state) => (bool)adapter.IsValid.Invoke(null, new[] { state })!;

    private static object EmptyLedger(Adapter adapter)
    {
        var emptyProperty = adapter.Ledger.GetProperty("Empty", BindingFlags.Public | BindingFlags.Static);
        if (emptyProperty is not null) return emptyProperty.GetValue(null)!;
        var emptyField = adapter.Ledger.GetField("Empty", BindingFlags.Public | BindingFlags.Static);
        if (emptyField is not null) return emptyField.GetValue(null)!;
        var ctor = adapter.Ledger.GetConstructors().Single(c => c.GetParameters().Length == 1 && c.GetParameters()[0].ParameterType == adapter.ImmutableArrayOfEntry);
        return ctor.Invoke(new[] { EmptyImmutableArray(adapter) });
    }

    private static object EmptyImmutableArray(Adapter adapter) =>
        adapter.ImmutableArrayOfEntry.GetField("Empty", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

    private static object LedgerFromArray(Adapter adapter, object immutableArray)
    {
        var ctor = adapter.Ledger.GetConstructors().Single(c => c.GetParameters().Length == 1 && c.GetParameters()[0].ParameterType == adapter.ImmutableArrayOfEntry);
        return ctor.Invoke(new[] { immutableArray });
    }

    private static object LedgerFromEntries(Adapter adapter, object[] entries)
    {
        var add = adapter.ImmutableArrayOfEntry.GetMethod("Add", BindingFlags.Public | BindingFlags.Instance)!;
        var current = adapter.ImmutableArrayOfEntry.GetField("Empty", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        foreach (var entry in entries) current = add.Invoke(current, new[] { entry })!;
        return LedgerFromArray(adapter, current);
    }

    private static object[] EntriesOf(Adapter adapter, object state)
    {
        var value = adapter.Entries.GetValue(state)!;
        var result = new List<object>();
        foreach (var entry in (System.Collections.IEnumerable)value) result.Add(entry);
        return result.ToArray();
    }

    private static (bool Accepted, object? State) InvokeReserve(Adapter adapter, object? state, long attemptId, int seed)
    {
        var parameters = adapter.Reserve.GetParameters().Skip(1).ToArray();
        var hasAction = parameters.Any(p => p.Name == "action");
        var args = new List<object?> { state };
        foreach (var parameter in parameters)
        {
            if (parameter.Name == "attemptId") args.Add((object)attemptId);
            else if (parameter.Name == "flowerId" && hasAction) args.Add((object)0L);
            else if (parameter.Name == "shareId") args.Add(CatalogShareId(adapter));
            else args.Add(GenerateValue(parameter.ParameterType, parameter.Name ?? "", seed));
        }
        var result = adapter.Reserve.Invoke(null, args.ToArray())!;
        var accepted = (bool)result.GetType().GetProperty("Accepted")!.GetValue(result)!;
        var stateValue = result.GetType().GetProperty("State")!.GetValue(result);
        return (accepted, stateValue);
    }

    private static (bool Accepted, object? State) InvokeReserveWithInvalidKey(Adapter adapter, object? state, long attemptId)
    {
        var parameters = adapter.Reserve.GetParameters().Skip(1).ToArray();
        var targetIndex = Array.FindIndex(parameters, p => p.Name != "attemptId");
        Assert.True(targetIndex >= 0, $"{adapter.Rules.Name} has no key argument to invalidate.");
        var args = new List<object?> { state };
        for (var i = 0; i < parameters.Length; i++)
        {
            args.Add(i == targetIndex ? InvalidValue(parameters[i].ParameterType, parameters[i].Name ?? "")
                : parameters[i].Name == "attemptId" ? (object)attemptId : GenerateValue(parameters[i].ParameterType, parameters[i].Name ?? "", 1));
        }
        var result = adapter.Reserve.Invoke(null, args.ToArray())!;
        var accepted = (bool)result.GetType().GetProperty("Accepted")!.GetValue(result)!;
        var stateValue = result.GetType().GetProperty("State")!.GetValue(result);
        return (accepted, stateValue);
    }

    private static (bool Accepted, object? State) InvokeMark(Adapter adapter, MethodInfo mark, object state, long attemptId)
    {
        var args = new List<object?> { state, (long)attemptId };
        foreach (var parameter in mark.GetParameters().Skip(2))
            args.Add(GenerateValue(parameter.ParameterType, parameter.Name ?? "", (int)attemptId));
        var result = mark.Invoke(null, args.ToArray())!;
        var accepted = (bool)result.GetType().GetProperty("Accepted")!.GetValue(result)!;
        var stateValue = result.GetType().GetProperty("State")!.GetValue(result);
        return (accepted, stateValue);
    }

    private static object CatalogShareId(Adapter adapter)
    {
        var catalog = adapter.Rules.Assembly.GetType("MyGardenWorld.Rules.VideoRewards.VideoRewardCatalogRules");
        Assert.NotNull(catalog);
        var entries = (System.Collections.IEnumerable)catalog!.GetField("Entries", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        foreach (var entry in entries) return (int)entry.GetType().GetProperty("ShareId")!.GetValue(entry)!;
        throw new InvalidOperationException("VideoRewardCatalogRules.Entries is empty.");
    }

    private static object GenerateEntry(Adapter adapter, int seed, int? phaseValue)
    {
        var ctor = adapter.Entry.GetConstructors().Single();
        var args = new List<object?>();
        foreach (var parameter in ctor.GetParameters())
        {
            if (parameter.Name == "AttemptId") args.Add((object)(long)seed);
            else if (phaseValue.HasValue && parameter.ParameterType.IsEnum && parameter.Name!.Contains("Phase", StringComparison.Ordinal))
                args.Add(Enum.ToObject(parameter.ParameterType, phaseValue.Value));
            else if (parameter.Name == "Rejection") args.Add((object)-1);
            else if (parameter.ParameterType == typeof(string) && (parameter.Name == "DayKey" || parameter.Name == "WeekKey")) args.Add(new DateOnly(2026, 1, 1).AddDays(seed - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            else if (parameter.Name == "Target" && parameter.ParameterType == typeof(int)) args.Add(1 + seed % 4);
            else args.Add(GenerateValue(parameter.ParameterType, parameter.Name ?? "", seed));
        }
        return ctor.Invoke(args.ToArray());
    }

    private static int TerminalPhaseValue(Adapter adapter)
    {
        var phaseType = adapter.Entry.GetProperties().First(p => p.PropertyType.IsEnum && p.Name.Contains("Phase", StringComparison.Ordinal)).PropertyType;
        foreach (var name in new[] { "Confirmed", "BusinessRejected", "Rejected" })
            if (Enum.TryParse(phaseType, name, out var value)) return ((IConvertible)value).ToInt32(System.Globalization.CultureInfo.InvariantCulture);
        var values = Enum.GetValues(phaseType);
        return ((IConvertible)values.GetValue(values.Length - 1)!).ToInt32(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static int ReservedPhaseValue(Adapter adapter)
    {
        var (_, state) = InvokeReserve(adapter, EmptyLedger(adapter), 1, 1);
        if (state is not null)
        {
            var entries = EntriesOf(adapter, state);
            if (entries.Length > 0)
            {
                var phaseProperty = adapter.Entry.GetProperties().First(p => p.PropertyType.IsEnum && p.Name.Contains("Phase", StringComparison.Ordinal));
                return ((IConvertible)phaseProperty.GetValue(entries[0])!).ToInt32(System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        return 0;
    }

    private static object EntryWithPhase(Adapter adapter, object entry, int phaseValue)
    {
        var ctor = adapter.Entry.GetConstructors().Single();
        var args = new List<object?>();
        foreach (var parameter in ctor.GetParameters())
        {
            var value = adapter.Entry.GetProperty(parameter.Name!)!.GetValue(entry);
            if (parameter.ParameterType.IsEnum && parameter.Name!.Contains("Phase", StringComparison.Ordinal))
                value = Enum.ToObject(parameter.ParameterType, phaseValue);
            args.Add(value);
        }
        return ctor.Invoke(args.ToArray());
    }

    private static object EntryWithAttemptId(Adapter adapter, object entry, long attemptId)
    {
        var ctor = adapter.Entry.GetConstructors().Single();
        var args = new List<object?>();
        foreach (var parameter in ctor.GetParameters())
        {
            var value = parameter.Name == "AttemptId" ? (object)attemptId : adapter.Entry.GetProperty(parameter.Name!)!.GetValue(entry);
            args.Add(value);
        }
        return ctor.Invoke(args.ToArray());
    }

    private static object InvalidValue(Type type, string name)
    {
        if (type == typeof(long) || type == typeof(int)) return type == typeof(long) ? (object)0L : 0;
        if (type == typeof(string)) return "";
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
            return type.GetField("Empty", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        if (type.IsClass && !type.IsPrimitive && type != typeof(string))
        {
            var ctor = type.GetConstructors().Single();
            var args = new List<object?>();
            foreach (var parameter in ctor.GetParameters())
                args.Add(parameter.ParameterType == typeof(long) || parameter.ParameterType == typeof(int) || parameter.ParameterType == typeof(string)
                    ? InvalidValue(parameter.ParameterType, parameter.Name ?? "") : GenerateValue(parameter.ParameterType, parameter.Name ?? "", 1));
            return ctor.Invoke(args.ToArray());
        }
        return GenerateValue(type, name, 1);
    }

    private static object GenerateValue(Type type, string name, int seed)
    {
        if (type == typeof(long)) return (long)seed;
        if (type == typeof(int)) return seed;
        if (type == typeof(string)) return name.Contains("Day", StringComparison.OrdinalIgnoreCase) || name.Contains("Week", StringComparison.OrdinalIgnoreCase) || name.Contains("Period", StringComparison.OrdinalIgnoreCase) ? new DateOnly(2026, 1, 1).AddDays(seed - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : $"key-{seed}";
        if (type == typeof(decimal)) return (decimal)seed;
        if (type == typeof(bool)) return true;
        if (type == typeof(DateOnly)) return new DateOnly(2026, 1, 1);
        if (type.IsEnum) return Enum.GetValues(type).Cast<object>().First();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
            return type.GetField("Empty", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
            return Array.CreateInstance(type.GetGenericArguments()[0], 0);
        if (type.IsClass && type != typeof(string))
        {
            var ctor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
            return ctor.Invoke(ctor.GetParameters().Select(p => GenerateValue(p.ParameterType, p.Name ?? "", seed)).ToArray());
        }
        throw new NotSupportedException($"No sample generator for {type} ({name}).");
    }

    // ---- hand adapters for ledgers whose surface does not fit the generic shape ----

    [Fact]
    public void MaterialShopRefresh_contract()
    {
        Assert.True(MaterialShopRefreshAttemptRules.IsValid(MaterialShopRefreshAttemptLedger.Empty));
        Assert.False(MaterialShopRefreshAttemptRules.IsValid(null));
        Assert.True(MaterialShopRefreshAttemptRules.TryReserve(MaterialShopRefreshAttemptLedger.Empty, "2026-01-01", 1, 10, 1, out var state, out _));
        Assert.True(MaterialShopRefreshAttemptRules.IsValid(state));
        Assert.False(MaterialShopRefreshAttemptRules.TryReserve(state, "2026-01-01", 1, 10, 1, out _, out _));
        Assert.False(MaterialShopRefreshAttemptRules.TryReserve(MaterialShopRefreshAttemptLedger.Empty, "2026-01-01", 0, 10, 1, out _, out _));
        Assert.True(MaterialShopRefreshAttemptRules.TryMarkPending(state, "2026-01-01", 1, out var pending, out _));
        Assert.True(MaterialShopRefreshAttemptRules.TryMarkConfirmed(pending, "2026-01-01", 1, out var confirmed, out _));
        Assert.True(MaterialShopRefreshAttemptRules.IsValid(confirmed));
        Assert.False(MaterialShopRefreshAttemptRules.TryMarkPending(confirmed, "2026-01-01", 99, out _, out _));
    }

    [Fact]
    public void MaterialShopRefresh_capacity_is_500_and_pending_transitions_when_full()
    {
        var state = MaterialShopRefreshAttemptLedger.Empty;
        for (var refreshNo = 1; refreshNo <= 500; refreshNo++)
            Assert.True(MaterialShopRefreshAttemptRules.TryReserve(state, "2026-01-01", refreshNo, 10, refreshNo, out state, out _), $"reserve {refreshNo}");
        Assert.False(MaterialShopRefreshAttemptRules.TryReserve(state, "2026-01-01", 501, 10, 501, out _, out _));
        Assert.True(MaterialShopRefreshAttemptRules.TryMarkPending(state, "2026-01-01", 1, out var pending, out _));
        Assert.True(MaterialShopRefreshAttemptRules.IsValid(pending));
    }

    [Fact]
    public void MainTaskReward_contract()
    {
        Assert.True(MainTaskRewardAttemptRules.IsValid(MainTaskRewardAttemptLedgerState.Empty));
        Assert.False(MainTaskRewardAttemptRules.IsValid(null));
        var reserved = MainTaskRewardAttemptRules.Reserve(MainTaskRewardAttemptLedgerState.Empty, 1);
        Assert.True(reserved.Accepted);
        Assert.True(MainTaskRewardAttemptRules.IsValid(reserved.State));
        Assert.False(MainTaskRewardAttemptRules.Reserve(reserved.State, 1).Accepted);
        Assert.False(MainTaskRewardAttemptRules.Reserve(reserved.State, 2).Accepted);
        Assert.False(MainTaskRewardAttemptRules.Reserve(MainTaskRewardAttemptLedgerState.Empty, 0).Accepted);
        var inFlight = MainTaskRewardAttemptRules.MarkInFlight(reserved.State);
        Assert.True(inFlight.Accepted);
        var settled = MainTaskRewardAttemptRules.Settle(inFlight.State, MainTaskRewardRoundOutcome.Confirmed);
        Assert.True(settled.Accepted);
        Assert.True(MainTaskRewardAttemptRules.IsValid(settled.State));
    }

    [Fact]
    public void MainTaskReward_round_capacity_is_10()
    {
        var state = MainTaskRewardAttemptLedgerState.Empty;
        for (var taskId = 1; taskId <= 10; taskId++)
        {
            var reserved = MainTaskRewardAttemptRules.Reserve(state, taskId);
            Assert.True(reserved.Accepted, $"reserve {taskId}");
            var inFlight = MainTaskRewardAttemptRules.MarkInFlight(reserved.State);
            Assert.True(inFlight.Accepted);
            var settled = MainTaskRewardAttemptRules.Settle(inFlight.State, MainTaskRewardRoundOutcome.Confirmed);
            Assert.True(settled.Accepted);
            state = settled.State;
        }
        Assert.False(MainTaskRewardAttemptRules.Reserve(state, 11).Accepted);
    }

    [Fact]
    public void Cultivation_contract()
    {
        var empty = CultivationAttemptRules.Empty(CultivationChainKind.Start);
        Assert.True(CultivationAttemptRules.IsValid(empty));
        Assert.False(CultivationAttemptRules.IsValid(null));
        Assert.False(CultivationAttemptRules.Reserve(empty, 0).Accepted);
        var reserved = CultivationAttemptRules.Reserve(empty, 1);
        Assert.True(reserved.Accepted);
        Assert.True(CultivationAttemptRules.IsValid(reserved.State));
        Assert.False(CultivationAttemptRules.Reserve(reserved.State, 2).Accepted);
        Assert.False(CultivationAttemptRules.Settle(reserved.State, CultivationAttemptOutcome.Confirmed).Accepted);
        var inFlight = CultivationAttemptRules.MarkInFlight(reserved.State);
        Assert.True(inFlight.Accepted);
        var settled = CultivationAttemptRules.Settle(inFlight.State, CultivationAttemptOutcome.Confirmed);
        Assert.True(settled.Accepted);
        Assert.True(CultivationAttemptRules.IsValid(settled.State));
        Assert.False(CultivationAttemptRules.IsValid(new(CultivationChainKind.Start, 1, 2, null, CultivationAttemptPhase.Idle)));
    }

    [Fact]
    public void FlowerUpgrade_contract()
    {
        var cost = new FlowerUpgradeCostRow(1, 1, 10, 2, 3);
        Assert.False(FlowerUpgradeAttemptRules.Create(0, 1, 1, cost).Accepted);
        Assert.False(FlowerUpgradeAttemptRules.Create(1, 2, 1, cost).Accepted);
        var created = FlowerUpgradeAttemptRules.Create(1, 1, 1, cost);
        Assert.True(created.Accepted);
        Assert.Equal(FlowerUpgradeAttemptPhase.Pending, created.State!.Phase);
        var dispatched = FlowerUpgradeAttemptRules.MarkDispatched(created.State, 1000);
        Assert.True(dispatched.Accepted);
        Assert.False(FlowerUpgradeAttemptRules.MarkDispatched(dispatched.State, 1000).Accepted);
        var unknown = FlowerUpgradeAttemptRules.MarkOutcomeUnknown(dispatched.State);
        Assert.True(unknown.Accepted);
        var evidence = new FlowerUpgradeEvidence(true, FlowerUpgradeEvidenceKind.ConfirmedLevelIncrease, "level-increased", 1, null, null, true, true);
        var observed = FlowerUpgradeAttemptRules.Observe(unknown.State, evidence);
        Assert.True(observed.Accepted);
        Assert.Equal(FlowerUpgradeAttemptPhase.Confirmed, observed.State!.Phase);
    }

    [Fact]
    public void ShareReward_contract()
    {
        var empty = ShareRewardAttemptRules.CreateEmpty(ShareRewardKind.LevelUp, "2026-01-01");
        Assert.True(ShareRewardAttemptRules.IsValid(empty));
        Assert.False(ShareRewardAttemptRules.IsValid(null));
        Assert.False(ShareRewardAttemptRules.Reserve(empty, ShareRewardKind.LevelUp, "2026-01-01", 0).Accepted);
        var reserved = ShareRewardAttemptRules.Reserve(empty, ShareRewardKind.LevelUp, "2026-01-01", 1);
        Assert.True(reserved.Accepted);
        Assert.True(ShareRewardAttemptRules.IsValid(reserved.State));
        Assert.False(ShareRewardAttemptRules.Reserve(reserved.State!, ShareRewardKind.LevelUp, "2026-01-01", 2).Accepted);
        Assert.False(ShareRewardAttemptRules.Settle(reserved.State, ShareRewardAttemptPhase.Confirmed).Accepted);
        var inFlight = ShareRewardAttemptRules.MarkInFlight(reserved.State);
        Assert.True(inFlight.Accepted);
        var settled = ShareRewardAttemptRules.Settle(inFlight.State, ShareRewardAttemptPhase.Confirmed);
        Assert.True(settled.Accepted);
        Assert.True(ShareRewardAttemptRules.IsValid(settled.State));
        Assert.False(ShareRewardAttemptRules.Reserve(settled.State!, ShareRewardKind.LevelUp, "2026-01-01", 1).Accepted);
    }

    [Fact]
    public void ShareReward_daily_limit_is_enforced()
    {
        var state = ShareRewardAttemptRules.CreateEmpty(ShareRewardKind.LevelUp, "2026-01-01");
        for (var target = 1; target <= 3; target++)
        {
            var reserved = ShareRewardAttemptRules.Reserve(state, ShareRewardKind.LevelUp, "2026-01-01", target);
            Assert.True(reserved.Accepted, $"reserve {target}");
            var inFlight = ShareRewardAttemptRules.MarkInFlight(reserved.State);
            Assert.True(inFlight.Accepted);
            var settled = ShareRewardAttemptRules.Settle(inFlight.State, ShareRewardAttemptPhase.Confirmed);
            Assert.True(settled.Accepted);
            state = settled.State!;
        }
        Assert.False(ShareRewardAttemptRules.Reserve(state, ShareRewardKind.LevelUp, "2026-01-01", 4).Accepted);
    }

    [Fact]
    public void MonthFlower_contract()
    {
        Assert.True(MonthFlowerAttemptRules.IsValid(MonthFlowerAttemptRules.Empty));
        Assert.False(MonthFlowerAttemptRules.IsValid(null));
        Assert.False(MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 0).Accepted);
        var reserved = MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 1);
        Assert.True(reserved.Accepted);
        Assert.True(MonthFlowerAttemptRules.IsValid(reserved.State));
        Assert.False(MonthFlowerAttemptRules.Reserve(reserved.State, 2).Accepted);
        Assert.False(MonthFlowerAttemptRules.Settle(reserved.State, MonthFlowerAttemptOutcome.Confirmed).Accepted);
        var inFlight = MonthFlowerAttemptRules.MarkInFlight(reserved.State);
        Assert.True(inFlight.Accepted);
        var settled = MonthFlowerAttemptRules.Settle(inFlight.State, MonthFlowerAttemptOutcome.Confirmed);
        Assert.True(settled.Accepted);
        Assert.True(MonthFlowerAttemptRules.IsValid(settled.State));
        Assert.False(MonthFlowerAttemptRules.Reserve(settled.State, 1).Accepted);
    }

    [Fact]
    public void SpecialOrder_contract()
    {
        var fingerprint = new SpecialOrderFingerprint(1, 1, 1, 1, ImmutableArray<long>.Empty.Add(1));
        var reserved = SpecialOrderHandinAttemptRules.Reserve(SpecialOrderHandinAttemptLedger.Empty, 1, SpecialOrderKind.Satin, fingerprint);
        Assert.True(reserved.Accepted);
        Assert.True(SpecialOrderHandinAttemptRules.IsValid(reserved.State));
        Assert.False(SpecialOrderHandinAttemptRules.Reserve(reserved.State, 2, SpecialOrderKind.Satin, fingerprint).Accepted);
        Assert.False(SpecialOrderHandinAttemptRules.Reserve(SpecialOrderHandinAttemptLedger.Empty, 0, SpecialOrderKind.Satin, fingerprint).Accepted);
        var inFlight = SpecialOrderHandinAttemptRules.MarkInFlight(reserved.State, 1);
        Assert.True(inFlight.Accepted);
        var settled = SpecialOrderHandinAttemptRules.SettleInFlight(inFlight.State, 1, SpecialOrderHandinOutcome.Confirmed);
        Assert.True(settled.Accepted);
        Assert.True(SpecialOrderHandinAttemptRules.IsValid(settled.State));
    }
}

