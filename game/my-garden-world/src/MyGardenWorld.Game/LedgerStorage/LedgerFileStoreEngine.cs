using System.Text;

namespace MyGardenWorld.Game.LedgerStorage;

/// <summary>Neutral read classification shared by every ledger file store adapter.</summary>
public enum LedgerFileReadKind
{
    Ok,
    Missing,
    Invalid,
}

/// <summary>
/// Shared atomic ledger file storage engine. Every <c>*FileStore</c> adapter delegates
/// path normalization, read classification, atomic write and exclusive locking here so
/// a durability or locking rule only ever changes in one place. Adapters keep their own
/// codec, status enum and lease type; this engine knows nothing about ledger shapes.
/// </summary>
public static class LedgerFileStoreEngine
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Rejects blank paths and returns the normalized absolute path.</summary>
    public static string NormalizePath(string path, string paramName = "path")
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path must not be blank.", paramName);
        return Path.GetFullPath(path);
    }

    /// <summary>
    /// Opens the file first and reads it. Missing is reported only for
    /// <see cref="FileNotFoundException"/>/<see cref="DirectoryNotFoundException"/>;
    /// every other expected I/O failure (including a directory target) is Invalid.
    /// </summary>
    public static LedgerFileReadKind TryReadText(string path, out string? text)
    {
        text = null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            text = reader.ReadToEnd();
            return LedgerFileReadKind.Ok;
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
    /// Test-only seam: when set, replaces the read-back verification of
    /// <see cref="TryWriteTextAtomic"/> so tests can observe the rollback path
    /// without corrupting real files. Production code never sets it.
    /// </summary>
    [ThreadStatic]
    internal static Func<string, string, bool>? VerifyOverrideForTests;

    /// <summary>
    /// Test-only seam: when set, invoked after the backup has been made (or after the
    /// temporary file is written when there is no previous target) and immediately
    /// before the atomic replacement, so tests can inject a failure in the gap
    /// between backup and replacement and prove the previous target is never lost.
    /// Production code never sets it.
    /// </summary>
    [ThreadStatic]
    internal static Action? FaultHookForTests;

    /// <summary>
    /// Writes through a unique temporary file in the same directory, flushes to disk,
    /// then replaces the target in one atomic step. The previous target is never
    /// moved aside: while it is still in place a timestamp-preserving backup copy
    /// is made, so a crash between
    /// backup and replacement leaves the previous target readable at its path and
    /// the backup is only an extra reference. The replacement is a single
    /// <c>File.Move(temp, target, overwrite: true)</c> (rename semantics: atomic
    /// within the volume on Windows and Unix). After replacement the target is
    /// verified by reading it back; if verification fails (or an expected I/O
    /// failure occurs after the replacement) the backup is atomically moved back
    /// over the target, restoring the previous bytes; if there was no previous
    /// target the just-written target is deleted. Any expected I/O, permission or
    /// argument failure returns false; rollback is best-effort, so if the rollback
    /// move itself fails a <c>.bak</c> file may remain beside the target (it is
    /// never read by <see cref="TryReadText"/>) and the caller must still treat the
    /// write as failed. On success the backup is deleted best-effort; if that
    /// delete fails the orphaned <c>.bak</c> is inert and the write still counts
    /// as successful.
    /// </summary>
    public static bool TryWriteTextAtomic(string path, string text)
    {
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
            FaultHookForTests?.Invoke();
            File.Move(temporary, path, overwrite: true);
            temporary = string.Empty;
            replaced = true;
            var verified = VerifyOverrideForTests is not null
                ? VerifyOverrideForTests(path, text)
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

    private static bool ReadBackMatches(string path, string text)
    {
        using var verify = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new StreamReader(verify, Encoding.UTF8);
        return string.Equals(reader.ReadToEnd(), text, StringComparison.Ordinal);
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
    /// Callers wrap the returned stream in their own lease type. Busy and
    /// unavailable are reported through <paramref name="error"/> prefixed by
    /// <paramref name="errorPrefix"/>.
    /// </summary>
    public static FileStream? TryAcquireExclusiveLock(string path, string errorPrefix, out string? error)
    {
        FileStream? stream = null;
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            stream = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1);
            error = null;
            return stream;
        }
        catch (IOException)
        {
            stream?.Dispose();
            error = errorPrefix + "-lock-busy";
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            stream?.Dispose();
            error = errorPrefix + "-lock-unavailable";
            return null;
        }
    }
}
