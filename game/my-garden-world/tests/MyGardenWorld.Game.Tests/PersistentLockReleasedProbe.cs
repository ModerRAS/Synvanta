namespace MyGardenWorld.Game.Tests;

/// <summary>
/// Ledger locks are persistent files: releasing a lease closes the handle but
/// never deletes the <c>.lock</c> placeholder. The invariant these tests used to
/// assert as "<c>.lock</c> does not exist" is therefore replaced by "the lock
/// can be opened with <see cref="FileShare.None"/>": either the placeholder does
/// not exist yet, or it exists but nobody holds it. The probe never creates
/// files or directories.
/// </summary>
internal static class PersistentLockReleasedProbe
{
    public static bool IsReleased(string storePath)
    {
        var lockPath = storePath + ".lock";
        if (!File.Exists(lockPath)) return true;
        try
        {
            using var stream = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
