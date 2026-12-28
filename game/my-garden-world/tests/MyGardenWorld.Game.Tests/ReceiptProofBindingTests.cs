using System.Security.Cryptography;
using System.Text;
using MyGardenWorld.Game.CyclicStory;

namespace MyGardenWorld.Host.Tests;

public sealed class ReceiptProofBindingTests
{
    private const long BatchId = 77;
    private const string PeriodKey = "period-1";
    private const string LedgerJson = """{"version":1,"entries":[]}""";

    [Fact]
    public void Binding_description_is_deterministic_and_length_prefixed()
    {
        var first = ReceiptProofBinding.BindingDescription("cyclic-note", "taskId", BatchId, PeriodKey, 101, "receipt-1", LedgerJson);
        var second = ReceiptProofBinding.BindingDescription("cyclic-note", "taskId", BatchId, PeriodKey, 101, "receipt-1", LedgerJson);
        Assert.Equal(first, second);
        Assert.StartsWith("cyclic-receipt-binding:v2|", first);
        Assert.Contains("kind=11:cyclic-note|", first);
        Assert.Contains("batchId=77|", first);
        Assert.Contains("periodKey=8:period-1|", first);
        Assert.Contains("taskId=101|", first);
        Assert.Contains("receiptId=9:receipt-1|", first);
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(LedgerJson))).ToLowerInvariant();
        Assert.EndsWith("ledgerSha256=" + digest, first);
    }

    [Fact]
    public void Pipe_in_period_key_cannot_collide_with_shifted_fields()
    {
        // Under a raw "|" join these two bindings would render identically; length prefixes keep
        // the field boundaries distinct.
        var shifted = ReceiptProofBinding.BindingDescription("cyclic-note", "taskId", BatchId, "period-1|taskId=101", 102, "receipt-1", LedgerJson);
        var plain = ReceiptProofBinding.BindingDescription("cyclic-note", "taskId", BatchId, "period-1", 101, "receipt-1", LedgerJson);
        Assert.NotEqual(shifted, plain);
        Assert.Contains("periodKey=19:period-1|taskId=101|", shifted);
    }

    [Fact]
    public void Pipe_in_receipt_id_cannot_collide_with_shifted_fields()
    {
        var shifted = ReceiptProofBinding.BindingDescription("cyclic-story", "orderIdx", BatchId, PeriodKey, 3, "receipt|ledgerSha256=deadbeef", LedgerJson);
        var plain = ReceiptProofBinding.BindingDescription("cyclic-story", "orderIdx", BatchId, PeriodKey, 3, "receipt", LedgerJson);
        Assert.NotEqual(shifted, plain);
        Assert.Contains("receiptId=29:receipt|ledgerSha256=deadbeef|", shifted);
    }

    [Fact]
    public void Different_ledger_json_changes_the_digest()
    {
        var first = ReceiptProofBinding.BindingDescription("cyclic-note", "taskId", BatchId, PeriodKey, 101, "receipt-1", LedgerJson);
        var second = ReceiptProofBinding.BindingDescription("cyclic-note", "taskId", BatchId, PeriodKey, 101, "receipt-1", """{"version":1,"entries":[{"attemptId":1}]}""");
        Assert.NotEqual(first, second);
    }
}
