using MyGardenWorld.Game.Mail;
using MyGardenWorld.Rules.Mail;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class MailReceiptEvaluatorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-mail-receipt-" + Guid.NewGuid().ToString("N"));

    private MailAttemptFileStore Store(string name = "attempts.json") => new(Path.Combine(_directory, name), new FileSystemLedgerStorage());

    [Fact]
    public void Granted_receipt_confirms_against_reserved_ledger_and_file_is_unchanged()
    {
        var store = Store();
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 42, 0));
        var before = File.ReadAllText(store.FullPath);
        var receipt = MailReceiptRules.SerializeReceipt(new MailReceiptRules.MailReceipt(42, 0, MailReceiptRules.GrantedOutcome, "r-1"));
        var result = MailReceiptEvaluator.Evaluate(store, receipt);
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Confirmed, result.Verdict);
        Assert.Equal(before, File.ReadAllText(store.FullPath)); // evaluation never writes
    }

    [Fact]
    public void Held_lease_makes_granted_receipt_indeterminate_and_release_recovers()
    {
        var store = Store();
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 42, 0));
        var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        var granted = MailReceiptRules.SerializeReceipt(new MailReceiptRules.MailReceipt(42, 0, MailReceiptRules.GrantedOutcome, "r-1"));
        var busy = MailReceiptEvaluator.Evaluate(store, granted);
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Indeterminate, busy.Verdict);
        Assert.Equal("mail-attempt-file-lock-busy", busy.Error);
        Assert.NotNull(busy.Receipt);
        held.Dispose();
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Confirmed, MailReceiptEvaluator.Evaluate(store, granted).Verdict);
    }

    [Fact]
    public void Rejected_fails_and_missing_store_is_indeterminate_and_bad_json_is_invalid()
    {
        var store = Store();
        MailAttemptCoordinator.Reserve(store, 1, 42, 0);
        var rejected = MailReceiptRules.SerializeReceipt(new MailReceiptRules.MailReceipt(42, 0, MailReceiptRules.RejectedOutcome, "r-2"));
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Failed, MailReceiptEvaluator.Evaluate(store, rejected).Verdict);
        var fresh = Store("fresh.json");
        var granted = MailReceiptRules.SerializeReceipt(new MailReceiptRules.MailReceipt(42, 0, MailReceiptRules.GrantedOutcome, "r-1"));
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Indeterminate, MailReceiptEvaluator.Evaluate(fresh, granted).Verdict);
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Invalid, MailReceiptEvaluator.Evaluate(store, "not-json").Verdict);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}