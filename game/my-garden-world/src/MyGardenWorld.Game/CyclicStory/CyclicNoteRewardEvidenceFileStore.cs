using System.Text;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicNoteRewardEvidenceFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record CyclicNoteRewardEvidenceFileRead(
    CyclicNoteRewardEvidenceFileStatus Status,
    CyclicNoteRewardClaimEvidence? Evidence,
    string? Error);

/// <summary>
/// Explicit-path sidecar storage for an explicit normalized claim-evidence bundle. It does not decide an outcome,
/// validate truth, modify attempt ledgers, coordinate writes or acquire leases automatically. The sidecar is not
/// atomically committed with a ledger and is not an authoritative receipt. Optional leases are cooperative only.
/// </summary>
public sealed class CyclicNoteRewardEvidenceFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public CyclicNoteRewardEvidenceFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cyclic-note evidence path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public CyclicNoteRewardEvidenceFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return CyclicNoteRewardClaimEvidenceCodec.TryDeserialize(text, out var evidence, out var error)
                    ? new(CyclicNoteRewardEvidenceFileStatus.Valid, evidence, null)
                    : new(CyclicNoteRewardEvidenceFileStatus.Invalid, null, error ?? "cyclic-note-evidence-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(CyclicNoteRewardEvidenceFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(CyclicNoteRewardEvidenceFileStatus.Invalid, null, "cyclic-note-evidence-file-read-failed"); }
        }
    }

    public void Write(CyclicNoteRewardClaimEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        var json = CyclicNoteRewardClaimEvidenceCodec.Serialize(evidence);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cyclic-note evidence path has no parent directory.");
            Directory.CreateDirectory(directory);
            var temporary = Path.Combine(directory, "." + Path.GetFileName(_path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    stream.Write(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json));
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temporary, _path, overwrite: true);
                if (!string.Equals(File.ReadAllText(_path, Encoding.UTF8), json, StringComparison.Ordinal)) throw new InvalidOperationException("Write verification failed.");
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>
    /// Explicit maintenance operation for a corrupt sidecar whose content failed parsing. It moves the original bytes
    /// to a distinct explicit destination without overwriting anything, under the optional cooperative sibling lease.
    /// It never deletes evidence, accepts valid/missing/unreadable sources, or changes any attempt ledger.
    /// </summary>
    public CyclicNoteRewardEvidenceQuarantineResult QuarantineInvalid(string destinationPath)
    {
        if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("A nonblank quarantine destination path is required.", nameof(destinationPath));
        var destination = Path.GetFullPath(destinationPath);
        if (string.Equals(destination, _path, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The quarantine destination must differ from the evidence path.", nameof(destinationPath));
        using var lease = TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(CyclicNoteRewardEvidenceQuarantineStatus.Unavailable, leaseError ?? "cyclic-note-evidence-file-lock-unavailable");
        lock (_gate)
        {
            var existing = Read();
            if (existing.Status != CyclicNoteRewardEvidenceFileStatus.Invalid || existing.Error == "cyclic-note-evidence-file-read-failed")
                return new(CyclicNoteRewardEvidenceQuarantineStatus.SourceNotInvalid, "cyclic-note-evidence-quarantine-source-not-invalid");
            if (File.Exists(destination) || Directory.Exists(destination))
                return new(CyclicNoteRewardEvidenceQuarantineStatus.DestinationOccupied, "cyclic-note-evidence-quarantine-destination-occupied");
            try
            {
                var parent = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                File.Move(_path, destination, overwrite: false);
                return new(CyclicNoteRewardEvidenceQuarantineStatus.Quarantined, "cyclic-note-evidence-quarantined");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            { return new(CyclicNoteRewardEvidenceQuarantineStatus.Failed, "cyclic-note-evidence-quarantine-failed"); }
        }
    }

    public CyclicNoteRewardEvidenceFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cyclic-note evidence path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new CyclicNoteRewardEvidenceFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "cyclic-note-evidence-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "cyclic-note-evidence-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class CyclicNoteRewardEvidenceFileLease : IDisposable
{
    private FileStream? _stream;
    internal CyclicNoteRewardEvidenceFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}


public enum CyclicNoteRewardEvidenceQuarantineStatus { Quarantined = 0, SourceNotInvalid = 1, DestinationOccupied = 2, Unavailable = 3, Failed = 4 }

public sealed record CyclicNoteRewardEvidenceQuarantineResult(CyclicNoteRewardEvidenceQuarantineStatus Status, string Reason);
