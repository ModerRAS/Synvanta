using System.Collections.Immutable;
using System.Text;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Host.Tests;

public sealed class CyclicNoteReceiptNormalizerTests
{
    private const long BatchId = 77;
    private const long TaskId = 101;
    private const string PeriodKey = "period-1";

    private static CyclicNoteAttemptLedger ChangedLedger() => new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1,
        new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), CyclicNoteAttemptPhase.Confirmed)));

    private static string ReceiptJson(long batchId = BatchId, long taskId = TaskId, string outcome = "granted", string receiptId = "receipt-1", string? ledgerJson = null) =>
        $"{{\"batchId\":{batchId},\"periodKey\":\"{PeriodKey}\",\"taskId\":{taskId},\"outcome\":\"{outcome}\",\"receiptId\":\"{receiptId}\",\"ledgerJson\":\"{(ledgerJson ?? CyclicNoteAttemptCodec.Serialize(ChangedLedger())).Replace("\\", "\\\\").Replace("\"", "\\\"")}\"}}";

    private static RawObservationEnvelope Envelope(string json, string? protocolVersion = CyclicNoteEvaluationContracts.ProtocolVersion, string contentType = CyclicNoteEvaluationContracts.PayloadContentType) =>
        new(CyclicNoteEvaluationContracts.Source, protocolVersion, null, null, null, new RawPayload(contentType, Encoding.UTF8.GetBytes(json)));

    private static RawObservationEnvelope EnvelopeBytes(byte[] bytes, string? protocolVersion = CyclicNoteEvaluationContracts.ProtocolVersion) =>
        new(CyclicNoteEvaluationContracts.Source, protocolVersion, null, null, null, new RawPayload(CyclicNoteEvaluationContracts.PayloadContentType, bytes));

    [Fact]
    public void Valid_receipt_normalizes_to_strict_event_update()
    {
        var normalized = new CyclicNoteReceiptNormalizer().Normalize(Envelope(ReceiptJson()));
        Assert.Equal(CyclicNoteEvaluationContracts.ReceiptNormalizer, normalized.Normalizer);
        Assert.Equal(CyclicNoteEvaluationContracts.StateSchema, normalized.Schema);
        var update = Assert.IsType<EventUpdate>(Assert.Single(normalized.Updates));
        Assert.Equal(CyclicNoteEvaluationContracts.ReceiptEventType, update.EventType);
        Assert.Equal(CyclicNoteEvaluationContracts.ReceiptContract, update.Contract);
        Assert.Equal(6, update.Payload.Values.Fields.Count);
        Assert.True(CyclicNoteRewardReceipt.TryRead(update, BatchId, PeriodKey, TaskId, out var outcome, out var receiptId, out var ledgerJson));
        Assert.Equal("granted", outcome); Assert.Equal("receipt-1", receiptId); Assert.Equal(CyclicNoteAttemptCodec.Serialize(ChangedLedger()), ledgerJson);
    }

    [Fact]
    public void Rejected_receipt_normalizes()
    {
        var normalized = new CyclicNoteReceiptNormalizer().Normalize(Envelope(ReceiptJson(outcome: "rejected", receiptId: "receipt-2", ledgerJson: CyclicNoteAttemptCodec.Serialize(CyclicNoteAttemptLedger.Empty))));
        var update = Assert.IsType<EventUpdate>(Assert.Single(normalized.Updates));
        Assert.True(CyclicNoteRewardReceipt.TryRead(update, BatchId, PeriodKey, TaskId, out var outcome, out _, out _));
        Assert.Equal("rejected", outcome);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"batchId\":77}")]
    public void Malformed_payloads_are_rejected(string json) => Assert.Throws<NormalizationException>(() => new CyclicNoteReceiptNormalizer().Normalize(Envelope(json)));

    [Fact]
    public void Extra_duplicate_and_non_integer_fields_are_rejected()
    {
        var normalizer = new CyclicNoteReceiptNormalizer();
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(ReceiptJson().Replace("}", ",\"extra\":1}"))));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(ReceiptJson().Replace("\"outcome\":\"granted\"", "\"outcome\":\"granted\",\"outcome\":\"granted\""))));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(ReceiptJson().Replace("\"batchId\":77", "\"batchId\":77.5"))));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(ReceiptJson().Replace("\"taskId\":101", "\"taskId\":\"101\""))));
    }

    [Fact]
    public void Bad_outcome_and_non_canonical_ledger_are_rejected()
    {
        var normalizer = new CyclicNoteReceiptNormalizer();
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(ReceiptJson(outcome: "maybe"))));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(ReceiptJson(ledgerJson: "{ }"))));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(ReceiptJson(taskId: 0))));
    }

    [Fact]
    public void Wrong_source_version_content_type_and_utf8_are_rejected()
    {
        var normalizer = new CyclicNoteReceiptNormalizer();
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(new RawObservationEnvelope(new SourceId("other"), CyclicNoteEvaluationContracts.ProtocolVersion, null, null, null, new RawPayload(CyclicNoteEvaluationContracts.PayloadContentType, Encoding.UTF8.GetBytes(ReceiptJson())))));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(ReceiptJson(), protocolVersion: "v2")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(ReceiptJson(), contentType: "text/plain")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(EnvelopeBytes([0xFF, 0xFE])));
    }
}
