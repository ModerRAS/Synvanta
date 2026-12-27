using System.Globalization;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.FlowerUpgrade;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>Caller-supplied static guard inputs. A raw mode other than exact "guard" stays closed in the pure gate.</summary>
public sealed record FlowerUpgradeGuardEngineInputs(
    FlowerCultivateMapReport? Levels,
    FlowerUpgradeCostConfig? CostConfig,
    FlowerUpgradeProductionConfig? ProductionConfig,
    string? RawMode,
    FlowerUpgradeGuardSettings? Settings,
    FlowerUpgradeGuardWhitelist? Whitelist);

/// <summary>Current attempt evidence. Ledger must be the current local day's durable state and counters must agree with it.</summary>
public sealed record FlowerUpgradeGuardRuntimeState(
    int UpgradesThisRun,
    int UpgradesToday,
    long GoldSpentToday,
    FlowerUpgradeGuardLedgerState? Ledger,
    FlowerUpgradeRejectionCooldown? Cooldown = null);

/// <summary>Reads the current durable ledger and run counters. Implementations must not mutate state in a read.</summary>
public interface IFlowerUpgradeGuardStateSource
{
    FlowerUpgradeGuardRuntimeState? Read();
}

/// <summary>
/// Engine precondition adapter for one explicitly proposed flowerId. It only evaluates: it never chooses candidates,
/// reserves a ledger attempt, writes storage, verifies an effect, or dispatches a request.
/// </summary>
public sealed class FlowerUpgradeGuardPreconditionEvaluator : IPreconditionEvaluator
{
    private readonly FlowerUpgradeGuardEngineInputs _inputs;
    private readonly IFlowerUpgradeGuardStateSource _states;
    private readonly IClock _clock;
    private readonly TimeZoneInfo _timeZone;

    public FlowerUpgradeGuardPreconditionEvaluator(FlowerUpgradeGuardEngineInputs inputs,
        IFlowerUpgradeGuardStateSource states, IClock clock, TimeZoneInfo timeZone)
    {
        _inputs = inputs ?? throw new ArgumentNullException(nameof(inputs));
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _timeZone = timeZone ?? throw new ArgumentNullException(nameof(timeZone));
    }

    public DomainContractRef Contract => FlowerUpgradeGuardGameContracts.PreconditionContract;

    public static DomainObject CreateArguments(long flowerId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(flowerId);
        return new(FlowerUpgradeGuardGameContracts.ArgumentContract,
            new ObjectValue([new DomainField("flowerId", new IntegerValue(flowerId))]));
    }

    public PreconditionEvaluation Evaluate(DomainObject arguments, StateProjection projection)
    {
        if (!TryReadFlowerId(arguments, out var flowerId))
            return new(PreconditionStatus.Unsatisfied, "FlowerUpgradeGuardInvalidArguments", "Expected contract mygarden.flower-upgrade.guard.arguments with only a positive flowerId.");
        if (!string.Equals(_inputs.RawMode, "guard", StringComparison.Ordinal))
            return new(PreconditionStatus.Unsatisfied, "FlowerUpgradeGuardPolicyDisabled");
        if (projection is null || projection.Consistency != ConsistencyStatus.Consistent || projection.GameState is null)
            return new(PreconditionStatus.Unknown, "FlowerUpgradeGuardProjectionUnavailable");
        if (!FlowerUpgradeGuardStateMapper.TryToProjection(projection.GameState, out var syncProjection) || syncProjection is null
            || FlowerUpgradeGuardStateMapper.ToSyncObject(syncProjection) is not { } sync)
            return new(PreconditionStatus.Unknown, "FlowerUpgradeGuardProjectionMalformed");
        if (_inputs.Whitelist is not { IsValid: true })
            return new(PreconditionStatus.Unknown, "FlowerUpgradeGuardWhitelistInvalid");
        long nowMs;
        try
        {
            nowMs = _clock.UtcNow.Value.ToUnixTimeMilliseconds();
            if (nowMs <= 0) return new(PreconditionStatus.Unknown, "FlowerUpgradeGuardClockInvalid");
        }
        catch (ArgumentOutOfRangeException) { return new(PreconditionStatus.Unknown, "FlowerUpgradeGuardClockInvalid"); }
        FlowerUpgradeGuardRuntimeState? runtime;
        try { runtime = _states.Read(); }
        catch (Exception) { return new(PreconditionStatus.Unknown, "FlowerUpgradeGuardRuntimeStateUnavailable"); }
        if (runtime is null || runtime.Ledger is not { } ledger || !FlowerUpgradeGuardLedgerRules.IsValidState(ledger)
            || runtime.UpgradesThisRun < 0 || runtime.UpgradesToday < 0 || runtime.GoldSpentToday < 0
            || runtime.UpgradesThisRun > runtime.UpgradesToday
            || runtime.Cooldown is { BlockedUntilUnixMs: <= 0 })
            return new(PreconditionStatus.Unknown, "FlowerUpgradeGuardRuntimeStateInvalid");
        string today;
        try { today = TimeZoneInfo.ConvertTime(_clock.UtcNow.Value, _timeZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
        catch (ArgumentOutOfRangeException) { return new(PreconditionStatus.Unknown, "FlowerUpgradeGuardClockInvalid"); }
        if (!string.Equals(ledger.DayKey, today, StringComparison.Ordinal))
            return new(PreconditionStatus.Unknown, "FlowerUpgradeGuardLedgerStale");
        if (runtime.UpgradesToday != ledger.AttemptsToday || runtime.GoldSpentToday != ledger.GoldSpentToday)
            return new(PreconditionStatus.Unknown, "FlowerUpgradeGuardRuntimeStateInconsistent");
        if (FlowerUpgradeGuardLedgerRules.IsBlocked(ledger, nowMs, _timeZone))
            return new(PreconditionStatus.Unsatisfied, "FlowerUpgradeGuardLedgerPendingBlocks");
        var report = FlowerUpgradeGuardPreconditions.Evaluate(sync, _inputs.Levels, _inputs.CostConfig,
            _inputs.ProductionConfig, _inputs.RawMode, _inputs.Settings, _inputs.Whitelist,
            runtime.UpgradesThisRun, runtime.UpgradesToday, runtime.GoldSpentToday, runtime.Cooldown, nowMs);
        if (!report.Evaluated)
            return new(PreconditionStatus.Unknown, "FlowerUpgradeGuardPreconditionsUnavailable", report.Error);
        var candidate = report.Candidates.FirstOrDefault(c => c.FlowerId == flowerId);
        if (candidate is null)
            return new(PreconditionStatus.Unsatisfied, "FlowerUpgradeGuardCandidateUnavailable");
        return candidate.Passed
            ? new(PreconditionStatus.Satisfied, "FlowerUpgradeGuardPreconditionsPass", candidate.Reason)
            : new(PreconditionStatus.Unsatisfied, "FlowerUpgradeGuardRejected", candidate.Reason);
    }

    private static bool TryReadFlowerId(DomainObject? arguments, out long flowerId)
    {
        flowerId = 0;
        if (arguments is null || arguments.Contract != FlowerUpgradeGuardGameContracts.ArgumentContract
            || arguments.Values is not ObjectValue { Fields.Count: 1 } values
            || values.Fields[0].Name != "flowerId"
            || values.Fields[0].Value is not IntegerValue { Value: > 0 } id) return false;
        flowerId = id.Value;
        return true;
    }
}
