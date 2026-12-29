using System.Collections.Immutable;
using System.Reflection;
using Xunit;

namespace MyGardenWorld.Game.Tests;

// Shared invariant runner for pure Rules: every ledger type that exposes a static
// IsValid(ledger?) and can be built in its empty form must accept the empty ledger
// and reject null. Ledger types whose empty form needs real domain values are
// declared explicitly in InapplicableRules with a reason.
public sealed class RulesContractTests
{
    private static readonly Dictionary<string, string> InapplicableRules = new()
    {
        // Ledger types without a parameterless or single ImmutableArray<> constructor:
        // their empty form needs real domain values (keys, counts, snapshots), so the
        // empty-ledger contract cannot be synthesized generically.
        ["CultivationAttemptRules"] = "CultivationAttemptState has no parameterless or single ImmutableArray<> constructor; empty form needs domain values",
        ["CultivationCooldownCodec"] = "CultivationCooldownLedger has no parameterless or single ImmutableArray<> constructor; empty form needs domain values",
        ["CultivationFailureCooldownRules"] = "CultivationFailureCooldown has no parameterless or single ImmutableArray<> constructor; empty form needs domain values",
        ["CustomerOrderRejectCooldownRules"] = "CustomerOrderRejectCooldownSnapshot has no parameterless or single ImmutableArray<> constructor; empty form needs domain values",
        ["MainTaskRewardRoundRules"] = "MainTaskRewardRoundState has no parameterless or single ImmutableArray<> constructor; empty form needs domain values",
        ["MonthFlowerAttemptRules"] = "MonthFlowerAttemptState has no parameterless or single ImmutableArray<> constructor; empty form needs domain values",
        ["PalaceOrderInventoryReservationRules"] = "PalaceInventoryReservation has no parameterless or single ImmutableArray<> constructor; empty form needs domain values",
        ["PalaceOrderShortageRecoveryRules"] = "PalaceOrderShortageRecord has no parameterless or single ImmutableArray<> constructor; empty form needs domain values",
        ["ShareRewardAttemptRules"] = "ShareRewardAttemptLedger has no parameterless or single ImmutableArray<> constructor; empty form needs domain values",
        ["SpecialOrderStockFreezeRules"] = "SpecialOrderStockFreeze has no parameterless or single ImmutableArray<> constructor; empty form needs domain values",
        ["SpecialOrderVideoFailureCooldownRules"] = "SpecialOrderVideoCooldownKey is a key type, not a ledger; no empty form",
        ["WeeklyRewardActionCooldownRules"] = "WeeklyRewardActionCooldown has no parameterless or single ImmutableArray<> constructor; empty form needs domain values",
        ["WeeklyRewardActionIdentity"] = "WeeklyRewardActionIdentity is an identity type, not a ledger; no empty form",
        ["WeeklyRewardRoundBudgetRules"] = "WeeklyRewardRoundState has no parameterless or single ImmutableArray<> constructor; empty form needs domain values",
    };

    private static IEnumerable<(Type rules, Type ledger)> Discover()
    {
        var asm = Assembly.Load("MyGardenWorld.Rules");
        foreach (var type in asm.GetTypes().Where(t => t.IsClass))
        {
            var method = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "IsValid" && m.ReturnType == typeof(bool)
                    && m.GetParameters().Length == 1 && !m.GetParameters()[0].ParameterType.IsPrimitive
                    && m.GetParameters()[0].ParameterType != typeof(string)
                    && m.GetParameters()[0].ParameterType != typeof(decimal));
            if (method is not null)
                yield return (type, method.GetParameters()[0].ParameterType);
        }
    }

    private static object? TryBuildEmpty(Type ledgerType, out string reason)
    {
        reason = "";
        var parameterless = ledgerType.GetConstructor(Array.Empty<Type>());
        if (parameterless is not null) return Activator.CreateInstance(ledgerType);
        var single = ledgerType.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 1
            && c.GetParameters()[0].ParameterType.IsGenericType
            && c.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == typeof(ImmutableArray<>));
        if (single is null) { reason = ledgerType.Name + " has no parameterless or single ImmutableArray<> constructor"; return null; }
        var empty = single.GetParameters()[0].ParameterType.GetProperty("Empty", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
            ?? single.GetParameters()[0].ParameterType.GetField("Empty", BindingFlags.Public | BindingFlags.Static)!.GetValue(null);
        return Activator.CreateInstance(ledgerType, empty);
    }

    public static IEnumerable<object[]> ApplicableLedgers()
    {
        foreach (var (rules, ledger) in Discover())
            if (TryBuildEmpty(ledger, out _) is not null)
                yield return new object[] { rules, ledger };
    }

    [Theory]
    [MemberData(nameof(ApplicableLedgers))]
    public void Empty_ledger_is_valid_and_null_is_not(Type rulesType, Type ledgerType)
    {
        var method = rulesType.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == "IsValid");
        Assert.False((bool)method.Invoke(null, new object?[] { null })!);
        var empty = TryBuildEmpty(ledgerType, out _);
        Assert.NotNull(empty);
        Assert.True((bool)method.Invoke(null, new object?[] { empty })!, rulesType.Name + ".IsValid(empty " + ledgerType.Name + ")");
    }

    [Fact]
    public void Every_rules_ledger_is_covered_or_declares_an_explicit_reason()
    {
        var actual = Discover().Where(x => TryBuildEmpty(x.ledger, out _) is null)
            .Select(x => x.rules.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(InapplicableRules.Keys.OrderBy(n => n, StringComparer.Ordinal).ToArray(), actual);
    }
}
