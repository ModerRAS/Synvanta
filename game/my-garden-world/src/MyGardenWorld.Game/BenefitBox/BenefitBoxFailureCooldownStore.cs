using System.Text;
using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.BenefitBox;

public enum BenefitBoxFailureCooldownFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record BenefitBoxFailureCooldownFileRead(BenefitBoxFailureCooldownFileStatus Status, BenefitBoxFailureCooldown? Cooldown, string? Error);

/// <summary>Explicit-path atomic file storage for the benefit-box failure cooldown. Read and Write never
/// classify failures, evaluate the planner or dispatch actions.</summary>
public sealed class BenefitBoxFailureCooldownStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public BenefitBoxFailureCooldownStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cooldown path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public BenefitBoxFailureCooldownFileRead Read()
    {
        lock (_gate)
        {
            if (Directory.Exists(_path)) return new(BenefitBoxFailureCooldownFileStatus.Invalid, null, "benefit-box-cooldown-file-read-failed");
            if (!File.Exists(_path)) return new(BenefitBoxFailureCooldownFileStatus.Missing, null, null);
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return BenefitBoxFailureCooldownCodec.TryDeserialize(text, out var cooldown, out var error)
                    ? new(BenefitBoxFailureCooldownFileStatus.Valid, cooldown, null)
                    : new(BenefitBoxFailureCooldownFileStatus.Invalid, null, error ?? "benefit-box-cooldown-file-invalid");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(BenefitBoxFailureCooldownFileStatus.Invalid, null, "benefit-box-cooldown-file-read-failed"); }
        }
    }

    public void Write(BenefitBoxFailureCooldown cooldown)
    {
        ArgumentNullException.ThrowIfNull(cooldown);
        var json = BenefitBoxFailureCooldownCodec.Serialize(cooldown);
        lock (_gate)
        {
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cooldown path has no parent directory.");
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
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    public BenefitBoxFailureCooldownFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cooldown path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null;
                return new BenefitBoxFailureCooldownFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "benefit-box-cooldown-ledger-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "benefit-box-cooldown-ledger-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class BenefitBoxFailureCooldownFileLease : IDisposable
{
    private FileStream? _stream;
    internal BenefitBoxFailureCooldownFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}