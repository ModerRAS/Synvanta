using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.CyclicStory;

/// <summary>Immutable local evidence bundle for one attempt. Trust flags are recorded values, not verified facts.</summary>
public sealed record CyclicNoteRewardClaimEvidence(
    long AttemptId,
    CyclicNoteAttemptKey Key,
    CyclicNoteRewardReadModel Before,
    CyclicNoteRewardReadModel After,
    bool EvidenceIndependentOfClaim,
    bool AttributionExclusiveToThisAttempt);

/// <summary>
/// Strict canonical JSON for a normalized local evidence bundle. It preserves supplied facts and attestations for
/// audit/research only: it does not read a server, verify independence, decide confirmation, send or modify a ledger.
/// </summary>
public static class CyclicNoteRewardClaimEvidenceCodec
{
    public static string Serialize(CyclicNoteRewardClaimEvidence? evidence)
    {
        if (!IsStructurallyValid(evidence)) throw new ArgumentException("Invalid cyclic-note claim evidence.", nameof(evidence));
        var root = new JsonObject
        {
            ["version"] = 1,
            ["attemptId"] = evidence!.AttemptId,
            ["batchId"] = evidence.Key.BatchId,
            ["periodKey"] = evidence.Key.PeriodKey,
            ["taskId"] = evidence.Key.TaskId,
            ["evidenceIndependentOfClaim"] = evidence.EvidenceIndependentOfClaim,
            ["attributionExclusiveToThisAttempt"] = evidence.AttributionExclusiveToThisAttempt,
            ["before"] = Snapshot(evidence.Before),
            ["after"] = Snapshot(evidence.After),
        };
        return root.ToJsonString();
    }

