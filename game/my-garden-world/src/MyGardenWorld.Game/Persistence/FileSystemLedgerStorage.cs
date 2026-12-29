using System.Text;
using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.Persistence;

/// <summary>
/// File-system implementation of <see cref="IAtomicLedgerStorage"/>. Holds the shared atomic
/// write, read-classification and exclusive-lock mechanics in one place; ledger stores
/// depend only on the port. The previous static engine body is moved here verbatim except
/// that the two test-only seams are now instance collaborators supplied through an internal
/// constructor, so production instances never carry test hooks and stores never see them.
/// </summary>
public sealed class FileSystemLedgerStorage : IAtomicLedgerStorage
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Func<string, string, bool>? _verifyOverride;
    private readonly Action? _faultHook;

    public FileSystemLedgerStorage() { }

    /// <summary>Test-only seam: replaces the read-back verification of
    /// <see cref="TryWriteTextAtomic"/> so tests can observe the rollback path without
    /// corrupting real files. Production code never uses this constructor.</summary>
    internal FileSystemLedgerStorage(Func<string, string, bool>? verifyOverride, Action? faultHook)
    {
        _verifyOverride = verifyOverride;
        _faultHook = faultHook;
    }

    /// <summary>Rejects blank paths and returns the normalized absolute path.</summary>
    public string NormalizePath(string path, string paramName = "path")
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path must not be blank.", paramName);
        return Path.GetFullPath(path);
    }

    /// <summary>Ledger files are bounded to 500 entries; 1 MiB is far above any
    /// legitimate ledger and caps the work a corrupt or hostile file can cause.</summary>
    private const long MaxLedgerTextBytes = 1_048_576;

    /// <summary>
    /// Opens the file first and reads it. Missing is reported only for
    /// <see cref="FileNotFoundException"/>/<see cref="DirectoryNotFoundException"/>;
    /// every other expected I/O failure (including a directory target) is Invalid.
    /// A file larger than <see cref="MaxLedgerTextBytes"/> is Invalid.
    /// </summary>
    public LedgerFileReadKind TryReadText(string path, out string? text)
    {
        text = null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            // Bounded read: at most MaxLedgerTextBytes + 1 bytes are ever read from the
            // stream, so a file that grows after opening (or a lying Length) cannot
            // cause an unbounded ReadToEnd allocation. null means over the limit.
            text = ReadBoundedText(stream);
            return text is null ? LedgerFileReadKind.Invalid : LedgerFileReadKind.Ok;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return LedgerFileReadKind.Missing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return LedgerFileReadKind.Invalid;
        }
    }

    /// <summary>
    /// Payloads whose UTF-8 byte count exceeds <see cref="MaxLedgerTextBytes"/> are rejected
    /// before any file is touched. Writes through a unique temporary file in the same directory, flushes to disk,
    /// then replaces the target in one atomic step. The previous target is never
    /// moved aside: while it is still in place a timestamp-preserving backup copy
    /// is made, so a crash between backup and replacement leaves the previous target
    /// readable at its path and the backup is only an extra reference. The replacement
    /// is a single <c>File.Move(temp, target, overwrite: true)</c> (rename semantics:
    /// atomic within the volume on Windows and Unix). After replacement the target is
    /// verified by reading it back; if verification fails (or an expected I/O failure
    /// occurs after the replacement) the backup is atomically moved back over the
    /// target, restoring the previous bytes; if there was no previous target the
    /// just-written target is deleted. Any expected I/O, permission or argument
    /// failure returns false; rollback is best-effort, so if the rollback move itself
    /// fails a <c>.bak</c> file may remain beside the target (it is never read by
    /// <see cref="TryReadText"/>) and the caller must still treat the write as failed.
    /// On success the backup is deleted best-effort; if that delete fails the orphaned
    /// <c>.bak</c> is inert and the write still counts as successful.
    /// </summary>
    public bool TryWriteTextAtomic(string path, string text)
    {
        // Reject oversized payloads before touching any file: the byte count is the
        // UTF-8 encoding of text (not its character count), so multi-byte text is
        // measured in bytes. An existing target is left exactly as it was.
        if (Utf8NoBom.GetByteCount(text) > MaxLedgerTextBytes) return false;
        if (Directory.Exists(path)) return false;
        // A read-only target must stay unwritable (the pre-engine File.Move overwrite
        // failed on such targets); renaming it aside would silently bypass that guard.
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0) return false;
        var temporary = string.Empty;
        var backup = string.Empty;
        var replaced = false;
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(directory)) return false;
            Directory.CreateDirectory(directory);
            temporary = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(Utf8NoBom.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(path))
            {
                backup = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".bak");
                MakeBackup(path, backup);
            }
            _faultHook?.Invoke();
            File.Move(temporary, path, overwrite: true);
            temporary = string.Empty;
            replaced = true;
            var verified = _verifyOverride is not null
                ? _verifyOverride(path, text)
                : ReadBackMatches(path, text);
            if (!verified)
            {
                RestorePrevious(path, backup);
                return false;
            }
            if (backup.Length > 0)
            {
                try { if (File.Exists(backup)) File.Delete(backup); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // The previous target is never moved aside, so a failure before the
            // atomic replacement leaves it intact and only the orphan backup needs
            // cleaning. A failure after the replacement restores from the backup.
            if (replaced) RestorePrevious(path, backup);
            else if (backup.Length > 0)
            {
                try { if (File.Exists(backup)) File.Delete(backup); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return false;
        }
        finally
        {
            if (temporary.Length > 0)
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>
    /// Backs up the current target while it stays in place: a byte copy whose
    /// last-write timestamp is reset to the original file's, so a rollback that
    /// moves the backup back restores both bytes and timestamp. The backup is only
    /// an extra reference; <see cref="TryReadText"/> never reads it.
    /// </summary>
    private static void MakeBackup(string path, string backup)
    {
        var writtenAt = File.GetLastWriteTimeUtc(path);
        File.Copy(path, backup, overwrite: false);
        File.SetLastWriteTimeUtc(backup, writtenAt);
    }

    /// <summary>Reads at most <see cref="MaxLedgerTextBytes"/> + 1 bytes from the stream and
    /// decodes them as UTF-8. Returns null when the stream yields more than
    /// <see cref="MaxLedgerTextBytes"/> bytes; callers must not read further.</summary>
    private static string? ReadBoundedText(Stream stream)
    {
        var buffer = new byte[8192];
        using var collected = new MemoryStream();
        long total = 0;
        while (total <= MaxLedgerTextBytes)
        {
            var toRead = (int)Math.Min(buffer.Length, MaxLedgerTextBytes + 1 - total);
            var read = stream.Read(buffer, 0, toRead);
            if (read == 0) break;
            total += read;
            if (total > MaxLedgerTextBytes) return null;
            collected.Write(buffer, 0, read);
        }
        return Utf8NoBom.GetString(collected.ToArray());
    }

    private static bool ReadBackMatches(string path, string text)
    {
        using var verify = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var readBack = ReadBoundedText(verify);
        return readBack is not null && string.Equals(readBack, text, StringComparison.Ordinal);
    }

    /// <summary>
    /// Best-effort restore of the pre-write state: moves the backup back over the
    /// target, or deletes the just-written target when there was no previous target.
    /// Failures are swallowed; the caller already returns false.
    /// </summary>
    private static void RestorePrevious(string path, string backup)
    {
        try
        {
            if (backup.Length > 0)
            {
                if (File.Exists(backup)) File.Move(backup, path, overwrite: true);
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Acquires the sibling <c>.lock</c> file with no sharing. The lock file is
    /// persistent: releasing a lease closes the handle but never deletes the file,
    /// so the lock path (and, on Unix, its inode) stays stable across processes and
    /// a second process cannot slip in while the file is being recreated. Exclusion
    /// is enforced by the OS: on Windows <see cref="FileShare.None"/> denies every
    /// other open of the file, and on Unix .NET maps <see cref="FileShare.None"/>
    /// to an exclusive non-blocking <c>flock</c> on the open file description.
    /// Busy and unavailable are reported through <paramref name="errorMessage"/>
    /// prefixed by <paramref name="errorPrefix"/>.
    /// </summary>
    public ILedgerLease? TryAcquireExclusiveLock(string path, string errorPrefix, out string? errorMessage)
    {
        // Normalize before any file-system access: a null or blank path is rejected
        // with ArgumentException instead of degenerating into a ".lock" file in the
        // current directory (Path.GetDirectoryName("") is empty and "" + ".lock" is
        // relative). The lock path is always derived from the normalized absolute path.
        var normalized = NormalizePath(path);
        FileStream? stream = null;
        try
        {
            var directory = Path.GetDirectoryName(normalized);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            stream = new FileStream(normalized + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1);
            errorMessage = null;
            return new FileSystemLedgerLease(stream);
        }
        catch (IOException)
        {
            stream?.Dispose();
            errorMessage = errorPrefix + "-lock-busy";
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            stream?.Dispose();
            errorMessage = errorPrefix + "-lock-unavailable";
            return null;
        }
    }

    private sealed class FileSystemLedgerLease : ILedgerLease
    {
        private FileStream? _stream;

        internal FileSystemLedgerLease(FileStream stream) => _stream = stream;

        public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
    }
}
