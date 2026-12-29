using System.Text;
using System.Text.Json;
using MyGardenWorld.Rules.ShareRewards;

namespace MyGardenWorld.Game.ShareRewards;

public enum ShareRewardCooldownFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record ShareRewardCooldownFileRead(ShareRewardCooldownFileStatus Status, ShareRewardCultivationCooldown? Cooldown, string? Error);

public sealed record ShareRewardCooldownOperation(bool Accepted, string Reason, ShareRewardCultivationCooldown? Cooldown);

/// <summary>
/// Explicit-path persistence for only the cultivation failure cooldown. Updates require an explicit call after
/// authoritative classification; there is no response parsing, timer, retry, SDK call, or share dispatch.
/// </summary>
public sealed class ShareRewardCultivationCooldownFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public ShareRewardCultivationCooldownFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cooldown path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public ShareRewardCooldownFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return TryDeserialize(text, out var cooldown, out var error)
                    ? new(ShareRewardCooldownFileStatus.Valid, cooldown, null)
                    : new(ShareRewardCooldownFileStatus.Invalid, null, error ?? "share-cooldown-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(ShareRewardCooldownFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new(ShareRewardCooldownFileStatus.Invalid, null, "share-cooldown-read-failed");
            }
        }
    }

    /// <summary>Reads the cooldown under the store's cooperative exclusive lease so a concurrent
    /// update cannot interleave a write with the read; a busy lease reports the cooldown as invalid.</summary>
    public ShareRewardCooldownFileRead ReadUnderLease()
    {
        using var lease = TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(ShareRewardCooldownFileStatus.Invalid, null, leaseError ?? "share-cooldown-lock-unavailable");
        return Read();
    }

    public void Write(ShareRewardCultivationCooldown cooldown)
    {
        ArgumentNullException.ThrowIfNull(cooldown);
        var json = Serialize(cooldown);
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

    public ShareRewardCooldownOperation RecordBusinessRejection(long nowUnixMs) => nowUnixMs <= 0
        ? new(false, "share-cooldown-arguments-invalid", null)
        : Update(state => state.RecordBusinessRejection(nowUnixMs), "share-cooldown-recorded");

    public ShareRewardCooldownOperation RecordAuthoritativeSuccess() =>
        Update(static state => state.RecordAuthoritativeSuccess(), "share-cooldown-cleared");

    private ShareRewardCooldownOperation Update(Func<ShareRewardCultivationCooldown, ShareRewardCultivationCooldown> transition, string changedReason)
    {
        lock (_gate)
        {
            using var lease = TryAcquireExclusiveLease(out var leaseError);
            if (lease is null) return new(false, leaseError ?? "share-cooldown-lock-unavailable", null);
            var read = Read();
            if (read.Status == ShareRewardCooldownFileStatus.Invalid)
                return new(false, read.Error ?? "share-cooldown-invalid", null);
            var current = read.Status == ShareRewardCooldownFileStatus.Missing ? ShareRewardCultivationCooldown.Empty : read.Cooldown!;
            var next = transition(current);
            if (!next.IsValid) return new(false, "share-cooldown-unchanged-invalid", null);
            if (next == current) return new(true, "share-cooldown-unchanged", current);
            try { Write(next); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return new(false, "share-cooldown-write-failed", null);
            }
            return new(true, changedReason, next);
        }
    }

    private ShareRewardAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        FileStream? stream = null;
        try
        {
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cooldown path has no parent directory.");
            Directory.CreateDirectory(directory);
            stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            error = null;
            return new ShareRewardAttemptFileLease(stream);
        }
        catch (IOException) { stream?.Dispose(); error = "share-cooldown-lock-busy"; return null; }
        catch (UnauthorizedAccessException) { stream?.Dispose(); error = "share-cooldown-lock-unavailable"; return null; }
    }

    private static string Serialize(ShareRewardCultivationCooldown cooldown)
    {
        if (!cooldown.IsValid) throw new ArgumentException("Invalid cultivation share cooldown.", nameof(cooldown));
        return cooldown.BlockedUntilUnixMs is { } until
            ? "{\"version\":1,\"blockedUntilUnixMs\":" + until.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}"
            : "{\"version\":1,\"blockedUntilUnixMs\":null}";
    }

    private static bool TryDeserialize(string text, out ShareRewardCultivationCooldown? cooldown, out string? error)
    {
        cooldown = null; error = null;
        if (string.IsNullOrWhiteSpace(text)) { error = "share-cooldown-json-empty"; return false; }
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "share-cooldown-json-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); long? version = null, until = null; var seenUntil = false;
            foreach (var property in root.EnumerateObject())
            {
                if (!names.Add(property.Name)) { error = "share-cooldown-json-invalid"; return false; }
                if (property.Name == "version")
                {
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out var value) || value != 1) { error = "share-cooldown-version-invalid"; return false; }
                    version = value;
                }
                else if (property.Name == "blockedUntilUnixMs")
                {
                    seenUntil = true;
                    if (property.Value.ValueKind == JsonValueKind.Null) until = null;
                    else if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var value) && value > 0) until = value;
                    else { error = "share-cooldown-json-invalid"; return false; }
                }
                else { error = "share-cooldown-json-invalid"; return false; }
            }
            if (version != 1 || !seenUntil) { error = "share-cooldown-json-invalid"; return false; }
            cooldown = new ShareRewardCultivationCooldown(until); return true;
        }
        catch (JsonException) { error = "share-cooldown-json-invalid"; return false; }
    }
}
