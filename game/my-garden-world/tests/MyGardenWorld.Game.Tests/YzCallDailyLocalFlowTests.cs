using System.Text.Json.Nodes;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Rules.ActivityRewards;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

/// <summary>Local-only end-to-end flow: preflight, reserve, mark attempted and receipt evaluation.
/// Nothing is sent and no reward is confirmed by the real game.</summary>
public sealed class YzCallDailyLocalFlowTests : IDisposable
{
    private static readonly DateOnly Period = new(2026, 12, 27);
    private static readonly long NowMs = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static readonly YzCallDailyPolicy Enabled = new(true);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-yzcall-flow-" + Guid.NewGuid().ToString("N"));

    private YzCallAttemptFileStore Store() => new(Path.Combine(_directory, "attempts.json"), new FileSystemLedgerStorage());

    private static JsonObject OneActive() => new()
    {
        ["actTot"] = new JsonObject
        {
            ["map"] = new JsonObject
            {
                ["unrelated"] = new JsonObject { ["tmpType"] = 5801L, ["bms"] = NowMs - 1000, ["ems"] = NowMs + 1000, ["batchId"] = 11001L },
                ["3"] = new JsonObject { ["tmpType"] = 5801L, ["bms"] = NowMs - 2000, ["ems"] = NowMs - 1, ["batchId"] = 3L },
            }
        }
    };

    [Fact]
    public void Local_flow_preflight_reserve_mark_and_granted_receipt_confirms()
    {
        var store = Store();
        var preflight = YzCallDailyPreflight.Evaluate(store, OneActive(), NowMs, Period, Enabled);
        Assert.True(preflight.Decision.CanPlanSingleRequest);
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 1, 11001, Period));
        Assert.False(YzCallDailyPreflight.Evaluate(store, OneActive(), NowMs, Period, Enabled).Decision.CanPlanSingleRequest);
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Attempted, YzCallAttemptCoordinator.MarkAttempted(store, 1));
        var receipt = YzCallReceiptRules.SerializeReceipt(new YzCallReceiptRules.YzCallReceipt(11001, Period, YzCallReceiptRules.GrantedOutcome, "r-flow"));
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Confirmed, YzCallReceiptEvaluator.Evaluate(store, receipt).Verdict);
    }

    [Fact]
    public void Local_flow_rejected_receipt_fails_after_attempt()
    {
        var store = Store();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 1, 11001, Period));
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Attempted, YzCallAttemptCoordinator.MarkAttempted(store, 1));
        var receipt = YzCallReceiptRules.SerializeReceipt(new YzCallReceiptRules.YzCallReceipt(11001, Period, YzCallReceiptRules.RejectedOutcome, "r-flow-2"));
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Failed, YzCallReceiptEvaluator.Evaluate(store, receipt).Verdict);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
