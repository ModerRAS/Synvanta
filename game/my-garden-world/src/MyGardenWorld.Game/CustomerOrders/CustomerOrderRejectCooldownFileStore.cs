using System.Text;
using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Game.CustomerOrders;

public enum CustomerOrderRejectCooldownFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record CustomerOrderRejectCooldownFileRead(
    CustomerOrderRejectCooldownFileStatus Status,
    CustomerOrderRejectCooldownSnapshot? Snapshot,
    string? Error);

/// <summary>
/// Explicit-path storage for the account-scoped NPC rejection-failure cooldown snapshot. It never records a
/// failure, executes a rejection, clears expired entries or claims a dispatch. Optional leases are cooperative
/// only; Read and Write never acquire one automatically.
/// </summary>
public sealed class CustomerOrderRejectCooldownFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public CustomerOrderRejectCooldownFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit customer-order reject cooldown path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public CustomerOrderRejectCooldownFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return CustomerOrderRejectCooldownCodec.TryDeserialize(text, out var snapshot, out var error)
                    ? new(CustomerOrderRejectCooldownFileStatus.Valid, snapshot, null)
                    : new(CustomerOrderRejectCooldownFileStatus.Invalid, null, error ?? "customer-order-cooldown-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(CustomerOrderRejectCooldownFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(CustomerOrderRejectCooldownFileStatus.Invalid, null, "customer-order-cooldown-file-read-failed"); }
        }
    }

    public void Write(CustomerOrderRejectCooldownSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var json = CustomerOrderRejectCooldownCodec.Serialize(snapshot);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Customer-order reject cooldown path has no parent directory.");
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

    public CustomerOrderRejectCooldownFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Customer-order reject cooldown path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new CustomerOrderRejectCooldownFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "customer-order-cooldown-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "customer-order-cooldown-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class CustomerOrderRejectCooldownFileLease : IDisposable
{
    private FileStream? _stream;
    internal CustomerOrderRejectCooldownFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