    public static bool TryDeserialize(string? json, out CyclicNoteRewardClaimEvidence? evidence, out string? error)
    {
        evidence = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "cyclic-note-evidence-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "cyclic-note-evidence-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; long attemptId = 0, batchId = 0, taskId = 0;
            string? periodKey = null; bool hasPeriod = false, hasIndependence = false, hasAttribution = false, evidenceIndependentOfClaim = false, attributionExclusive = false;
            JsonElement before = default, after = default;
            foreach (var p in root.EnumerateObject())
            {
                count++; if (!names.Add(p.Name)) { error = "cyclic-note-evidence-schema-invalid"; return false; }
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out version)) return Schema(out error); break;
                    case "attemptId": if (!TryLong(p.Value, out attemptId)) return Schema(out error); break;
                    case "batchId": if (!TryLong(p.Value, out batchId)) return Schema(out error); break;
                    case "taskId": if (!TryLong(p.Value, out taskId)) return Schema(out error); break;
                    case "periodKey": if (!TryString(ref periodKey, ref hasPeriod, p.Value)) return Schema(out error); break;
                    case "evidenceIndependentOfClaim": if (!TryBool(p.Value, out evidenceIndependentOfClaim) || hasIndependence) return Schema(out error); hasIndependence = true; break;
                    case "attributionExclusiveToThisAttempt": if (!TryBool(p.Value, out attributionExclusive) || hasAttribution) return Schema(out error); hasAttribution = true; break;
                    case "before": if (!names.Add("beforeValue") || p.Value.ValueKind != JsonValueKind.Object) return Schema(out error); before = p.Value; break;
                    case "after": if (!names.Add("afterValue") || p.Value.ValueKind != JsonValueKind.Object) return Schema(out error); after = p.Value; break;
                    default: return Schema(out error);
                }
            }
            if (count != 9 || !hasPeriod || !hasIndependence || !hasAttribution || before.ValueKind != JsonValueKind.Object || after.ValueKind != JsonValueKind.Object) return Schema(out error);
            if (version != 1) { error = "cyclic-note-evidence-version-unsupported"; return false; }
            if (!TryModel(before, out var previous) || !TryModel(after, out var current)) return Schema(out error);
            var candidate = new CyclicNoteRewardClaimEvidence(attemptId, new CyclicNoteAttemptKey(batchId, periodKey!, taskId), previous!, current!, evidenceIndependentOfClaim, attributionExclusive);
            if (!IsStructurallyValid(candidate)) { error = "cyclic-note-evidence-state-invalid"; return false; }
            evidence = candidate; return true;
        }
        catch (JsonException) { error = "cyclic-note-evidence-json-invalid"; return false; }
    }

    private static JsonObject Snapshot(CyclicNoteRewardReadModel m)
    {
        var slots = new JsonArray();
        foreach (var s in m.Slots) slots.Add(new JsonObject { ["taskId"] = s.TaskId, ["completed"] = (int)s.Completed, ["recvMapClaimable"] = (int)s.RecvMapClaimable, ["alreadyClaimed"] = (int)s.AlreadyClaimed });
        return new JsonObject
        {
            ["activityExists"] = m.ActivityExists, ["activityType"] = m.ActivityType, ["phase"] = m.Phase, ["batchId"] = m.BatchId,
            ["serverTimeTrusted"] = m.ServerTimeTrusted, ["sessionAndGuardAllows"] = m.SessionAndGuardAllows,
            ["authoritativeSnapshotConfirmed"] = m.AuthoritativeSnapshotConfirmed,
            ["noNaturalProgressionOrOtherWritesConfirmed"] = m.NoNaturalProgressionOrOtherWritesConfirmed,
            ["recvMapReadable"] = m.RecvMapReadable, ["slots"] = slots,
        };
    }

    public static bool IsStructurallyValid(CyclicNoteRewardClaimEvidence? evidence)
    {
        if (evidence is null || evidence.AttemptId <= 0 || evidence.Key is null || evidence.Key.BatchId <= 0 || evidence.Key.TaskId <= 0
            || string.IsNullOrWhiteSpace(evidence.Key.PeriodKey) || !WellFormed(evidence.Before) || !WellFormed(evidence.After)) return false;
        return evidence.Before.BatchId == evidence.Key.BatchId && evidence.After.BatchId == evidence.Key.BatchId;
    }

    private static bool WellFormed(CyclicNoteRewardReadModel? model)
    {
        if (model is null || model.BatchId is not > 0 || model.Slots.IsDefault || model.Slots.Length != 3) return false;
        var seen = new HashSet<long>();
        foreach (var slot in model.Slots)
        {
            if (slot is null || slot.TaskId <= 0 || !seen.Add(slot.TaskId) || !Enum.IsDefined(slot.Completed)
                || !Enum.IsDefined(slot.RecvMapClaimable) || !Enum.IsDefined(slot.AlreadyClaimed)) return false;
        }
        return true;
    }

    private static bool TryModel(JsonElement item, out CyclicNoteRewardReadModel? model)
    {
        model = null; var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, phase = 0;
        long activityType = 0; long? batchId = null; bool activityExists = false, timeTrusted = false, sessionAllows = false, authoritative = false, noWrites = false, readable = false, slotsSeen = false;
        var slots = ImmutableArray.CreateBuilder<CyclicNoteTaskSlot>();
        foreach (var p in item.EnumerateObject())
        {
            count++; if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "activityExists": if (!TryBool(p.Value, out activityExists)) return false; break;
                case "activityType": if (!TryLong(p.Value, out activityType)) return false; break;
                case "phase": if (!TryInt(p.Value, out phase)) return false; break;
                case "batchId": if (p.Value.ValueKind == JsonValueKind.Null) batchId = null; else if (!TryLong(p.Value, out var parsedBatch)) return false; else batchId = parsedBatch; break;
                case "serverTimeTrusted": if (!TryBool(p.Value, out timeTrusted)) return false; break;
                case "sessionAndGuardAllows": if (!TryBool(p.Value, out sessionAllows)) return false; break;
                case "authoritativeSnapshotConfirmed": if (!TryBool(p.Value, out authoritative)) return false; break;
                case "noNaturalProgressionOrOtherWritesConfirmed": if (!TryBool(p.Value, out noWrites)) return false; break;
                case "recvMapReadable": if (!TryBool(p.Value, out readable)) return false; break;
                case "slots":
                    if (slotsSeen || p.Value.ValueKind != JsonValueKind.Array) return false; slotsSeen = true;
                    foreach (var entry in p.Value.EnumerateArray()) { if (slots.Count >= 3 || !TrySlot(entry, out var slot)) return false; slots.Add(slot!); }
                    break;
                default: return false;
            }
        }
        if (count != 10 || !slotsSeen || slots.Count != 3) return false;
        model = new CyclicNoteRewardReadModel(activityExists, activityType, phase, batchId, timeTrusted, sessionAllows, authoritative, noWrites, readable, slots.ToImmutable());
        return true;
    }

    private static bool TrySlot(JsonElement item, out CyclicNoteTaskSlot? slot)
    {
        slot = null; if (item.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, done = 0, available = 0, claimed = 0; long taskId = 0;
        foreach (var p in item.EnumerateObject())
        {
            count++; if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "taskId": if (!TryLong(p.Value, out taskId)) return false; break;
                case "completed": if (!TryInt(p.Value, out done)) return false; break;
                case "recvMapClaimable": if (!TryInt(p.Value, out available)) return false; break;
                case "alreadyClaimed": if (!TryInt(p.Value, out claimed)) return false; break;
                default: return false;
            }
        }
        if (count != 4 || taskId <= 0 || !Enum.IsDefined((CyclicNoteFact)done) || !Enum.IsDefined((CyclicNoteFact)available) || !Enum.IsDefined((CyclicNoteFact)claimed)) return false;
        slot = new CyclicNoteTaskSlot(taskId, (CyclicNoteFact)done, (CyclicNoteFact)available, (CyclicNoteFact)claimed); return true;
    }

    private static bool Schema(out string? error) { error = "cyclic-note-evidence-schema-invalid"; return false; }
    private static bool TryLong(JsonElement e, out long value) { value = 0; return e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out value); }
    private static bool TryInt(JsonElement e, out int value) { value = 0; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value); }
    private static bool TryBool(JsonElement e, out bool value) { value = e.ValueKind == JsonValueKind.True; if (e.ValueKind is JsonValueKind.True or JsonValueKind.False) return true; if (e.ValueKind == JsonValueKind.False) value = false; return e.ValueKind is JsonValueKind.True or JsonValueKind.False; }
    private static bool TryString(ref string? value, ref bool seen, JsonElement e)
    {
        if (seen || e.ValueKind != JsonValueKind.String) return false;
        try { value = e.GetString(); seen = true; return value is not null; } catch (InvalidOperationException) { return false; }
    }
}
