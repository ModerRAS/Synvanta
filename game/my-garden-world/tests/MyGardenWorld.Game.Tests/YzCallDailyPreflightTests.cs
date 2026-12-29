using System.Text.Json.Nodes;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Rules.ActivityRewards;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class YzCallDailyPreflightTests : IDisposable
{
    private static readonly DateOnly Period = new(2026, 12, 27);
    private static readonly long NowMs = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static readonly YzCallDailyPolicy Enabled = new(true);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-yzcall-preflight-" + Guid.NewGuid().ToString("N"));

    private YzCallAttemptFileStore Store() => new(Path.Combine(_directory, "attempts.json"), new FileSystemLedgerStorage());

    private static JsonObject OneActive(long batchId = 11001)
    {
        JsonObject Row(double bms, double ems, long id) => new() { ["tmpType"] = 5801L, ["bms"] = bms, ["ems"] = ems, ["batchId"] = id };
        return new()
        {
            ["actTot"] = new JsonObject
            {
                ["map"] = new JsonObject
                {
                    ["unrelated-batch-key"] = Row(NowMs - 1000, NowMs + 1000, batchId),
                    ["3"] = Row(NowMs - 2000, NowMs - 1, 3),
                    ["4"] = Row(NowMs + 1, NowMs + 2000, 4),
                }
            }
        };
    }

    [Fact]
    public void Fresh_store_preflight_plans_one_request_without_writing()
    {
        var store = Store();
        var result = YzCallDailyPreflight.Evaluate(store, OneActive(), NowMs, Period, Enabled);
        Assert.Equal(YzCallAttemptState.NotAttempted, result.AttemptState);
        Assert.True(result.Decision.CanPlanSingleRequest);
        Assert.Single(result.Decision.Requests);
        Assert.False(File.Exists(store.FullPath)); // preflight is read-only
    }

    [Fact]
    public void Reserved_attempt_blocks_preflight_as_already_attempted()
    {
        var store = Store();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 1, 11001, Period));
        var result = YzCallDailyPreflight.Evaluate(store, OneActive(), NowMs, Period, Enabled);
        Assert.Equal(YzCallAttemptState.Attempted, result.AttemptState);
        Assert.False(result.Decision.CanPlanSingleRequest);
        Assert.Contains("yzcall-already-attempted-today", result.Decision.Reasons);
    }

    [Fact]
    public void Disabled_policy_blocks_even_with_fresh_store()
    {
        var result = YzCallDailyPreflight.Evaluate(Store(), OneActive(), NowMs, Period, YzCallDailyPolicy.Disabled);
        Assert.False(result.Decision.CanPlanSingleRequest);
        Assert.Contains("yzcall-daily-claim-disabled", result.Decision.Reasons);
    }

    [Fact]
    public void Leased_fresh_store_preflight_plans_one_request_without_writing()
    {
        var store = Store();
        var result = YzCallDailyPreflight.EvaluateUnderLease(store, OneActive(), NowMs, Period, Enabled);
        Assert.Equal(YzCallAttemptState.NotAttempted, result.AttemptState);
        Assert.Null(result.StoreError);
        Assert.True(result.Decision.CanPlanSingleRequest);
        Assert.Single(result.Decision.Requests);
        Assert.False(File.Exists(store.FullPath)); // leased preflight is still read-only
    }

    [Fact]
    public void Leased_reserved_attempt_blocks_as_already_attempted()
    {
        var store = Store();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 1, 11001, Period));
        var result = YzCallDailyPreflight.EvaluateUnderLease(store, OneActive(), NowMs, Period, Enabled);
        Assert.Equal(YzCallAttemptState.Attempted, result.AttemptState);
        Assert.Null(result.StoreError);
        Assert.False(result.Decision.CanPlanSingleRequest);
        Assert.Contains("yzcall-already-attempted-today", result.Decision.Reasons);
    }

    [Fact]
    public void Busy_lease_blocks_planning_and_recovers_after_release()
    {
        var store = Store();
        using var held = store.TryAcquireExclusiveLease(out var holdError);
        Assert.NotNull(held);
        Assert.Null(holdError);
        var busy = YzCallDailyPreflight.EvaluateUnderLease(store, OneActive(), NowMs, Period, Enabled);
        Assert.Equal(YzCallAttemptState.Unknown, busy.AttemptState);
        Assert.Equal("yzcall-attempt-file-lock-busy", busy.StoreError);
        Assert.False(busy.Decision.CanPlanSingleRequest);
        Assert.Contains("yzcall-attempt-state-unknown", busy.Decision.Reasons);
        held.Dispose();
        var recovered = YzCallDailyPreflight.EvaluateUnderLease(store, OneActive(), NowMs, Period, Enabled);
        Assert.Equal(YzCallAttemptState.NotAttempted, recovered.AttemptState);
        Assert.Null(recovered.StoreError);
        Assert.True(recovered.Decision.CanPlanSingleRequest);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
