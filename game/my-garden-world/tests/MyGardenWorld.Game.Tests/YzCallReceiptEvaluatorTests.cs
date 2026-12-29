using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Rules.ActivityRewards;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class YzCallReceiptEvaluatorTests : IDisposable
{
    private static readonly DateOnly Period = new(2026, 12, 27);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-yzcall-receipt-" + Guid.NewGuid().ToString("N"));

    private YzCallAttemptFileStore Store() => new(Path.Combine(_directory, "attempts.json"), new FileSystemLedgerStorage());

    private static string ReceiptJson(string outcome) => YzCallReceiptRules.SerializeReceipt(new YzCallReceiptRules.YzCallReceipt(11001, Period, outcome, "r-1"));

    [Fact]
    public void Granted_receipt_against_reserved_store_confirms_without_writing()
    {
        var store = Store();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 1, 11001, Period));
        var before = File.ReadAllText(store.FullPath);
        var result = YzCallReceiptEvaluator.Evaluate(store, ReceiptJson(YzCallReceiptRules.GrantedOutcome));
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Confirmed, result.Verdict);
        Assert.Equal(before, File.ReadAllText(store.FullPath)); // evaluator never writes
    }

    [Fact]
    public void Held_lease_makes_granted_receipt_indeterminate_and_release_recovers()
    {
        var store = Store();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 1, 11001, Period));
        var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        var busy = YzCallReceiptEvaluator.Evaluate(store, ReceiptJson(YzCallReceiptRules.GrantedOutcome));
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Indeterminate, busy.Verdict);
        Assert.Equal("yzcall-attempt-file-lock-busy", busy.Error);
        Assert.NotNull(busy.Receipt);
        held.Dispose();
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Confirmed, YzCallReceiptEvaluator.Evaluate(store, ReceiptJson(YzCallReceiptRules.GrantedOutcome)).Verdict);
    }

    [Fact]
    public void Rejected_receipt_fails_and_missing_store_is_indeterminate()
    {
        var store = Store();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 1, 11001, Period));
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Failed, YzCallReceiptEvaluator.Evaluate(store, ReceiptJson(YzCallReceiptRules.RejectedOutcome)).Verdict);
        var fresh = new YzCallAttemptFileStore(Path.Combine(_directory, "fresh.json"), new FileSystemLedgerStorage());
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Indeterminate, YzCallReceiptEvaluator.Evaluate(fresh, ReceiptJson(YzCallReceiptRules.GrantedOutcome)).Verdict);
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Invalid, YzCallReceiptEvaluator.Evaluate(store, "{bad").Verdict);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
