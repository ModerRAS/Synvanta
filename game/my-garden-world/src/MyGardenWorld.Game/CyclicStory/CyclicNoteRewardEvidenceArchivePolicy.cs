using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicNoteRewardEvidenceArchiveDisposition
{
    WriteVacant = 0,
    AlreadyExact = 1,
    OverwriteWithConsent = 2,
    PreserveInvalidExisting = 3,
    RejectDifferentExisting = 4,
    RejectInvalidProposed = 5,
}

public sealed record CyclicNoteRewardEvidenceArchiveDecision(
    bool Allowed,
    bool NeedsWrite,
    CyclicNoteRewardEvidenceArchiveDisposition Disposition,
    string Reason);

/// <summary>Pure local overwrite policy for repairing a single evidence sidecar. It does not verify truth or IO.</summary>
public static class CyclicNoteRewardEvidenceArchivePolicy
{
    public static CyclicNoteRewardEvidenceArchiveDecision Evaluate(
        CyclicNoteRewardClaimEvidence? proposed,
        CyclicNoteRewardEvidenceFileRead? existing,
        bool allowOverwriteExistingDifferentEvidence = false)
    {
        ArgumentNullException.ThrowIfNull(existing);
        if (!CyclicNoteRewardClaimEvidenceCodec.IsStructurallyValid(proposed))
            return No(CyclicNoteRewardEvidenceArchiveDisposition.RejectInvalidProposed, "cyclic-note-evidence-archive-proposed-invalid");
        if (existing.Status == CyclicNoteRewardEvidenceFileStatus.Missing)
            return new(true, true, CyclicNoteRewardEvidenceArchiveDisposition.WriteVacant, "cyclic-note-evidence-archive-target-vacant");
        if (existing.Status == CyclicNoteRewardEvidenceFileStatus.Invalid || existing.Evidence is null)
            return No(CyclicNoteRewardEvidenceArchiveDisposition.PreserveInvalidExisting, "cyclic-note-evidence-archive-invalid-existing-preserved");
        if (CyclicNoteRewardClaimEvidenceCodec.Serialize(existing.Evidence) == CyclicNoteRewardClaimEvidenceCodec.Serialize(proposed))
            return new(true, false, CyclicNoteRewardEvidenceArchiveDisposition.AlreadyExact, "cyclic-note-evidence-archive-already-exact");
        return allowOverwriteExistingDifferentEvidence
            ? new(true, true, CyclicNoteRewardEvidenceArchiveDisposition.OverwriteWithConsent, "cyclic-note-evidence-archive-overwrite-consented")
            : No(CyclicNoteRewardEvidenceArchiveDisposition.RejectDifferentExisting, "cyclic-note-evidence-archive-different-existing");
    }

    private static CyclicNoteRewardEvidenceArchiveDecision No(CyclicNoteRewardEvidenceArchiveDisposition disposition, string reason) => new(false, false, disposition, reason);
}
