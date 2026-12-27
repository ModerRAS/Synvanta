using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteAttemptCodecVersioningTests
{
    private static CyclicNoteAttemptKey K(long task = 11) => new(99, "day-1", task);
    private static CyclicNoteAttemptLedger Pending() => CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, 1, K()).State;
    private static CyclicNoteAttemptLedger InFlight() => CyclicNoteAttemptRules.MarkInFlight(Pending(), 1).State;
    private static CyclicNoteAttemptLedger Confirmed() => CyclicNoteAttemptRules.SettleInFlight(InFlight(), 1, CyclicNoteAttemptOutcome.Confirmed).State;
    private static CyclicNoteAttemptLedger Abandoned() => CyclicNoteAttemptRules.AbandonPending(Pending(), 1, true).State;

    [Fact]
    public void Existing_nonabandoned_ledgers_keep_v1_while_abandoned_serializes_v2_and_roundtrips()
    {
        foreach (var original in new[] { Pending(), InFlight(), Confirmed() }) { var json = CyclicNoteAttemptCodec.Serialize(original); Assert.StartsWith("{\"version\":1,", json, StringComparison.Ordinal); Assert.True(CyclicNoteAttemptCodec.TryDeserialize(json, out var decoded, out var error)); Assert.Null(error); Assert.Equal(original.Entries, decoded!.Entries); Assert.Equal(json, CyclicNoteAttemptCodec.Serialize(decoded)); }
        var abandoned = Abandoned(); var json2 = CyclicNoteAttemptCodec.Serialize(abandoned); Assert.StartsWith("{\"version\":2,", json2, StringComparison.Ordinal); Assert.Contains("\"phase\":6", json2, StringComparison.Ordinal);
        Assert.True(CyclicNoteAttemptCodec.TryDeserialize(json2, out var loaded, out var error2)); Assert.Null(error2); Assert.NotNull(loaded); Assert.Equal(abandoned.Entries, loaded!.Entries); Assert.Equal(CyclicNoteAttemptPhase.Abandoned, Assert.Single(loaded.Entries).Phase); Assert.Equal(json2, CyclicNoteAttemptCodec.Serialize(loaded));
    }

    [Fact]
    public void V1_cannot_smuggle_phase6_v2_accepts_old_or_new_phases_and_rejects_unknown_phase_or_version()
    {
        const string v1Abandoned = "{\"version\":1,\"entries\":[{\"attemptId\":1,\"batchId\":99,\"periodKey\":\"day-1\",\"taskId\":11,\"phase\":6}]}"; Assert.False(CyclicNoteAttemptCodec.TryDeserialize(v1Abandoned, out var v1State, out var v1Error)); Assert.Null(v1State); Assert.Equal("cyclic-note-attempt-state-invalid", v1Error);
        const string v2Abandoned = "{\"version\":2,\"entries\":[{\"attemptId\":1,\"batchId\":99,\"periodKey\":\"day-1\",\"taskId\":11,\"phase\":6}]}"; Assert.True(CyclicNoteAttemptCodec.TryDeserialize(v2Abandoned, out var v2State, out var v2Error)); Assert.Null(v2Error); Assert.Equal(CyclicNoteAttemptPhase.Abandoned, Assert.Single(v2State!.Entries).Phase);
        const string v2Pending = "{\"version\":2,\"entries\":[{\"attemptId\":1,\"batchId\":99,\"periodKey\":\"day-1\",\"taskId\":11,\"phase\":1}]}"; Assert.True(CyclicNoteAttemptCodec.TryDeserialize(v2Pending, out var pending, out var pendingError)); Assert.Null(pendingError); Assert.Equal(CyclicNoteAttemptPhase.Pending, Assert.Single(pending!.Entries).Phase); Assert.StartsWith("{\"version\":1,", CyclicNoteAttemptCodec.Serialize(pending), StringComparison.Ordinal);
        var badPhase = v2Pending.Replace("\"phase\":1", "\"phase\":7"); Assert.False(CyclicNoteAttemptCodec.TryDeserialize(badPhase, out var bad, out var badError)); Assert.Null(bad); Assert.Equal("cyclic-note-attempt-state-invalid", badError);
        Assert.False(CyclicNoteAttemptCodec.TryDeserialize(v2Pending.Replace("\"version\":2", "\"version\":3"), out var future, out var futureError)); Assert.Null(future); Assert.Equal("cyclic-note-attempt-version-unsupported", futureError);
    }
}