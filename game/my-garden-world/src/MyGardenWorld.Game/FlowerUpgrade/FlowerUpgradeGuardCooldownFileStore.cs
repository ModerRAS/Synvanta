using System.Text;
using System.Text.Json;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Game.FlowerUpgrade;

public enum FlowerUpgradeCooldownFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record FlowerUpgradeCooldownFileRead(FlowerUpgradeCooldownFileStatus Status, FlowerUpgradeRejectionCooldown? Cooldown, string? Error);

public sealed record FlowerUpgradeCooldownOperation(bool Accepted, string Reason, FlowerUpgradeRejectionCooldown? Cooldown);

/// <summary>Known cooldown evidence. Missing is empty; invalid evidence must throw, never read as empty.</summary>
public interface IFlowerUpgradeGuardCooldownReader
{
    FlowerUpgradeRejectionCooldown Read();
}

/// <summary>
/// Explicit-path strict JSON persistence for only the rejection cooldown. Recording is explicit after authoritative
/// business-rejection classification. It does not update the ledger, send requests, or schedule retries.
/// </summary>
public sealed class FlowerUpgradeGuardCooldownFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public FlowerUpgradeGuardCooldownFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cooldown path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public FlowerUpgradeCooldownFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return TryDeserialize(text, out var cooldown, out var error)
                    ? new(FlowerUpgradeCooldownFileStatus.Valid, cooldown, null)
                    : new(FlowerUpgradeCooldownFileStatus.Invalid, null, error ?? "flower-upgrade-cooldown-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(FlowerUpgradeCooldownFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                return new(FlowerUpgradeCooldownFileStatus.Invalid, null, "flower-upgrade-cooldown-read-failed");
            }
        }
    }

    public void Write(FlowerUpgradeRejectionCooldown cooldown)
    {
        ArgumentNullException.ThrowIfNull(cooldown);
        var json = Serialize(cooldown);
        if (Directory.Exists(_path)) throw new IOException("Cooldown path is a directory.");
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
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

    public FlowerUpgradeCooldownOperation RecordBusinessRejection(long nowUnixMs, long configuredCooldownMilliseconds)
    {
        if (nowUnixMs <= 0 || configuredCooldownMilliseconds < 0)
            return new(false, "flower-upgrade-cooldown-arguments-invalid", null);
        return Update(current => current.RecordBusinessRejection(nowUnixMs, configuredCooldownMilliseconds), "flower-upgrade-cooldown-recorded");
    }

    public FlowerUpgradeCooldownOperation RecordAuthoritativeSuccess() =>
        Update(static current => current.RecordAuthoritativeSuccess(), "flower-upgrade-cooldown-cleared");

    public FlowerUpgradeGuardRejectionCooldownReader AsReader() => new(this);

    public sealed class FlowerUpgradeGuardRejectionCooldownReader : IFlowerUpgradeGuardCooldownReader
    {
        private readonly FlowerUpgradeGuardCooldownFileStore _store;
        internal FlowerUpgradeGuardRejectionCooldownReader(FlowerUpgradeGuardCooldownFileStore store) => _store = store;
        public FlowerUpgradeRejectionCooldown Read()
        {
            using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
            if (lease is null) throw new InvalidOperationException(leaseError ?? "flower-upgrade-cooldown-lock-unavailable");
            var read = _store.Read();
            if (read.Status == FlowerUpgradeCooldownFileStatus.Invalid || read.Error is not null)
                throw new InvalidOperationException(read.Error ?? "flower-upgrade-cooldown-invalid");
            return read.Status == FlowerUpgradeCooldownFileStatus.Missing ? FlowerUpgradeRejectionCooldown.Empty : read.Cooldown!;
        }
    }

    private FlowerUpgradeCooldownOperation Update(Func<FlowerUpgradeRejectionCooldown, FlowerUpgradeRejectionCooldown> transition, string recordedReason)
    {
        lock (_gate)
        {
            using var lease = TryAcquireExclusiveLease(out var leaseError);
            if (lease is null) return new(false, leaseError ?? "flower-upgrade-cooldown-lock-unavailable", null);
            var read = Read();
            if (read.Status == FlowerUpgradeCooldownFileStatus.Invalid)
                return new(false, read.Error ?? "flower-upgrade-cooldown-invalid", null);
            var current = read.Status == FlowerUpgradeCooldownFileStatus.Missing ? FlowerUpgradeRejectionCooldown.Empty : read.Cooldown!;
            var next = transition(current);
            if (next == current)
                return new(true, "flower-upgrade-cooldown-unchanged", current);
            try { Write(next); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return new(false, "flower-upgrade-cooldown-write-failed", null);
            }
            FlowerUpgradeCooldownFileRead verify;
            try { verify = Read(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException or InvalidOperationException)
            {
                return new(false, "flower-upgrade-cooldown-write-failed", null);
            }
            if (verify.Status != FlowerUpgradeCooldownFileStatus.Valid || verify.Cooldown is null || verify.Cooldown != next)
                return new(false, "flower-upgrade-cooldown-write-failed", null);
            return new(true, recordedReason, next);
        }
    }

    private FlowerUpgradeLedgerFileLease? TryAcquireExclusiveLease(out string? error)
    {
        FileStream? stream = null;
        try
        {
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cooldown path has no parent directory.");
            Directory.CreateDirectory(directory);
            stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            error = null;
            return new FlowerUpgradeLedgerFileLease(stream);
        }
        catch (IOException) { stream?.Dispose(); error = "flower-upgrade-cooldown-lock-busy"; return null; }
        catch (UnauthorizedAccessException) { stream?.Dispose(); error = "flower-upgrade-cooldown-lock-unavailable"; return null; }
    }

    private static string Serialize(FlowerUpgradeRejectionCooldown cooldown)
    {
        if (cooldown.BlockedUntilUnixMs is <= 0) throw new ArgumentException("Cooldown must be null or positive.", nameof(cooldown));
        return cooldown.BlockedUntilUnixMs is { } until
            ? "{\"version\":1,\"blockedUntilUnixMs\":" + until.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}"
            : "{\"version\":1,\"blockedUntilUnixMs\":null}";
    }

    private static bool TryDeserialize(string text, out FlowerUpgradeRejectionCooldown? cooldown, out string? error)
    {
        cooldown = null; error = null;
        if (string.IsNullOrWhiteSpace(text)) { error = "flower-upgrade-cooldown-json-empty"; return false; }
        try
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Object) { error = "flower-upgrade-cooldown-json-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal);
            long? version = null, until = null; var seenUntil = false;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!names.Add(property.Name)) { error = "flower-upgrade-cooldown-json-invalid"; return false; }
                if (property.Name == "version")
                {
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out var value) || value != 1) { error = "flower-upgrade-cooldown-version-invalid"; return false; }
                    version = value;
                }
                else if (property.Name == "blockedUntilUnixMs")
                {
                    seenUntil = true;
                    if (property.Value.ValueKind == JsonValueKind.Null) until = null;
                    else if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var value) && value > 0) until = value;
                    else { error = "flower-upgrade-cooldown-json-invalid"; return false; }
                }
                else { error = "flower-upgrade-cooldown-json-invalid"; return false; }
            }
            if (version != 1 || !seenUntil) { error = "flower-upgrade-cooldown-json-invalid"; return false; }
            cooldown = new FlowerUpgradeRejectionCooldown(until);
            return true;
        }
        catch (JsonException) { error = "flower-upgrade-cooldown-json-invalid"; return false; }
    }
}
