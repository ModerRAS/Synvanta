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
    /// Writes through a unique temporary file in the same directory, flushes to disk,
    /// atomically moves it over the target and verifies by reading the target back.
    /// Any expected I/O, permission or argument failure returns false and leaves the
    /// previous target untouched.
    /// </summary>
    public static bool TryWriteTextAtomic(string path, string text)
    {
        if (Directory.Exists(path)) return false;
        string? directory = null;
        var temporary = string.Empty;
        try
        {
            directory = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(directory)) return false;
            Directory.CreateDirectory(directory);
            temporary = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(Utf8NoBom.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
            temporary = string.Empty;
            using var verify = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new StreamReader(verify, Encoding.UTF8);
            return string.Equals(reader.ReadToEnd(), text, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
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
    /// Acquires the persistent sibling <c>.lock</c> file with no sharing. The lock file
    /// deliberately survives disposal (no <c>DeleteOnClose</c>) so the lock identity is
    /// stable across processes and platforms; callers wrap the returned stream in their
    /// own lease type. Busy and unavailable are reported through <paramref name="error"/>
    /// prefixed by <paramref name="errorPrefix"/>.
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
