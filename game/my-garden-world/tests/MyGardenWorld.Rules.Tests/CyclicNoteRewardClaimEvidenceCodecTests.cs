using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteRewardClaimEvidenceCodecTests
{
    private static readonly string Period = "周期 \"A\"\n第二行 ";
    private static CyclicNoteRewardReadModel Snapshot(long batch, bool trusted = false) => new(true, 4002, 2, batch, trusted, false, trusted, false, true, ImmutableArray.Create(new CyclicNoteTaskSlot(11, CyclicNoteFact.Yes, CyclicNoteFact.Yes, trusted ? CyclicNoteFact.Yes : CyclicNoteFact.No), new CyclicNoteTaskSlot(22, CyclicNoteFact.Unknown, CyclicNoteFact.No, CyclicNoteFact.Unknown), new CyclicNoteTaskSlot(33, CyclicNoteFact.No, CyclicNoteFact.Yes, CyclicNoteFact.No)));
    private static CyclicNoteRewardClaimEvidence Evidence() => new(7, new(99, Period, 11), Snapshot(99), Snapshot(99), true, false);
    private static void AssertFail(string? json, string error) { Assert.False(CyclicNoteRewardClaimEvidenceCodec.TryDeserialize(json, out var evidence, out var actual)); Assert.Null(evidence); Assert.Equal(error, actual); }

    [Fact]
    public void Default_false_and_true_attestation_flags_and_untrusted_snapshot_facts_survive_canonical_roundtrip_exactly()
    {
        var evidence = Evidence(); var json = CyclicNoteRewardClaimEvidenceCodec.Serialize(evidence);
        Assert.StartsWith("{\"version\":1,\"attemptId\":7,\"batchId\":99,\"periodKey\":", json, StringComparison.Ordinal); Assert.DoesNotContain("\n", json); using (var parsed = System.Text.Json.JsonDocument.Parse(json)) Assert.Equal(Period, parsed.RootElement.GetProperty("periodKey").GetString());
        Assert.True(CyclicNoteRewardClaimEvidenceCodec.TryDeserialize(json, out var decoded, out var error)); Assert.Null(error); Assert.NotNull(decoded); Assert.Equal(7, decoded!.AttemptId); Assert.Equal(new CyclicNoteAttemptKey(99, Period, 11), decoded.Key); Assert.True(decoded.EvidenceIndependentOfClaim); Assert.False(decoded.AttributionExclusiveToThisAttempt); Assert.Equal(json, CyclicNoteRewardClaimEvidenceCodec.Serialize(decoded));
        Assert.Equal(Snapshot(99).Slots, decoded.Before.Slots); Assert.Equal(99, decoded.Before.BatchId); Assert.False(decoded.Before.ServerTimeTrusted); Assert.False(decoded.Before.SessionAndGuardAllows); Assert.False(decoded.Before.AuthoritativeSnapshotConfirmed); Assert.False(decoded.Before.NoNaturalProgressionOrOtherWritesConfirmed); Assert.True(decoded.Before.RecvMapReadable); Assert.Equal(CyclicNoteFact.Yes, decoded.Before.Slots[0].Completed); Assert.Equal(CyclicNoteFact.Unknown, decoded.Before.Slots[1].Completed);
        var explicitFalse = evidence with { EvidenceIndependentOfClaim = false, AttributionExclusiveToThisAttempt = true }; var rejectedStyle = CyclicNoteRewardClaimEvidenceCodec.Serialize(explicitFalse); Assert.Contains("\"evidenceIndependentOfClaim\":false", rejectedStyle); Assert.True(CyclicNoteRewardClaimEvidenceCodec.TryDeserialize(rejectedStyle, out var read, out _)); Assert.False(read!.EvidenceIndependentOfClaim); Assert.True(read.AttributionExclusiveToThisAttempt);
    }

    [Fact]
    public void Invalid_structural_evidence_is_not_serializable_and_empty_malformed_or_wrong_shaped_json_fails_closed()
    {
        Assert.Throws<ArgumentException>(() => CyclicNoteRewardClaimEvidenceCodec.Serialize(null)); Assert.Throws<ArgumentException>(() => CyclicNoteRewardClaimEvidenceCodec.Serialize(Evidence() with { AttemptId = 0 }));
        var badKey = new CyclicNoteAttemptKey(0, Period, 11); Assert.Throws<ArgumentException>(() => CyclicNoteRewardClaimEvidenceCodec.Serialize(Evidence() with { Key = badKey })); Assert.Throws<ArgumentException>(() => CyclicNoteRewardClaimEvidenceCodec.Serialize(Evidence() with { Before = Snapshot(100) })); Assert.Throws<ArgumentException>(() => CyclicNoteRewardClaimEvidenceCodec.Serialize(Evidence() with { After = Snapshot(99) with { Slots = ImmutableArray.Create(Snapshot(99).Slots[0]) } }));
        AssertFail(null, "cyclic-note-evidence-json-empty"); AssertFail(" ", "cyclic-note-evidence-json-empty"); AssertFail("null", "cyclic-note-evidence-schema-invalid"); AssertFail("{", "cyclic-note-evidence-json-invalid");
        var json = CyclicNoteRewardClaimEvidenceCodec.Serialize(Evidence());
        AssertFail(json.Replace("\"attemptId\":7", "\"attemptId\":\"7\"", StringComparison.Ordinal), "cyclic-note-evidence-schema-invalid"); AssertFail(json.Replace("\"evidenceIndependentOfClaim\":true", "\"evidenceIndependentOfClaim\":\"true\"", StringComparison.Ordinal), "cyclic-note-evidence-schema-invalid");
        AssertFail(json.Replace("\"attemptId\":7", "\"attemptId\":7,\"attemptId\":8", StringComparison.Ordinal), "cyclic-note-evidence-schema-invalid"); AssertFail(json.Replace("\"taskId\":11", "\"taskId\":11,\"extra\":0", StringComparison.Ordinal), "cyclic-note-evidence-schema-invalid"); AssertFail(json.Replace("\"phase\":2", "\"phase\":2.5", StringComparison.Ordinal), "cyclic-note-evidence-schema-invalid"); AssertFail(json.Replace("\"taskId\":11", "\"taskId\":\"11\"", StringComparison.Ordinal), "cyclic-note-evidence-schema-invalid");
    }

    [Fact]
    public void Version_key_batch_and_snapshot_slot_invariants_are_strict_and_codec_has_no_verify_send_or_storage_members()
    {
        var json = CyclicNoteRewardClaimEvidenceCodec.Serialize(Evidence());
        AssertFail(json.Replace("\"version\":1", "\"version\":2", StringComparison.Ordinal), "cyclic-note-evidence-version-unsupported"); AssertFail(json.Replace("\"attemptId\":7", "\"attemptId\":0", StringComparison.Ordinal), "cyclic-note-evidence-state-invalid");
        AssertFail(json.Replace("\"periodKey\":", "\"periodKey\":\"   \",\"oldPeriodKey\":", StringComparison.Ordinal), "cyclic-note-evidence-schema-invalid");
        var batch100 = json.Replace("\"batchId\":99,\"periodKey\"", "\"batchId\":100,\"periodKey\"", StringComparison.Ordinal); AssertFail(batch100, "cyclic-note-evidence-state-invalid");
        AssertFail(json.Replace("\"completed\":2", "\"completed\":99", StringComparison.Ordinal), "cyclic-note-evidence-schema-invalid"); AssertFail(json.Replace("\"taskId\":22", "\"taskId\":11", StringComparison.Ordinal), "cyclic-note-evidence-state-invalid");
        var methods = typeof(CyclicNoteRewardClaimEvidenceCodec).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly); Assert.Equal(2, methods.Length); var names = string.Concat(methods.Select(m => m.Name)); Assert.DoesNotContain("Verify", names, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("Confirm", names, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("Send", names, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("Save", names, StringComparison.OrdinalIgnoreCase);
    }
}