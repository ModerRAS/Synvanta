using System.Collections.Immutable;
using System.Text;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteRewardEvidenceFileStoreTests
{
    private static readonly string Period = "周期 \"A\"\n第二行 ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-note-evidence-store-" + Guid.NewGuid().ToString("N"));
    private static CyclicNoteRewardReadModel Snapshot(bool trusted) => new(true, 4002, 2, 99, trusted, false, trusted, false, true, ImmutableArray.Create(new CyclicNoteTaskSlot(11, CyclicNoteFact.Yes, CyclicNoteFact.Yes, trusted ? CyclicNoteFact.Yes : CyclicNoteFact.No), new CyclicNoteTaskSlot(22, CyclicNoteFact.Unknown, CyclicNoteFact.No, CyclicNoteFact.Unknown), new CyclicNoteTaskSlot(33, CyclicNoteFact.No, CyclicNoteFact.Yes, CyclicNoteFact.No)));
    private static CyclicNoteRewardClaimEvidence Evidence() => new(7, new(99, Period, 11), Snapshot(false), Snapshot(true), true, false);
    private static string Text(CyclicNoteRewardClaimEvidence? evidence) => CyclicNoteRewardClaimEvidenceCodec.Serialize(evidence);

    [Fact]
    public void Missing_then_write_read_roundtrips_canonical_utf8_without_bom_or_locks_and_new_instance_sees_same_bundle()
    {
        var root = TempDir(); var path = Path.Combine(root, "nested", "evidence.json");
        try
        {
            var store = new CyclicNoteRewardEvidenceFileStore(path, new FileSystemLedgerStorage()); Assert.Equal(Path.GetFullPath(path), store.FullPath); var missing = store.Read(); Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Missing, missing.Status); Assert.Null(missing.Evidence); Assert.Null(missing.Error); Assert.False(Directory.Exists(root));
            var evidence = Evidence(); store.Write(evidence); var raw = File.ReadAllText(path, Encoding.UTF8); var bytes = File.ReadAllBytes(path); Assert.Equal(Text(evidence), raw); Assert.StartsWith("{\"version\":1,\"attemptId\":7,", raw, StringComparison.Ordinal); Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
            var read = store.Read(); Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Valid, read.Status); Assert.Null(read.Error); Assert.NotNull(read.Evidence); Assert.Equal(raw, Text(read.Evidence)); Assert.True(read.Evidence!.EvidenceIndependentOfClaim); Assert.False(read.Evidence.AttributionExclusiveToThisAttempt); Assert.Equal(Period, read.Evidence.Key.PeriodKey);
            var another = new CyclicNoteRewardEvidenceFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Valid, another.Status); Assert.Equal(raw, Text(another.Evidence)); Assert.Equal("evidence.json", Path.GetFileName(Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!)))); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Blank_paths_invalid_evidence_malformed_or_versioned_files_and_directory_targets_are_rejected_without_partial_reads_or_repairs()
    {
        var dir = TempDir(); Directory.CreateDirectory(dir); var path = Path.Combine(dir, "evidence.json");
        try
        {
            Assert.Throws<ArgumentException>(() => new CyclicNoteRewardEvidenceFileStore("", new FileSystemLedgerStorage())); Assert.Throws<ArgumentException>(() => new CyclicNoteRewardEvidenceFileStore("   ", new FileSystemLedgerStorage())); Assert.Throws<ArgumentException>(() => new CyclicNoteRewardEvidenceFileStore(null!, new FileSystemLedgerStorage()));
            var store = new CyclicNoteRewardEvidenceFileStore(path, new FileSystemLedgerStorage()); Assert.Throws<ArgumentNullException>(() => store.Write(null!)); Assert.Throws<ArgumentException>(() => store.Write(Evidence() with { AttemptId = 0 })); Assert.Throws<ArgumentException>(() => store.Write(Evidence() with { Before = Snapshot(false) with { Slots = ImmutableArray.Create(Snapshot(false).Slots[0]) } })); Assert.All(Directory.GetFiles(dir), f => f.EndsWith(".lock", StringComparison.Ordinal));
            const string malformed = "{\"version\":1,\"attemptId\":7"; File.WriteAllText(path, malformed); var broken = store.Read(); Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Invalid, broken.Status); Assert.Null(broken.Evidence); Assert.Equal("cyclic-note-evidence-json-invalid", broken.Error); Assert.Equal(malformed, File.ReadAllText(path));
            var future = Text(Evidence()).Replace("\"version\":1", "\"version\":3", StringComparison.Ordinal); File.WriteAllText(path, future); var unsupported = store.Read(); Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Invalid, unsupported.Status); Assert.Null(unsupported.Evidence); Assert.Equal("cyclic-note-evidence-version-unsupported", unsupported.Error); Assert.Equal(future, File.ReadAllText(path));
            File.WriteAllText(path, "   "); var empty = store.Read(); Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Invalid, empty.Status); Assert.Null(empty.Evidence); Assert.Equal("cyclic-note-evidence-json-empty", empty.Error); Assert.Equal("   ", File.ReadAllText(path));
            var directoryPath = Path.Combine(dir, "as-directory"); Directory.CreateDirectory(directoryPath); var directoryRead = new CyclicNoteRewardEvidenceFileStore(directoryPath, new FileSystemLedgerStorage()).Read(); Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Invalid, directoryRead.Status); Assert.Null(directoryRead.Evidence); Assert.Equal("cyclic-note-evidence-file-read-failed", directoryRead.Error);
            Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Optional_cooperative_lease_is_nonwaiting_never_acquired_by_io_and_real_readonly_write_failure_keeps_prior_bundle_until_retry()
    {
        var dir = TempDir(); Directory.CreateDirectory(dir); var path = Path.Combine(dir, "evidence.json");
        try
        {
            var store = new CyclicNoteRewardEvidenceFileStore(path, new FileSystemLedgerStorage()); var first = Evidence(); var second = first with { EvidenceIndependentOfClaim = false, AttributionExclusiveToThisAttempt = true }; store.Write(first); var original = File.ReadAllText(path);
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError); Assert.Null(store.TryAcquireExclusiveLease(out var busy)); Assert.Equal("cyclic-note-evidence-file-lock-busy", busy); Assert.Equal(original, Text(store.Read().Evidence));
            lease!.Dispose(); var secondLease = store.TryAcquireExclusiveLease(out var secondError); Assert.NotNull(secondLease); Assert.Null(secondError); secondLease!.Dispose(); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            File.SetAttributes(path, FileAttributes.ReadOnly); var failed = false;
            try { store.Write(second); } catch (IOException) { failed = true; } catch (UnauthorizedAccessException) { failed = true; }
            Assert.True(failed); Assert.Equal(original, File.ReadAllText(path)); var unchanged = store.Read(); Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Valid, unchanged.Status); Assert.Equal(original, Text(unchanged.Evidence)); Assert.Equal("evidence.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            File.SetAttributes(path, FileAttributes.Normal); store.Write(second); var updated = store.Read(); Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Valid, updated.Status); Assert.Equal(Text(second), Text(updated.Evidence)); Assert.NotEqual(original, File.ReadAllText(path)); Assert.Equal("evidence.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}