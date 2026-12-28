using System.Text;
using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

public enum PalaceOrderReservationFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record PalaceOrderReservationFileRead(PalaceOrderReservationFileStatus Status, PalaceInventoryReservation? Reservation, string? Error);

/// <summary>Explicit-path atomic file storage for the palace inventory reservation. Read and Write never
/// reserve stock, deduct inventory or submit orders.</summary>
public sealed class PalaceOrderReservationFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public PalaceOrderReservationFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit palace reservation path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public PalaceOrderReservationFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return PalaceOrderReservationCodec.TryDeserialize(text, out var reservation, out var error)
                    ? new(PalaceOrderReservationFileStatus.Valid, reservation, null)
                    : new(PalaceOrderReservationFileStatus.Invalid, null, error ?? "palace-reservation-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(PalaceOrderReservationFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(PalaceOrderReservationFileStatus.Invalid, null, "palace-reservation-file-read-failed"); }
        }
    }

    public void Write(PalaceInventoryReservation? reservation)
    {
        var json = PalaceOrderReservationCodec.Serialize(reservation);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Palace reservation path has no parent directory.");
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

    public PalaceOrderReservationFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Palace reservation path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null;
                return new PalaceOrderReservationFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "palace-reservation-ledger-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "palace-reservation-ledger-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class PalaceOrderReservationFileLease : IDisposable
{
    private FileStream? _stream;
    internal PalaceOrderReservationFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}